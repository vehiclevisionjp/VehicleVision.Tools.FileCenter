// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[Authorize, AutoValidateAntiforgeryToken, Route("urls")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DeleteController(Server server, DriveDbContext db, DriveGuestLinks guests, DriveSentUrls sentUrls) : Controller
{
    private string OwnerId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private string ClientIp => HttpContext.Connection.RemoteIpAddress?._UnmapIPv4()?.ToString() ?? "";

    [AllowAnonymous, HttpGet("/delete")]
    public IActionResult PreviousUrl() => RedirectToAction(nameof(Index));

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancel)
    {
        var sent = await sentUrls.ListAsync(OwnerId, cancel);
        var received = await OwnedInboxes().AsNoTracking().ToListAsync(cancel);
        return View(sent.Select(Sent).Concat(received.Select(Received)).OrderByDescending(x => x.CreatedUtc).ToArray());
    }

    [HttpGet("{kind}/{id:guid}")]
    public async Task<IActionResult> Confirm(string kind, Guid id, CancellationToken cancel)
    {
        if (kind == "send" && await sentUrls.FindAsync(OwnerId, id, cancel) is { } sent)
            return View(Sent(sent));
        if (kind == "receive" && await OwnedInboxes().SingleOrDefaultAsync(x => x.Id == id, cancel) is { } inbox)
            return View(Received(inbox));
        return NotFound();
    }

    [HttpPost("{kind}/{id:guid}")]
    public async Task<IActionResult> Remove(string kind, Guid id, bool confirmed, CancellationToken cancel)
    {
        if (!confirmed) return BadRequest();
        if (kind == "send" && await sentUrls.FindAsync(OwnerId, id, cancel) is { } sent)
        {
            await server.DeleteAsync(DateTimeOffset.Now, ClientIp, sent.Result.GeneratedUrlDir, sent.Result.DeleteCode,
                force: false, cancel: cancel, missingOrDeletedIsSuccess: true);
            await sentUrls.DeleteAsync(OwnerId, id, cancel);
        }
        else if (kind == "receive" && await OwnedInboxes().SingleOrDefaultAsync(x => x.Id == id, cancel) is { } inbox)
        {
            await guests.DisableForSiteDeletionAsync(inbox, server, ClientIp, cancel);
            await db.SaveChangesAsync(cancel);
        }
        else return NotFound();

        TempData["DriveMessage"] = "URL を削除しました。";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("code")]
    public IActionResult Code() => View(new DeleteForm());

    [HttpPost("code")]
    public async Task<IActionResult> Code([FromForm] DeleteForm delete, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(delete.Url) || string.IsNullOrWhiteSpace(delete.Code))
            return BadRequest();

        try
        {
            await server.DeleteAsync(DateTimeOffset.Now, ClientIp, delete.Url.Trim(), delete.Code.Trim(), force: false, cancel: cancel);
            TempData["DriveMessage"] = "URL を削除しました。";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception error) when (error is CoresException or UriFormatException)
        {
            ModelState.Clear();
            ModelState.AddModelError(string.Empty, "URL と削除コードを確認してください。");
            return View(new DeleteForm { Url = delete.Url });
        }
    }

    private IQueryable<DriveSite> OwnedInboxes() => db.Sites.Where(x =>
        x.OwnerId == OwnerId && !x.IsDeleted && x.LegacyInboxId != null && x.ProtectedLegacyGuestResult != null);

    private static DriveManagedUrl Sent(DriveSentUrls.IssuedUrl sent)
    {
        string file = Path.GetFileName(new Uri(sent.Result.GeneratedUrlFirstFileDirect).LocalPath);
        string label = sent.Result.NumFiles > 1 ? $"{file} ほか {sent.Result.NumFiles - 1} 件" : file;
        return new(sent.Id, "send", label, sent.Result.GeneratedUrlDownloadInviteWithCode, sent.CreatedUtc);
    }

    private DriveManagedUrl Received(DriveSite site)
    {
        var result = JsonSerializer.Deserialize<UploadResult>(guests.ReadLegacyResult(site.ProtectedLegacyGuestResult!))!;
        return new(site.Id, "receive", site.Name, result.GeneratedUrlUploadDir, site.CreatedUtc);
    }
}
