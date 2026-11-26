// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Services;
namespace VehicleVision.Internal.vFileCenter.Controllers;

[AutoValidateAntiforgeryToken, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None), RequestSizeLimit(65536)]
public sealed class PasskeyController(DrivePasskeys passkeys, UserManager<DriveUser> users, DriveLocalPasswordAccess localPassword) : Controller
{
    private const string PendingCookie = "__Host-vFileCenter.PasskeyPending";
    private IActionResult Failure() => BadRequest(new { error = "認証を完了できませんでした。ログイン画面からやり直してください。必須の二要素認証は省略できません。" });
    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> LoginOptions(string userName, string? returnUrl = null)
    {
        if (!passkeys.Available(HttpContext) || User.Identity?.IsAuthenticated == true || string.IsNullOrWhiteSpace(userName) || userName.Length > 256) return Failure();
        var options = await passkeys.LoginOptions(HttpContext, userName, returnUrl); return Json(options);
    }
    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Login(string ticket, string credentialJson)
    {
        if (!Payload(ticket, credentialJson)) return Failure();
        var result = await passkeys.Login(HttpContext, ticket, credentialJson);
        if (!result.Succeeded) return Failure();
        if (result.RequiresTotp)
        {
            Response.Cookies.Append(PendingCookie, result.Ticket!, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/", MaxAge = DrivePasskeySettings.CeremonyLifetime });
            return Json(new { redirect = Url.Action(nameof(Verify)) });
        }
        return Json(new { redirect = result.ReturnUrl });
    }
    [HttpGet, AllowAnonymous]
    public IActionResult Verify() => !passkeys.Available(HttpContext) || !Request.Cookies.ContainsKey(PendingCookie) ? RedirectToAction("Login", "Account") : View(new DriveVerifyModel());
    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Verify(DriveVerifyModel model)
    {
        var ticket = Request.Cookies[PendingCookie];
        Response.Cookies.Delete(PendingCookie, new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
        if (ticket is not null && await passkeys.CompleteTotp(HttpContext, ticket, model.Code ?? "", model.RecoveryCode) is { } returnUrl) return LocalRedirect(returnUrl);
        // Every attempt consumes the proof, including invalid/replayed TOTP. Restart the passkey ceremony.
        return View("Failed");
    }
    [HttpGet, Authorize]
    public async Task<IActionResult> Index()
    {
        if (!passkeys.Available(HttpContext)) return NotFound();
        return View(await Model());
    }
    [HttpPost, Authorize]
    public async Task<IActionResult> PasswordFresh(string password, string code, bool recovery, string operation, string target, string name)
    {
        if (!passkeys.Available(HttpContext) || !localPassword.Enforce(HttpContext)) return StatusCode(403);
        if (!DrivePasskeys.Operation(operation) || (password?.Length ?? 0) > 1024 || (code?.Length ?? 0) > 128 || !ValidTarget(operation, target)) return Failure();
        var grant = await passkeys.PasswordFresh(HttpContext, password ?? "", code ?? "", recovery, operation, target ?? "");
        if (grant is null) return Failure();
        if (Request.Headers.Accept.Any(x => x?.Contains("application/json", StringComparison.Ordinal) == true)) return Json(new { grant });
        var model = await Model(); model.Grant = grant; model.Operation = operation; model.Target = target ?? ""; model.Name = name ?? ""; return View("Index", model);
    }
    [HttpPost, Authorize]
    public async Task<IActionResult> FreshOptions(string operation, string target)
    {
        if (!passkeys.Available(HttpContext) || !DrivePasskeys.Operation(operation) || !ValidTarget(operation, target)) return Failure();
        return Json(await passkeys.FreshOptions(HttpContext, operation, target ?? ""));
    }
    [HttpPost, Authorize]
    public async Task<IActionResult> Fresh(string ticket, string credentialJson, string code, bool recovery)
    {
        if (!Payload(ticket, credentialJson) || (code?.Length ?? 0) > 128) return Failure();
        var grant = await passkeys.Fresh(HttpContext, ticket, credentialJson, code ?? "", recovery);
        return grant is null ? Failure() : Json(new { grant });
    }
    [HttpPost, Authorize]
    public async Task<IActionResult> RegistrationOptions(string grant)
    {
        if (!passkeys.Available(HttpContext) || string.IsNullOrEmpty(grant) || grant.Length > 8192) return Failure();
        var options = await passkeys.RegistrationOptions(HttpContext, grant); return options is null ? Failure() : Json(options);
    }
    [HttpPost, Authorize]
    public async Task<IActionResult> Register(string ticket, string credentialJson, string name)
    {
        if (!Payload(ticket, credentialJson) || name is null || !await passkeys.Register(HttpContext, ticket, credentialJson, name)) return Failure();
        return Json(new { redirect = Url.Action("Login", "Account") });
    }
    [HttpPost, Authorize]
    public async Task<IActionResult> Change(string grant, string operation, string target, string name)
    {
        if (!passkeys.Available(HttpContext) || grant is null || grant.Length > 8192 || !ValidTarget(operation, target) || !await passkeys.Change(HttpContext, grant, operation, target, name ?? "")) return Failure();
        return RedirectToAction("Login", "Account");
    }
    private bool Payload(string? ticket, string? credential) => passkeys.Available(HttpContext) && !string.IsNullOrEmpty(ticket) && ticket.Length <= 8192 && !string.IsNullOrEmpty(credential) && credential.Length <= 49152;
    private static bool ValidTarget(string operation, string? target) => operation == "add" ? string.IsNullOrEmpty(target) : DrivePasskeys.Credential(target) is not null;
    private async Task<DrivePasskeyManageModel> Model()
    {
        var user = await users.GetUserAsync(User) ?? throw new InvalidOperationException("Account is unavailable.");
        return new() { Items = (await users.GetPasskeysAsync(user)).Select(x => new DrivePasskeyItem(WebEncoders.Base64UrlEncode(x.CredentialId), x.Name ?? "パスキー", x.CreatedAt)).ToArray(), LocalPasswordAllowed = localPassword.Allows(HttpContext), HasPassword = await users.HasPasswordAsync(user), RequiresTotp = user.TwoFactorEnabled || user.RequireTotp || HttpContext.RequestServices.GetRequiredService<DriveAuthSettingsStore>().Current.RequireTotp };
    }
}
