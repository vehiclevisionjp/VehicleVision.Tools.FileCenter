// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveAccess(DriveDbContext db)
{
    public const string Administrator = "Administrator";

    public static bool CanDeleteSite(DriveSite site, ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true &&
        (site.OwnerId == principal.FindFirstValue(ClaimTypes.NameIdentifier) || principal.IsInRole(Administrator));

    public Task<bool> IsLegacyInboxDeletedAsync(string? inboxId, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(inboxId)) return Task.FromResult(false);
        string id = inboxId.Trim().ToLowerInvariant();
        return db.Sites.AnyAsync(x => x.LegacyInboxId == id && x.IsDeleted, cancel);
    }

    public async Task<DrivePermission> GetPermissionAsync(Guid siteId, ClaimsPrincipal principal, CancellationToken cancel = default)
    {
        string? userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (principal.Identity?.IsAuthenticated != true || userId == null) return DrivePermission.None;
        if (!await db.Users.AnyAsync(x => x.Id == userId && !x.IsDisabled, cancel)) return DrivePermission.None;
        var site = await db.Sites.AsNoTracking().SingleOrDefaultAsync(x => x.Id == siteId && !x.IsDeleted, cancel);
        if (site == null) return DrivePermission.None;
        if (site.OwnerId == userId || principal.IsInRole(Administrator)) return DrivePermission.Manage;
        var groups = db.GroupMembers.Where(x => x.UserId == userId).Select(x => x.GroupId);
        return await db.Grants.Where(x => x.SiteId == siteId &&
                (x.UserId == userId || x.GroupId == DriveGroup.EveryoneId || (x.GroupId != null && groups.Contains(x.GroupId.Value))))
            .Select(x => (DrivePermission?)x.Permission).MaxAsync(cancel) ?? DrivePermission.None;
    }

    public async Task SetEveryonePermissionAsync(Guid siteId, DrivePermission permission, CancellationToken cancel)
    {
        if (!await db.Groups.AnyAsync(x => x.Id == DriveGroup.EveryoneId, cancel))
        {
            var everyone = new DriveGroup { Id = DriveGroup.EveryoneId, Name = DriveGroup.EveryoneName };
            db.Groups.Add(everyone);
            try { await db.SaveChangesAsync(cancel); }
            catch (DbUpdateException)
            {
                db.Entry(everyone).State = EntityState.Detached;
                if (!await db.Groups.AnyAsync(x => x.Id == DriveGroup.EveryoneId, cancel)) throw;
            }
        }

        var grants = db.Grants.Where(x => x.SiteId == siteId && x.GroupId == DriveGroup.EveryoneId);
        if (await grants.ExecuteUpdateAsync(update => update.SetProperty(x => x.Permission, permission), cancel) != 0) return;

        var grant = new DriveGrant { SiteId = siteId, GroupId = DriveGroup.EveryoneId, Permission = permission };
        db.Grants.Add(grant);
        try { await db.SaveChangesAsync(cancel); }
        catch (DbUpdateException)
        {
            db.Entry(grant).State = EntityState.Detached;
            if (await grants.ExecuteUpdateAsync(update => update.SetProperty(x => x.Permission, permission), cancel) == 0) throw;
        }
    }

    public async Task<bool> CanAsync(Guid siteId, ClaimsPrincipal principal, DrivePermission required, CancellationToken cancel = default)
        => required > DrivePermission.None && await GetPermissionAsync(siteId, principal, cancel) >= required;

    public async Task<bool> IsReachableAsync(DriveNode node, CancellationToken cancel = default)
    {
        var seen = new System.Collections.Generic.HashSet<Guid>();
        DriveNode? current = node;
        while (current != null)
        {
            if (current.IsDeleted || !seen.Add(current.Id) || current.SiteId != node.SiteId) return false;
            if (current.ParentId == null) return true;
            current = await db.Nodes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == current.ParentId, cancel);
            if (current == null || !current.IsFolder) return false;
        }
        return false;
    }
}
