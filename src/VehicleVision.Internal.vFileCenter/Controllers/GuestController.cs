// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[AllowAnonymous, Route("Guest/{id:guid}/{token}"), AutoValidateAntiforgeryToken]
[DriveValidateInput]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GuestController(DriveDbContext db, DriveGuestLinks links, DriveStorage storage, Server server) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Guid id, string token, CancellationToken cancel)
    {
        var site = await db.Sites.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancel);
        return site == null || !links.Validate(site, token, DateTime.UtcNow) ? NotFound() : View(new DriveGuestModel(site, token));
    }

    [HttpPost, RequestSizeLimit(FileCenterConsts.UploadSizeHardLimit), RequestFormLimits(MultipartBodyLengthLimit = FileCenterConsts.UploadSizeHardLimit)]
    public async Task<IActionResult> Index(Guid id, string token, List<IFormFile> files, string? folderName, CancellationToken cancel)
    {
        var site = await db.Sites.SingleOrDefaultAsync(x => x.Id == id, cancel);
        if (site == null || !links.Validate(site, token, DateTime.UtcNow)) return NotFound();
        try
        {
            Guid? parent = null;
            if (!string.IsNullOrWhiteSpace(folderName)) parent = (await storage.CreateFolderAsync(site, null, folderName, "guest", cancel)).Id;
            var limits = server.DbSnapshot;
            await storage.UploadAsync(site, parent, files, "guest", limits.UploadSizeLimit, limits.UploadNumLimit, cancel);
            return View(new DriveGuestModel(site, token, true, files.Count));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ModelState.AddModelError("", ex.Message);
            return View(new DriveGuestModel(site, token));
        }
    }
}
