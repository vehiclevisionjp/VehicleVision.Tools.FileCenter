// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VehicleVision.Internal.Cores.Basic;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[Route("Invite/{id}")]
[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DownloadInvitationController(Server server, IDataProtectionProvider protection) : Controller
{
    private const string CookieName = "VV.FileCenter.DownloadInvitation";

    [HttpGet]
    public Task<IActionResult> Index(string id, [FromQuery] string? code, CancellationToken cancel) =>
        OpenAsync(id, code, cancel);

    [HttpPost]
    public Task<IActionResult> Submit(string id, [FromForm] string? code, CancellationToken cancel) =>
        OpenAsync(id, code ?? "", cancel);

    private async Task<IActionResult> OpenAsync(string id, string? code, CancellationToken cancel)
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        if (code != null)
        {
            code = code.Trim();
            if (code.Length is > 0 and <= 128)
            {
                var share = await server.ReadActiveShareAsync(id, cancel);
                if (share is { IsInbox: false, AuthRequired: true })
                {
                    string? user = share.AuthDatabase
                        .Where(entry => !string.IsNullOrEmpty(entry.Key) && !string.IsNullOrEmpty(entry.Value))
                        .FirstOrDefault(entry => Secure.VeritySaltedPassword(entry.Value, code)).Key;
                    if (user != null)
                    {
                        string path = FileCenterConsts.FileBrowserDownloadHttpDir + "/" + id + "/";
                        var lifetime = TimeSpan.FromHours(1);
                        string credential = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{code}"));
                        Response.Cookies.Append(CookieName, Protector(protection, id).Protect(credential, lifetime),
                            new CookieOptions { Path = path, HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, MaxAge = lifetime, IsEssential = true });
                        return LocalRedirect(path + Uri.EscapeDataString(share.AuthSubDirName) + "/");
                    }
                }
            }
            ModelState.AddModelError(string.Empty, "ダウンロードリンクまたは招待コードが無効です。");
        }

        ViewData["InvitationTitle"] = "ファイルのダウンロード";
        ViewData["InvitationAction"] = Request.PathBase.Add(Request.Path).Value;
        return View("~/Views/Shared/TransferInvitation.cshtml");
    }

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection, string id) =>
        protection.CreateProtector("vFileCenter.DownloadInvitation.v1", id).ToTimeLimitedDataProtector();

    internal static string? ReadCredential(HttpRequest request, IDataProtectionProvider protection, string id)
    {
        if (!request.Cookies.TryGetValue(CookieName, out string? value)) return null;
        try
        {
            return Protector(protection, id).Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
