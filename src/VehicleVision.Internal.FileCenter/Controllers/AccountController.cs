// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using QRCoder;
using VehicleVision.Internal.FileCenter.Data;
using VehicleVision.Internal.FileCenter.Models;
using VehicleVision.Internal.FileCenter.Services;

namespace VehicleVision.Internal.FileCenter.Controllers;

[AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountController(UserManager<DriveUser> users, SignInManager<DriveUser> signIn, DriveAuthSettingsStore settings) : Controller
{
    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null) => View(new DriveLoginModel { ReturnUrl = SafeReturn(returnUrl), SamlEnabled = settings.Current.SamlEnabled });

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Login(DriveLoginModel model)
    {
        model.SamlEnabled = settings.Current.SamlEnabled;
        if (ModelState.IsValid)
        {
            var user = await users.FindByNameAsync(model.UserName);
            var result = user == null || user.IsDisabled ? Microsoft.AspNetCore.Identity.SignInResult.Failed
                : await signIn.PasswordSignInAsync(user, model.Password, isPersistent: false, lockoutOnFailure: true);
            if (result.RequiresTwoFactor) return RedirectToAction(nameof(Verify), new { returnUrl = SafeReturn(model.ReturnUrl) });
            if (result.Succeeded) return LocalRedirect(SafeReturn(model.ReturnUrl));
            ModelState.AddModelError("", "ログインできませんでした。入力内容をご確認ください。試行が続いた場合は時間をおいて再試行してください。");
        }
        model.Password = "";
        return View(model);
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> Verify(string? returnUrl = null)
        => await signIn.GetTwoFactorAuthenticationUserAsync() == null ? RedirectToAction(nameof(Login)) : View(new DriveVerifyModel { ReturnUrl = SafeReturn(returnUrl) });

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Verify(DriveVerifyModel model)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user == null || user.IsDisabled) return RedirectToAction(nameof(Login));
        if (ModelState.IsValid)
        {
            var result = model.RecoveryCode
                ? await signIn.TwoFactorRecoveryCodeSignInAsync(model.Code.Replace(" ", ""))
                : await signIn.TwoFactorAuthenticatorSignInAsync(model.Code.Replace(" ", "").Replace("-", ""), false, false);
            if (result.Succeeded)
            {
                await signIn.SignInWithClaimsAsync(user, false, new[] { new Claim("amr", "mfa") });
                return LocalRedirect(SafeReturn(model.ReturnUrl));
            }
            ModelState.AddModelError("", "認証コードを確認してください。連続して失敗した場合は時間をおいて再試行してください。");
        }
        model.Code = "";
        return View(model);
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return RedirectToAction("Index", "Uploader");
    }

    [HttpGet, Authorize]
    public async Task<IActionResult> Authenticator() => View(await AuthenticatorModel(await RequiredUser()));

    [HttpPost, Authorize]
    public async Task<IActionResult> Authenticator(string code)
    {
        var user = await RequiredUser();
        if (user.TwoFactorEnabled) return RedirectToAction(nameof(Authenticator));
        if (!await DriveAuthentication.VerifyAuthenticatorAsync(users, user, NormalizeCode(code)))
        {
            ModelState.AddModelError("", "認証コードが正しくありません。端末の時刻もご確認ください。");
            return View(await AuthenticatorModel(user));
        }
        DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, true));
        var recovery = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray();
        await signIn.SignInWithClaimsAsync(user, false, new[] { new Claim("amr", "mfa") });
        return View("RecoveryCodes", recovery);
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> DisableTotp(string code)
    {
        var user = await RequiredUser();
        if (settings.Current.RequireTotp || user.RequireTotp) return Forbid();
        if (!await DriveAuthentication.VerifyAuthenticatorAsync(users, user, NormalizeCode(code)))
        {
            ModelState.AddModelError("", "認証コードが正しくありません。");
            return View("Authenticator", await AuthenticatorModel(user));
        }
        DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, false));
        DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user));
        await signIn.SignInAsync(user, false);
        return RedirectToAction(nameof(Authenticator));
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> RecoveryCodes(string code)
    {
        var user = await RequiredUser();
        if (!user.TwoFactorEnabled || !await DriveAuthentication.VerifyAuthenticatorAsync(users, user, NormalizeCode(code))) return Forbid();
        return View((await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray());
    }

    [HttpGet, Authorize]
    public IActionResult Password() => View(new DrivePasswordModel());

    [HttpPost, Authorize]
    public async Task<IActionResult> Password(DrivePasswordModel model)
    {
        if (ModelState.IsValid)
        {
            var user = await RequiredUser();
            var result = await users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
            if (result.Succeeded)
            {
                await signIn.RefreshSignInAsync(user);
                TempData["DriveMessage"] = "パスワードを変更しました。";
                return RedirectToAction("Index", "Explorer");
            }
            foreach (var error in result.Errors) ModelState.AddModelError("", error.Description);
        }
        model.CurrentPassword = model.NewPassword = model.ConfirmPassword = "";
        return View(model);
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Denied() { Response.StatusCode = 403; return View(); }

    private string SafeReturn(string? value) => Url.IsLocalUrl(value) ? value! : "/Explorer";
    private async Task<DriveUser> RequiredUser() => await users.GetUserAsync(User) ?? throw new UnauthorizedAccessException();
    private static string NormalizeCode(string? code) => (code ?? "").Replace(" ", "").Replace("-", "");

    private async Task<DriveAuthenticatorModel> AuthenticatorModel(DriveUser user)
    {
        var model = new DriveAuthenticatorModel { IsEnabled = user.TwoFactorEnabled, IsRequired = settings.Current.RequireTotp || user.RequireTotp };
        if (user.TwoFactorEnabled) return model;
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user));
            await signIn.RefreshSignInAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
        }
        model.SharedKey = key!;
        var uri = $"otpauth://totp/{UrlEncoder.Default.Encode("VehicleVision FileCenter")}:{UrlEncoder.Default.Encode(user.UserName!)}?secret={key}&issuer={UrlEncoder.Default.Encode("VehicleVision FileCenter")}&digits=6";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        using var svg = new SvgQRCode(data);
        model.QrDataUri = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg.GetGraphic(4)));
        return model;
    }
}
