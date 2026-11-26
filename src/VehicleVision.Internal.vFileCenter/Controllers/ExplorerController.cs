// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[Authorize, AutoValidateAntiforgeryToken]
[DriveValidateInput]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ExplorerController(DriveDbContext db, DriveAccess access, DriveStorage storage, DriveGuestLinks guests, Server server, DriveTrash trashService) : Controller
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancel)
    {
        var sites = await db.Sites.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancel);
        var visible = new List<DriveSite>();
        foreach (var site in sites) if (await access.CanAsync(site.Id, User, DrivePermission.Read, cancel)) visible.Add(site);
        return View(new DriveSiteListModel(visible));
    }

    [HttpPost]
    public async Task<IActionResult> CreateSite(string name, CancellationToken cancel)
    {
        try
        {
            var site = new DriveSite { Name = DriveNames.Validate(name), OwnerId = UserId };
            db.Sites.Add(site);
            await db.SaveChangesAsync(cancel);
            return RedirectToAction(nameof(Site), new { id = site.Id });
        }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; return RedirectToAction(nameof(Index)); }
    }

    [HttpGet]
    public Task<IActionResult> Site(Guid id, Guid? folderId, string? q, bool trash, CancellationToken cancel) =>
        OpenSiteAsync(id, folderId, q, trash, sharing: false, cancel);

    [HttpGet]
    public Task<IActionResult> Sharing(Guid id, Guid? folderId, string? q, CancellationToken cancel) =>
        OpenSiteAsync(id, folderId, q, trash: false, sharing: true, cancel);

    private async Task<IActionResult> OpenSiteAsync(Guid id, Guid? folderId, string? q, bool trash, bool sharing, CancellationToken cancel)
    {
        var permission = await access.GetPermissionAsync(id, User, cancel);
        if (permission == DrivePermission.None || (sharing && permission < DrivePermission.Manage)) return NotFound();
        var site = await db.Sites.AsNoTracking().SingleAsync(x => x.Id == id, cancel);
        if (trash && permission < DrivePermission.Edit) return Forbid();
        try { await storage.CheckParentAsync(id, folderId, cancel); }
        catch (ArgumentException) { return NotFound(); }
        var breadcrumbs = new List<DriveBreadcrumb>();
        var ancestor = folderId;
        while (ancestor != null)
        {
            var node = await db.Nodes.AsNoTracking().SingleAsync(x => x.Id == ancestor && x.SiteId == id, cancel);
            breadcrumbs.Insert(0, new(node.Id, node.Name));
            ancestor = node.ParentId;
        }
        breadcrumbs.Insert(0, new(null, site.Name));
        var query = db.Nodes.AsNoTracking().Where(x => x.SiteId == id && x.IsDeleted == trash);
        if (!trash) query = query.Where(x => x.ParentId == folderId);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => x.Name.Contains(q));
        var nodes = await query.OrderByDescending(x => x.IsFolder).ThenBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancel);
        var folders = new List<DriveFolderModel>();
        if (permission >= DrivePermission.Edit)
        {
            foreach (var folder in await db.Nodes.AsNoTracking().Where(x => x.SiteId == id && x.IsFolder && !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancel))
                if (await access.IsReachableAsync(folder, cancel)) folders.Add(new(folder.Id, folder.Name + " · " + folder.Id.ToString("N")[..6]));
        }
        var legacy = site.ProtectedLegacyGuestResult == null ? null : JsonSerializer.Deserialize<UploadResult>(guests.ReadLegacyResult(site.ProtectedLegacyGuestResult));
        var share = sharing ? await LoadSharingAsync(site, folderId, q, legacy, cancel) : null;
        var trashDates = trash ? await trashService.GetDatesAsync(nodes, cancel) : null;
        return View(nameof(Site), new DriveExplorerModel(site, folderId, nodes, breadcrumbs, folders, permission, q ?? "", trash, legacy, share, trashService.RetentionDays, trashDates));
    }

    [HttpPost]
    public async Task<IActionResult> Folder(Guid id, Guid? folderId, string name, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Edit, cancel)) return NotFound();
        try { await storage.CreateFolderAsync(await db.Sites.SingleAsync(x => x.Id == id, cancel), folderId, name, UserId, cancel); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Site), new { id, folderId });
    }

    [HttpPost, RequestSizeLimit(FileCenterConsts.UploadSizeHardLimit), RequestFormLimits(MultipartBodyLengthLimit = FileCenterConsts.UploadSizeHardLimit)]
    public async Task<IActionResult> Upload(Guid id, Guid? folderId, List<IFormFile> files, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Edit, cancel)) return NotFound();
        try
        {
            var limits = server.DbSnapshot;
            await storage.UploadAsync(await db.Sites.SingleAsync(x => x.Id == id, cancel), folderId, files, UserId, limits.UploadSizeLimit, limits.UploadNumLimit, cancel);
            TempData["DriveMessage"] = $"{files.Count}件をアップロードしました。";
        }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Site), new { id, folderId });
    }

    [HttpGet]
    public async Task<IActionResult> File(Guid id, CancellationToken cancel)
    {
        var node = await db.Nodes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancel);
        if (node == null || node.IsFolder || !await access.CanAsync(node.SiteId, User, DrivePermission.Read, cancel) || !await access.IsReachableAsync(node, cancel)) return NotFound();
        return File(await storage.OpenReadAsync(node.Id, cancel), "application/octet-stream", node.Name, enableRangeProcessing: true);
    }

    [HttpPost]
    public async Task<IActionResult> Download(Guid id, Guid[] ids, CancellationToken cancel)
    {
        var nodes = await Selected(id, ids, DrivePermission.Read, cancel);
        if (nodes == null) return NotFound();
        if (nodes.Count == 1 && !nodes[0].IsFolder)
            return File(await storage.OpenReadAsync(nodes[0].Id, cancel), "application/octet-stream", nodes[0].Name, enableRangeProcessing: true);
        var stream = await storage.BuildZipAsync(id, nodes, cancel);
        return File(stream, "application/zip", nodes.Count == 1 ? DriveNames.ForZip(nodes[0].Name) + ".zip" : "files.zip");
    }

    [HttpPost]
    public async Task<IActionResult> Rename(Guid id, Guid nodeId, string name, Guid? folderId, CancellationToken cancel)
    {
        var nodes = await Selected(id, new[] { nodeId }, DrivePermission.Edit, cancel);
        if (nodes == null) return NotFound();
        try { nodes[0].Name = DriveNames.Validate(name); nodes[0].ModifiedUtc = DateTime.UtcNow; await db.SaveChangesAsync(cancel); }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Site), new { id, folderId });
    }

    [HttpPost]
    public async Task<IActionResult> Move(Guid id, Guid[] ids, Guid? targetId, Guid? folderId, CancellationToken cancel)
    {
        var nodes = await Selected(id, ids, DrivePermission.Edit, cancel);
        if (nodes == null) return NotFound();
        try { await storage.MoveAsync(await db.Sites.SingleAsync(x => x.Id == id, cancel), nodes, targetId, cancel); }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Site), new { id, folderId });
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id, Guid[] ids, Guid? folderId, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancel);
        var nodes = await Selected(id, ids, DrivePermission.Edit, cancel);
        if (nodes == null) return NotFound();
        await trashService.RecordTrashedAsync(nodes, cancel);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        TempData["DriveMessage"] = "選択した項目をゴミ箱に移動しました。";
        return RedirectToAction(nameof(Site), new { id, folderId });
    }

    [HttpPost]
    public async Task<IActionResult> Restore(Guid id, Guid nodeId, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancel);
        if (!await access.CanAsync(id, User, DrivePermission.Edit, cancel)) return NotFound();
        var node = await db.Nodes.SingleOrDefaultAsync(x => x.Id == nodeId && x.SiteId == id && x.IsDeleted, cancel);
        if (node == null) return NotFound();
        if (node.ParentId != null)
        {
            var parent = await db.Nodes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == node.ParentId && x.SiteId == id, cancel);
            if (parent == null || !await access.IsReachableAsync(parent, cancel)) node.ParentId = null;
        }
        node.IsDeleted = false;
        await trashService.ClearTrashTimeAsync(nodeId, cancel);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return RedirectToAction(nameof(Site), new { id, trash = true });
    }

    [HttpPost]
    public Task<IActionResult> PurgeTrash(Guid id, Guid[] ids, bool confirmed, CancellationToken cancel) =>
        ids.Length is 0 or > 1000 ? Task.FromResult<IActionResult>(BadRequest()) : PurgeTrashAsync(id, ids.Distinct().ToArray(), confirmed, cancel);

    [HttpPost]
    public Task<IActionResult> EmptyTrash(Guid id, bool confirmed, CancellationToken cancel) =>
        PurgeTrashAsync(id, null, confirmed, cancel);

    private async Task<IActionResult> PurgeTrashAsync(Guid id, Guid[]? ids, bool confirmed, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Manage, cancel)) return NotFound();
        if (!confirmed) return BadRequest();
        var result = await trashService.PurgeAsync(id, ids, cancel);
        if (result == null) return NotFound();
        TempData["DriveMessage"] = result.ObjectsPending
            ? "完全削除を受け付けました。残りのファイル本体はバックグラウンドで削除します。"
            : result.RemovedItems == 0 ? "ゴミ箱に項目がありません。" : "項目を完全削除しました。";
        return RedirectToAction(nameof(Site), new { id, trash = true });
    }

    private async Task<DriveSharingModel> LoadSharingAsync(DriveSite site, Guid? folderId, string? q, UploadResult? legacy, CancellationToken cancel)
    {
        var id = site.Id;
        var users = await db.Users.AsNoTracking().Where(x => !x.IsDisabled).OrderBy(x => x.UserName).ToListAsync(cancel);
        var groups = await db.Groups.AsNoTracking().Where(x => x.Id != DriveGroup.EveryoneId).OrderBy(x => x.Name).ToListAsync(cancel);
        var siteGrants = await db.Grants.AsNoTracking().Where(x => x.SiteId == id).ToListAsync(cancel);
        string Target(DriveGrant grant)
        {
            if (grant.GroupId == DriveGroup.EveryoneId) return "全員";
            if (grant.UserId != null) return users.FirstOrDefault(x => x.Id == grant.UserId)?.UserName ?? "無効なユーザー";
            return "グループ: " + groups.FirstOrDefault(x => x.Id == grant.GroupId)?.Name;
        }
        var grants = siteGrants.Select(x => new DriveShareRow(x.Id, Target(x), x.Permission)).ToList();
        var token = guests.GetToken(site);
        var guestUrl = token == null ? null : Url.Action("Index", "Guest", new { id, token }, Request.Scheme);
        var everyonePermission = siteGrants.SingleOrDefault(x => x.GroupId == DriveGroup.EveryoneId)?.Permission;
        return new DriveSharingModel(site, grants, users, groups, guestUrl, legacy, everyonePermission, folderId, q);
    }

    [HttpPost]
    public async Task<IActionResult> Grant(Guid id, string? userId, Guid? groupId, DrivePermission permission, Guid? folderId, string? q, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Manage, cancel)) return NotFound();
        if (permission is < DrivePermission.Read or > DrivePermission.Manage || (string.IsNullOrEmpty(userId) == (groupId == null))) return BadRequest();
        if (groupId == DriveGroup.EveryoneId)
        {
            await access.SetEveryonePermissionAsync(id, permission, cancel);
            return RedirectToAction(nameof(Sharing), new { id, folderId, q });
        }
        var site = await db.Sites.SingleAsync(x => x.Id == id, cancel);
        if (userId == site.OwnerId) return BadRequest("所有者の権限は変更できません。");
        if (userId != null && !await db.Users.AnyAsync(x => x.Id == userId && !x.IsDisabled, cancel) || groupId != null && !await db.Groups.AnyAsync(x => x.Id == groupId, cancel)) return BadRequest();
        var grant = await db.Grants.SingleOrDefaultAsync(x => x.SiteId == id && x.UserId == userId && x.GroupId == groupId, cancel);
        if (grant == null) db.Grants.Add(new DriveGrant { SiteId = id, UserId = userId, GroupId = groupId, Permission = permission });
        else grant.Permission = permission;
        await db.SaveChangesAsync(cancel);
        return RedirectToAction(nameof(Sharing), new { id, folderId, q });
    }

    [HttpPost]
    public async Task<IActionResult> Revoke(Guid id, Guid grantId, Guid? folderId, string? q, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Manage, cancel)) return NotFound();
        var grant = await db.Grants.SingleOrDefaultAsync(x => x.Id == grantId && x.SiteId == id, cancel);
        if (grant == null) return NotFound();
        db.Grants.Remove(grant); await db.SaveChangesAsync(cancel);
        return RedirectToAction(nameof(Sharing), new { id, folderId, q });
    }

    [HttpPost]
    public async Task<IActionResult> RenameSite(Guid id, Guid? folderId, string name, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Manage, cancel)) return NotFound();
        try
        {
            var site = await db.Sites.SingleAsync(x => x.Id == id, cancel);
            site.Name = DriveNames.Validate(name);
            await db.SaveChangesAsync(cancel);
            TempData["DriveMessage"] = "サイト名を変更しました。";
        }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Site), new { id, folderId });
    }

    [HttpPost]
    public async Task<IActionResult> GuestLink(Guid id, bool enable, int days, Guid? folderId, string? q, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Manage, cancel)) return NotFound();
        if (days is < 1 or > 365) return BadRequest();
        var site = await db.Sites.SingleAsync(x => x.Id == id, cancel);
        if (enable) guests.Enable(site, DateTime.UtcNow.AddDays(days)); else guests.Disable(site);
        await db.SaveChangesAsync(cancel);
        return RedirectToAction(nameof(Sharing), new { id, folderId, q });
    }

    [HttpGet]
    public async Task<IActionResult> DeleteSite(Guid id, Guid? folderId, CancellationToken cancel)
    {
        var site = await SiteForDeletionAsync(id, cancel);
        ViewData["ReturnFolderId"] = folderId;
        return site == null ? NotFound() : View(site);
    }

    [HttpPost]
    public async Task<IActionResult> DeleteSite(Guid id, bool confirmed, CancellationToken cancel)
    {
        var site = await SiteForDeletionAsync(id, cancel);
        if (site == null) return NotFound();
        if (!confirmed) return BadRequest();

        await guests.DisableForSiteDeletionAsync(site, server, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "", cancel);
        await db.SaveChangesAsync(cancel);
        TempData["DriveMessage"] = "サイトを削除しました。";
        return RedirectToAction(nameof(Index));
    }

    private async Task<DriveSite?> SiteForDeletionAsync(Guid id, CancellationToken cancel)
    {
        if (!await access.CanAsync(id, User, DrivePermission.Manage, cancel)) return null;
        var site = await db.Sites.SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancel);
        return site != null && DriveAccess.CanDeleteSite(site, User) ? site : null;
    }

    private async Task<List<DriveNode>?> Selected(Guid siteId, Guid[] ids, DrivePermission permission, CancellationToken cancel)
    {
        if (ids.Length is 0 or > 1000 || !await access.CanAsync(siteId, User, permission, cancel)) return null;
        var distinct = ids.Distinct().ToArray();
        var nodes = await db.Nodes.Where(x => x.SiteId == siteId && distinct.Contains(x.Id) && !x.IsDeleted).ToListAsync(cancel);
        if (nodes.Count != distinct.Length) return null;
        foreach (var node in nodes) if (!await access.IsReachableAsync(node, cancel)) return null;
        return nodes;
    }
}
