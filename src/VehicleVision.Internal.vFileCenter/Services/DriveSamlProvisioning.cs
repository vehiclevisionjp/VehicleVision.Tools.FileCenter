// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Data;
using System.Linq;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveSamlProvisioning(DriveDbContext db, UserManager<DriveUser> users)
{
    public static bool IsValidDomain(string? domain) =>
        domain is { Length: > 0 and <= 253 } && domain.Contains('.') && !domain.EndsWith('.') &&
        domain.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') &&
        Uri.CheckHostName(domain) == UriHostNameType.Dns;

    // Called only after validating and consuming the signed SAML response.
    public async Task<DriveUser?> TryCreateAsync(DriveAuthSettings settings, string subject, CancellationToken cancel)
    {
        if (!settings.SamlEnabled || !settings.SamlJitEnabled || !IsValidDomain(settings.SamlJitDomain) ||
            subject.Length > 254 || subject.Any(char.IsWhiteSpace) ||
            !MailAddress.TryCreate(subject, out var address) || address.Address != subject || address.User.Length > 64 ||
            !address.Host.Equals(settings.SamlJitDomain, StringComparison.OrdinalIgnoreCase))
            return null;

        var key = DriveSaml.ProviderKey(settings.SamlIdpIssuer, subject);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancel);
        var existing = await users.FindByLoginAsync(DriveSaml.Provider, key);
        if (existing != null) return existing;

        var user = new DriveUser
        {
            UserName = address.Address,
            Email = address.Address,
            DisplayName = address.User,
            SamlSubject = subject
        };
        // Identity rejects existing user names and email addresses without attaching a new login.
        if (!(await users.CreateAsync(user)).Succeeded ||
            !(await users.AddLoginAsync(user, new UserLoginInfo(DriveSaml.Provider, key, "SAML"))).Succeeded)
            return null;

        await transaction.CommitAsync(cancel);
        return user;
    }
}
