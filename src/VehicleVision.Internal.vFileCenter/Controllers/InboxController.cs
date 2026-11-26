// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Context;
using VehicleVision.Internal.Cores.Helper.Basic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using System.Threading;
using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Web;
using Org.BouncyCastle.Crypto;

namespace VehicleVision.Internal.vFileCenter.Controllers;

public class InboxController : Controller
{
    readonly Server server;
    readonly DriveDbContext driveDb;
    readonly DriveGuestLinks driveGuests;
    readonly DriveAccess access;

    private readonly ILogger<InboxController> _logger;

    public InboxController(ILogger<InboxController> logger, Server server, DriveDbContext driveDb, DriveGuestLinks driveGuests, DriveAccess access)
    {
        _logger = logger;

        this.server = server;
        this.driveDb = driveDb;
        this.driveGuests = driveGuests;
        this.access = access;
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> UploadForm(string inboxid, string inboxpass, CancellationToken cancel)
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        if (string.IsNullOrWhiteSpace(inboxid) || await access.IsLegacyInboxDeletedAsync(inboxid, cancel) ||
            !Server.MatchesInboxInvitation(await server.ReadActiveShareAsync(inboxid, cancel), inboxpass))
            return NotFound();

        string baseUrl = Request.GetUrl()._ParseUrl()._CombineUrl("/").ToString();

        string curlCmdLine =
            $"$ curl {baseUrl}u/{inboxid}/{inboxpass}/ -k -f -F \"json=true\" -F \"getfile=false\" -F \"getdir=false\" -F \"file=@送信ファイル１\" -F \"file=@送信ファイル２\"";

        ViewBag.curl = curlCmdLine;

        UploadFormCookies? cookie = new UploadFormCookies(); // dummy

        ViewBag.AllowDirectory = driveDb.Sites.Where(x => x.LegacyInboxId == inboxid && !x.IsDeleted).Select(x => (bool?)x.AllowFolderCreation).FirstOrDefault() ?? true;
        return View(cookie);
    }

    [HttpGet, HttpPost, AutoValidateAntiforgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Invitation(string inboxid, [FromForm] string? code, CancellationToken cancel)
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        if (string.IsNullOrWhiteSpace(inboxid) || await access.IsLegacyInboxDeletedAsync(inboxid, cancel)) return NotFound();
        if (HttpMethods.IsPost(Request.Method))
        {
            code = code?.Trim();
            if (Server.MatchesInboxInvitation(await server.ReadActiveShareAsync(inboxid, cancel), code))
            {
                string path = FileCenterConsts.FileBrowserUploadInboxHttpDir + "/" + inboxid + "/" + Uri.EscapeDataString(code!) + "/";
                return LocalRedirect(Request.PathBase.Add(new PathString(path)).Value!);
            }

            ModelState.AddModelError(string.Empty, "受付リンクまたは招待コードが無効です。");
        }
        ViewData["InvitationTitle"] = "ファイルのアップロード";
        ViewData["InvitationAction"] = Request.PathBase.Add(Request.Path).Value;
        return View("~/Views/Shared/TransferInvitation.cshtml");
    }

