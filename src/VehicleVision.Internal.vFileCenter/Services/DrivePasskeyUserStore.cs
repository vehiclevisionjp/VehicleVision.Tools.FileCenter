// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VehicleVision.Internal.vFileCenter.Data;
namespace VehicleVision.Internal.vFileCenter.Services;

public enum DrivePasskeyWriteKind { None, Create, Update, Remove }
public sealed class DrivePasskeyWriteScope
{
    public DrivePasskeyWriteKind Kind { get; private set; }
    public IDisposable Enter(DrivePasskeyWriteKind kind)
    {
        if (Kind != DrivePasskeyWriteKind.None || kind == DrivePasskeyWriteKind.None) throw new InvalidOperationException("Invalid passkey write scope.");
        Kind = kind;
        return new Exit(this);
    }
    private sealed class Exit(DrivePasskeyWriteScope scope) : IDisposable { public void Dispose() => scope.Kind = DrivePasskeyWriteKind.None; }
}

// Native EF storage, with operation/owner/existence checks inside the caller's serializable transaction.
// Registration cannot overwrite an existing credential; assertion cannot resurrect a removed credential.
public sealed class DrivePasskeyUserStore(DriveDbContext context, IdentityErrorDescriber errors, DrivePasskeyWriteScope writes)
    : UserStore<DriveUser, IdentityRole, DriveDbContext>(context, errors)
{
    private void RequireTransaction(DrivePasskeyWriteKind expected)
    {
        if (writes.Kind != expected || Context.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("Passkey writes require the matching operation and a serializable transaction.");
    }
    public override async Task AddOrUpdatePasskeyAsync(DriveUser user, UserPasskeyInfo passkey, CancellationToken cancellationToken)
    {
        if (writes.Kind is not (DrivePasskeyWriteKind.Create or DrivePasskeyWriteKind.Update)) throw new InvalidOperationException("Passkey write operation is missing.");
        RequireTransaction(writes.Kind);
        var existing = await Context.Set<IdentityUserPasskey<string>>().SingleOrDefaultAsync(x => x.CredentialId.SequenceEqual(passkey.CredentialId), cancellationToken);
        if (existing is not null && existing.UserId != user.Id || writes.Kind == DrivePasskeyWriteKind.Create && existing is not null || writes.Kind == DrivePasskeyWriteKind.Update && existing is null)
            throw new InvalidOperationException("The credential owner or existence has changed.");
        await base.AddOrUpdatePasskeyAsync(user, passkey, cancellationToken);
        // Identity stages the write. Persist it inside the caller's transaction.
        await Context.SaveChangesAsync(cancellationToken);
    }
    public override async Task RemovePasskeyAsync(DriveUser user, byte[] credentialId, CancellationToken cancellationToken)
    {
        RequireTransaction(DrivePasskeyWriteKind.Remove);
        var existing = await Context.Set<IdentityUserPasskey<string>>().SingleOrDefaultAsync(x => x.CredentialId.SequenceEqual(credentialId), cancellationToken);
        if (existing is null || existing.UserId != user.Id) throw new InvalidOperationException("The credential owner or existence has changed.");
        await base.RemovePasskeyAsync(user, credentialId, cancellationToken);
        await Context.SaveChangesAsync(cancellationToken);
    }
}
