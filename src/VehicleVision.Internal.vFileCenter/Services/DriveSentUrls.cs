// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveSentUrls(DriveDbContext db, IDataProtectionProvider protection)
{
    public sealed record IssuedUrl(Guid Id, DateTime CreatedUtc, UploadResult Result);

    private static string Prefix(string ownerId) =>
        "SentUrl:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ownerId)).AsSpan(0, 10)) + ":";

    private IDataProtector Protector(string ownerId) => protection.CreateProtector("vFileCenter.SentUrls.v1", ownerId);

    public async Task RegisterAsync(string ownerId, UploadResult result, CancellationToken cancel)
    {
        var entry = new IssuedUrl(Guid.NewGuid(), DateTime.UtcNow, result);
        db.Configuration.Add(new DriveConfiguration
        {
            Id = Prefix(ownerId) + entry.Id.ToString("N"),
            ValueJson = Protector(ownerId).Protect(JsonSerializer.Serialize(entry)),
        });
        await db.SaveChangesAsync(cancel);
    }

    public async Task<IssuedUrl[]> ListAsync(string ownerId, CancellationToken cancel)
    {
        var prefix = Prefix(ownerId);
        var values = await db.Configuration.AsNoTracking()
            .Where(x => x.Id.StartsWith(prefix)).Select(x => x.ValueJson).ToArrayAsync(cancel);
        return values.Select(value => Read(ownerId, value)).ToArray();
    }

    public async Task<IssuedUrl?> FindAsync(string ownerId, Guid id, CancellationToken cancel)
    {
        string key = Prefix(ownerId) + id.ToString("N");
        var value = await db.Configuration.AsNoTracking().Where(x => x.Id == key)
            .Select(x => x.ValueJson).SingleOrDefaultAsync(cancel);
        return value == null ? null : Read(ownerId, value);
    }

    public Task DeleteAsync(string ownerId, Guid id, CancellationToken cancel)
    {
        string key = Prefix(ownerId) + id.ToString("N");
        return db.Configuration.Where(x => x.Id == key).ExecuteDeleteAsync(cancel);
    }

    private IssuedUrl Read(string ownerId, string value) =>
        JsonSerializer.Deserialize<IssuedUrl>(Protector(ownerId).Unprotect(value))
        ?? throw new InvalidOperationException("Issued URL data is invalid.");
}