    [Authorize, HttpGet]
    public IActionResult Index(PageContext page)
    {
        // PIN コードチェック
        string? cookiePin = this._EasyLoadCookie<string>("pin")._NonNullTrim();
        string? currentPin = server.DbSnapshot.PIN;
        if (currentPin._IsFilled() && currentPin._IsSame(cookiePin) == false)
        {
            // PIN コード不正。入力ページに飛ばす
            return View("PIN");
        }

        UploadFormCookies? cookie = this._EasyLoadCookie<UploadFormCookies>("InboxCreateForm");

        if (cookie == null) cookie = new UploadFormCookies();

        return View(cookie);
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    public IActionResult PIN(PageContext page, [FromForm] string? pin)
    {
        pin = pin._NonNullTrim();
        // 入力された PIN コードのチェック
        string? currentPin = server.DbSnapshot.PIN;
        if (currentPin._IsFilled() && currentPin._IsSame(pin) == false)
        {
            // PIN コード不正。入力ページに飛ばす
            ViewBag.Incorrect = true;
            return View("PIN");
        }

        this._EasySaveCookie("pin", pin);

        // トップページに移動
        return Redirect(FileCenterConsts.FileBrowserUploadInboxHttpDir + "/");
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [Authorize, HttpPost, ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> CreateAsync(UploadFormRequest form, CancellationToken cancel)
    {
        using UploadFileList fl = new UploadFileList();

        UploadOption opt = new UploadOption
        {
            IsInboxCreateMode = true,
            Auth = true,
            Days = form.Days,
            Destination = "",
            LogAccess = true,
            Once = form.Once,
            InboxForcePrefixYymmdd = form.InboxForcePrefixYymmdd,
            InboxIpAcl = EasyIpAcl.NormalizeRules(form.InboxIpAcl),
            PIN = this._EasyLoadCookie<string>("pin")._NonNullTrim(),
        };

        opt.Normalize();

        UploadFormCookies cookie = new UploadFormCookies
        {
            InboxForcePrefixYymmdd = form.InboxForcePrefixYymmdd,
            InboxIpAcl = EasyIpAcl.NormalizeRules(form.InboxIpAcl),
        };

        this._EasySaveCookie("InboxCreateForm", cookie);

        try
        {
            var result = await server.UploadAsync(DateTimeOffset.Now,
                Request.HttpContext.Connection.RemoteIpAddress._UnmapIPv4()!.ToString(),
                Request.HttpContext.Connection.RemotePort,
                Request.GetUrl(),
                fl,
                opt,
                cancel);

            if (User.Identity?.IsAuthenticated == true && User.FindFirstValue(ClaimTypes.NameIdentifier) is string ownerId)
            {
                var segments = new Uri(result.GeneratedUrlUploadDir).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                driveDb.Sites.Add(new DriveSite { Name = "ゲスト領域 " + segments[1], OwnerId = ownerId, AllowFolderCreation = true, LegacyInboxId = segments[1], ProtectedLegacyGuestResult = driveGuests.ProtectLegacyResult(JsonSerializer.Serialize(result)) });
                await driveDb.SaveChangesAsync(cancel);
            }
            return View("ResultInboxCreate", result);
        }
        catch
        {
            throw;
        }
    }

    [RequestSizeLimit(FileCenterConsts.UploadSizeHardLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileCenterConsts.UploadSizeHardLimit)]
    [DisableRequestSizeLimit]
    [HttpPost]
    public async Task<IActionResult> UploadForm(UploadFormRequest form,
        List<IFormFile> file,
        List<IFormFile> file_1,
        List<IFormFile> file_2,
        List<IFormFile> file_3,
        List<IFormFile> file_4,
        List<IFormFile> file_5,
        List<IFormFile> file_6,
        List<IFormFile> file_7,
        List<IFormFile> file_8,
        List<IFormFile> file_9,
        List<IFormFile> file_10,
        string? pin,
        bool json,
        bool getfile,
        bool getdir,
        string inboxid,
        string inboxpass,
        CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(inboxid) || await access.IsLegacyInboxDeletedAsync(inboxid, cancel)) return NotFound();
        var folderPolicy = await driveDb.Sites.Where(x => x.LegacyInboxId == inboxid && !x.IsDeleted).Select(x => (bool?)x.AllowFolderCreation).FirstOrDefaultAsync(cancel);
        if (folderPolicy == false && new[] { form.dirname_1, form.dirname_2, form.dirname_3, form.dirname_4, form.dirname_5, form.dirname_6, form.dirname_7, form.dirname_8, form.dirname_9, form.dirname_10 }.Any(x => !string.IsNullOrWhiteSpace(x)))
            return BadRequest("このゲスト領域ではフォルダを作成できません。");

        using UploadFileList fl = new UploadFileList();

        fl.AddFormFileList(file, "");
        fl.AddFormFileList(file_1, form.dirname_1);
        fl.AddFormFileList(file_2, form.dirname_2);
        fl.AddFormFileList(file_3, form.dirname_3);
        fl.AddFormFileList(file_4, form.dirname_4);
        fl.AddFormFileList(file_5, form.dirname_5);
        fl.AddFormFileList(file_6, form.dirname_6);
        fl.AddFormFileList(file_7, form.dirname_7);
        fl.AddFormFileList(file_8, form.dirname_8);
        fl.AddFormFileList(file_9, form.dirname_9);
        fl.AddFormFileList(file_10, form.dirname_10);

        UploadOption opt = new UploadOption
        {
            Auth = false,
            Days = 0,
            Destination = "",
            LogAccess = false,
            Once = false,
            UrlHint = "",
            VeryShort = false,
            Zip = false,
            PIN = "",
            IsInboxUploadMode = true,
            IsFlatInboxUpload = folderPolicy == false,
            InboxId = inboxid,
            InboxUploadPassword = inboxpass,
        };

        if (pin._IsFilled()) opt.PIN = pin;

        opt.Normalize();

        try
        {
            var result = await server.UploadAsync(DateTimeOffset.Now,
                Request.HttpContext.Connection.RemoteIpAddress._UnmapIPv4()!.ToString(),
                Request.HttpContext.Connection.RemotePort,
                Request.GetUrl(),
                fl,
                opt,
                cancel);

            if (getfile)
            {
                return new HttpStringResult(result.GeneratedUrlFirstFileAuthCredentialDirect + "\r\n").GetHttpActionResult();
            }

            if (getdir)
            {
                return new HttpStringResult(result.GeneratedUrlDirAuthCredentialDirect + "\r\n").GetHttpActionResult();
            }

            if (json)
            {
                return result._AspNetJsonResult();
            }

            return View("Result", result);
        }
        catch (UnauthorizedAccessException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            if (json || getfile || getdir)
            {
                return new HttpStringResult("Error: " + ex.Message + "\r\n", statusCode: Consts.HttpStatusCodes.InternalServerError).GetHttpActionResult();
            }

            throw;
        }
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier, ErrorInfo = this._GetLastError() });
    }
}
