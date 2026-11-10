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

    public async Task<DrivePermission> GetPermissionAsync(Guid siteId, ClaimsPrincipal principal, CancellationToken cancel = default)
    {
        string? userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (principal.Identity?.IsAuthenticated != true || userId == null) return DrivePermission.None;
        if (!await db.Users.AnyAsync(x => x.Id == userId && !x.IsDisabled, cancel)) return DrivePermission.None;
        var site = await db.Sites.AsNoTracking().SingleOrDefaultAsync(x => x.Id == siteId && !x.IsDeleted, cancel);
        if (site == null) return DrivePermission.None;
        if (site.OwnerId == userId || principal.IsInRole(Administrator)) return DrivePermission.Manage;
        var groups = db.GroupMembers.Where(x => x.UserId == userId).Select(x => x.GroupId);
        return await db.Grants.Where(x => x.SiteId == siteId && (x.UserId == userId || (x.GroupId != null && groups.Contains(x.GroupId.Value))))
            .Select(x => (DrivePermission?)x.Permission).MaxAsync(cancel) ?? DrivePermission.None;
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
