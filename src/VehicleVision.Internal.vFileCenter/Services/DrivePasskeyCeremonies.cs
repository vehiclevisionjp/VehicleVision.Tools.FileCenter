// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DrivePasskeyBinding(string? UserId, string SessionHash, string BrowserHash, string StampHash);
public sealed record DrivePasskeyState(string Purpose, string? UserId, string SessionHash, string BrowserHash, string StampHash, string? CredentialHash, DateTime CreatedUtc, DateTime ExpiresUtc, string State);

// This uses its own DbContext: a failed verification/write transaction must never undo consumption.
public sealed class DrivePasskeyCeremonies(IDbContextFactory<DriveDbContext> factory, IDataProtectionProvider protection, TimeProvider clock)
{
    private readonly IDataProtector protector = protection.CreateProtector("DrivePasskeyCeremony.v1");
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    public static bool IsToken(string? value)
    {
        if (value is null || value.Length != 43) return false;
        try { return WebEncoders.Base64UrlEncode(WebEncoders.Base64UrlDecode(value)) == value; }
        catch (FormatException) { return false; }
    }
    public async Task<string> IssueAsync(string purpose, DrivePasskeyBinding binding, string state, TimeSpan lifetime, string? credentialHash = null)
    {
        if (purpose.Length is < 1 or > 32 || state.Length > 65536 || lifetime <= TimeSpan.Zero || lifetime > DrivePasskeySettings.FreshLifetime) throw new ArgumentException("Invalid ceremony parameters.");
        var now = clock.GetUtcNow().UtcDateTime;
        var token = NewToken();
        var payload = new DrivePasskeyState(purpose, binding.UserId, binding.SessionHash, binding.BrowserHash, binding.StampHash, credentialHash, now, now.Add(lifetime), state);
        var protectedState = protector.Protect(JsonSerializer.Serialize(payload)); // Key-ring persistence must not run inside our database write transaction.
        await using var db = await factory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await db.PasskeyCeremonies.Where(x => x.ExpiresUtc <= now).ExecuteDeleteAsync();
        if (await db.PasskeyCeremonies.CountAsync() >= 5000 || await db.PasskeyCeremonies.CountAsync(x => x.BrowserHash == binding.BrowserHash) >= 20) throw new InvalidOperationException("Too many pending passkey operations.");
        db.PasskeyCeremonies.Add(new DrivePasskeyCeremony
        {
            Id = Hash(token), Purpose = purpose, UserId = binding.UserId, SessionHash = binding.SessionHash, BrowserHash = binding.BrowserHash, StampHash = binding.StampHash,
            CredentialHash = credentialHash, CreatedUtc = payload.CreatedUtc, ExpiresUtc = payload.ExpiresUtc, ProtectedState = protectedState
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return token;
    }
    public async Task<DrivePasskeyState?> ConsumeAsync(string? token, string purpose, DrivePasskeyBinding binding, string? credentialHash = null)
    {
        if (!IsToken(token)) return null;
        var id = Hash(token!);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await factory.CreateDbContextAsync();
        var match = db.PasskeyCeremonies.Where(x => x.Id == id && x.Purpose == purpose && x.UserId == binding.UserId && x.SessionHash == binding.SessionHash
            && x.BrowserHash == binding.BrowserHash && x.StampHash == binding.StampHash && x.CredentialHash == credentialHash && x.CreatedUtc <= now && x.ExpiresUtc > now);
        var row = await match.AsNoTracking().SingleOrDefaultAsync();
        if (row is null || await match.ExecuteDeleteAsync() != 1) return null;
        try
        {
            var value = JsonSerializer.Deserialize<DrivePasskeyState>(protector.Unprotect(row.ProtectedState));
            return value is not null && value.Purpose == purpose && value.UserId == binding.UserId && value.SessionHash == binding.SessionHash && value.BrowserHash == binding.BrowserHash
                && value.StampHash == binding.StampHash && value.CredentialHash == credentialHash && value.CreatedUtc == row.CreatedUtc && value.ExpiresUtc == row.ExpiresUtc ? value : null;
        }
        catch (Exception error) when (error is CryptographicException or JsonException or ArgumentException or FormatException) { return null; }
    }
    public async Task RevokeBrowserAsync(string browserHash)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.PasskeyCeremonies.Where(x => x.BrowserHash == browserHash).ExecuteDeleteAsync();
    }    public async Task RevokeAsync(string userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.PasskeyCeremonies.Where(x => x.UserId == userId).ExecuteDeleteAsync();
    }
}
