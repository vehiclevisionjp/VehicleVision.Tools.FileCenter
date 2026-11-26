// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveGuestLinks(IDataProtectionProvider protection)
{
    private IDataProtector Protector => protection.CreateProtector("DriveGuestLinks.v1");
    public string Enable(DriveSite site, DateTime? expiresUtc)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        site.GuestTokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        site.ProtectedGuestToken = Protector.Protect(token);
        site.GuestExpiresUtc = expiresUtc;
        return token;
    }
    public string? GetToken(DriveSite site) => site.ProtectedGuestToken == null ? null : Protector.Unprotect(site.ProtectedGuestToken);
    public bool Validate(DriveSite site, string? token, DateTime nowUtc)
    {
        if (site.IsDeleted || site.GuestTokenHash == null || token?.Length != 64 || (site.GuestExpiresUtc != null && site.GuestExpiresUtc <= nowUtc)) return false;
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(site.GuestTokenHash), SHA256.HashData(Encoding.UTF8.GetBytes(token))); }
        catch (FormatException) { return false; }
    }
    public void Disable(DriveSite site) { site.GuestTokenHash = null; site.ProtectedGuestToken = null; site.GuestExpiresUtc = null; }

    public async Task DisableForSiteDeletionAsync(DriveSite site, Server server, string clientIp, CancellationToken cancel)
    {
        if (site.ProtectedLegacyGuestResult is { } protectedResult)
        {
            var inbox = JsonSerializer.Deserialize<UploadResult>(ReadLegacyResult(protectedResult))
                ?? throw new InvalidOperationException("Legacy inbox data is invalid.");
            await server.DeleteAsync(DateTimeOffset.Now, clientIp, inbox.GeneratedUrlDir, inbox.DeleteCode,
                force: false, cancel: cancel, missingOrDeletedIsSuccess: true);
        }

        site.IsDeleted = true;
        Disable(site);
    }
    public string ProtectLegacyResult(string json) => Protector.Protect(json);
    public string ReadLegacyResult(string value) => Protector.Unprotect(value);
}
