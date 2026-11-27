// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[Authorize(Roles = DriveAccess.Administrator), AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdministrationController(DriveDbContext db, UserManager<DriveUser> users, DriveAuthSettingsStore settings, DriveSaml saml) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancel)
    {
        var list = await db.Users.AsNoTracking().OrderBy(x => x.UserName).ToListAsync(cancel);
        var admins = new Dictionary<string, bool>();
        var subjects = new Dictionary<string, string>();
        foreach (var user in list)
        {
            admins[user.Id] = await users.IsInRoleAsync(user, DriveAccess.Administrator);
            var login = (await users.GetLoginsAsync(user)).FirstOrDefault(x => x.LoginProvider == DriveSaml.Provider);
            subjects[user.Id] = login == null ? "" : user.SamlSubject;
        }
        return View(new DriveUserAdministrationModel(list, admins, subjects, settings.Current));
    }

    [HttpPost]
    public async Task<IActionResult> CreateUser(string userName, string email, string displayName, string? password, string? samlSubject, bool administrator, bool requireTotp, CancellationToken cancel)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(password) && string.IsNullOrWhiteSpace(samlSubject)) throw new ArgumentException("パスワードまたはSAML NameIDを指定してください。");
            if (!string.IsNullOrWhiteSpace(samlSubject) && string.IsNullOrWhiteSpace(settings.Current.SamlIdpIssuer)) throw new ArgumentException("先にSAMLのIdP Issuerを設定してください。");
            if (samlSubject?.Length > 1024) throw new ArgumentException("SAML NameIDが長すぎます。");
            var user = new DriveUser { UserName = userName?.Trim(), Email = email?.Trim(), DisplayName = DriveNames.Validate(displayName), RequireTotp = requireTotp, SamlSubject = samlSubject?.Trim() ?? "" };
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            DriveAuthentication.Ensure(string.IsNullOrWhiteSpace(password) ? await users.CreateAsync(user) : await users.CreateAsync(user, password));
            if (administrator) DriveAuthentication.Ensure(await users.AddToRoleAsync(user, DriveAccess.Administrator));
            if (!string.IsNullOrWhiteSpace(samlSubject)) DriveAuthentication.Ensure(await users.AddLoginAsync(user, new UserLoginInfo(DriveSaml.Provider, saml.ProviderKey(samlSubject.Trim()), "SAML")));
            await transaction.CommitAsync(cancel);
            TempData["DriveMessage"] = "ユーザーを作成しました。";
        }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> UpdateUser(string id, string displayName, string email, bool disabled, bool administrator, bool requireTotp)
    {
        var user = await users.FindByIdAsync(id);
        if (user == null) return NotFound();
        if (id == users.GetUserId(User) && (disabled || !administrator)) return BadRequest("自分自身の無効化・管理者解除はできません。");
        try
        {
            user.DisplayName = DriveNames.Validate(displayName);
            user.Email = email.Trim(); user.IsDisabled = disabled; user.RequireTotp = requireTotp;
            DriveAuthentication.Ensure(await users.UpdateAsync(user));
            bool wasAdmin = await users.IsInRoleAsync(user, DriveAccess.Administrator);
            if (administrator && !wasAdmin) DriveAuthentication.Ensure(await users.AddToRoleAsync(user, DriveAccess.Administrator));
            if (!administrator && wasAdmin) DriveAuthentication.Ensure(await users.RemoveFromRoleAsync(user, DriveAccess.Administrator));
            DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user));
            TempData["DriveMessage"] = "ユーザーを更新しました。";
        }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ResetPassword(string id, string password)
    {
        var user = await users.FindByIdAsync(id);
        if (user == null) return NotFound();
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, password);
        TempData[result.Succeeded ? "DriveMessage" : "DriveError"] = result.Succeeded ? "パスワードを再設定しました。" : string.Join(" / ", result.Errors.Select(x => x.Description));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ResetTotp(string id)
    {
        if (id == users.GetUserId(User)) return BadRequest("自分自身はアカウント設定から変更してください。");
        var user = await users.FindByIdAsync(id);
        if (user == null) return NotFound();
        DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, false));
        DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user));
        DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user));
        TempData["DriveMessage"] = "二要素認証の登録をリセットしました。必須ユーザーは次回ログイン時に再登録します。";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> BindSaml(string id, string? subject)
    {
        var user = await users.FindByIdAsync(id);
        if (user == null) return NotFound();
        if (!string.IsNullOrWhiteSpace(subject) && string.IsNullOrWhiteSpace(settings.Current.SamlIdpIssuer)) return BadRequest("IdP Issuerを先に設定してください。");
        if (subject?.Length > 1024) return BadRequest();
        // Don't remove the existing mapping until uniqueness has been checked.
        if (!string.IsNullOrWhiteSpace(subject))
        {
            var linked = await users.FindByLoginAsync(DriveSaml.Provider, saml.ProviderKey(subject.Trim()));
            if (linked != null && linked.Id != id) return BadRequest("このSAML NameIDは既に登録されています。");
        }
        foreach (var login in (await users.GetLoginsAsync(user)).Where(x => x.LoginProvider == DriveSaml.Provider))
            DriveAuthentication.Ensure(await users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey));
        if (!string.IsNullOrWhiteSpace(subject)) DriveAuthentication.Ensure(await users.AddLoginAsync(user, new UserLoginInfo(DriveSaml.Provider, saml.ProviderKey(subject.Trim()), "SAML")));
        user.SamlSubject = subject?.Trim() ?? "";
        DriveAuthentication.Ensure(await users.UpdateAsync(user));
        DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user));
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Groups(CancellationToken cancel)
        => View(new DriveGroupAdministrationModel(await db.Groups.AsNoTracking().Where(x => x.Id != DriveGroup.EveryoneId).OrderBy(x => x.Name).ToListAsync(cancel), await db.Users.AsNoTracking().Where(x => !x.IsDisabled).OrderBy(x => x.UserName).ToListAsync(cancel), await db.GroupMembers.AsNoTracking().ToListAsync(cancel)));

    [HttpPost]
    public async Task<IActionResult> CreateGroup(string name, CancellationToken cancel)
    {
        try
        {
            name = DriveNames.Validate(name);
            if (await db.Groups.AnyAsync(x => x.Name == name, cancel)) throw new ArgumentException("同じ名前のグループが存在します。");
            db.Groups.Add(new DriveGroup { Name = name }); await db.SaveChangesAsync(cancel);
        }
        catch (ArgumentException ex) { TempData["DriveError"] = ex.Message; }
        return RedirectToAction(nameof(Groups));
    }

    [HttpPost]
    public async Task<IActionResult> Member(Guid groupId, string userId, bool remove, CancellationToken cancel)
    {
        if (groupId == DriveGroup.EveryoneId) return BadRequest();
        if (!await db.Groups.AnyAsync(x => x.Id == groupId, cancel) || !await db.Users.AnyAsync(x => x.Id == userId && !x.IsDisabled, cancel)) return BadRequest();
        var member = await db.GroupMembers.FindAsync(new object[] { groupId, userId }, cancel);
        if (remove && member != null) db.GroupMembers.Remove(member);
        if (!remove && member == null) db.GroupMembers.Add(new DriveGroupMember { GroupId = groupId, UserId = userId });
        await db.SaveChangesAsync(cancel);
        return RedirectToAction(nameof(Groups));
    }

    [HttpPost]
    public async Task<IActionResult> DeleteGroup(Guid id, CancellationToken cancel)
    {
        if (id == DriveGroup.EveryoneId) return NotFound();
        var group = await db.Groups.FindAsync(new object[] { id }, cancel);
        if (group == null) return NotFound();
        db.Grants.RemoveRange(db.Grants.Where(x => x.GroupId == id));
        db.GroupMembers.RemoveRange(db.GroupMembers.Where(x => x.GroupId == id));
        db.Groups.Remove(group); await db.SaveChangesAsync(cancel);
        return RedirectToAction(nameof(Groups));
    }

    [HttpGet]
    public IActionResult Security() => View(settings.Current);

    [HttpPost]
    public IActionResult Security(bool requireTotp, bool samlEnabled, string? samlEntityId, string? samlPublicBaseUrl, string? samlIdpIssuer, string? samlSsoUrl, string? samlCertificatePem, bool samlJitEnabled, string? samlJitDomain)
    {
        try
        {
            if (samlEnabled)
            {
                using var certificate = X509Certificate2.CreateFromPem(samlCertificatePem ?? "");
                if (certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow) throw new ArgumentException("証明書の有効期間を確認してください。");
            }
            settings.Save(settings.Current with
            {
                RequireTotp = requireTotp,
                SamlEnabled = samlEnabled,
                SamlEntityId = samlEntityId?.Trim() ?? "",
                SamlPublicBaseUrl = samlPublicBaseUrl?.Trim().TrimEnd('/') ?? "",
                SamlIdpIssuer = samlIdpIssuer?.Trim() ?? "",
                SamlSsoUrl = samlSsoUrl?.Trim() ?? "",
                SamlCertificatePem = samlCertificatePem ?? "",
                SamlJitEnabled = samlJitEnabled,
                SamlJitDomain = samlJitDomain?.Trim().ToLowerInvariant() ?? ""
            });
            TempData["DriveMessage"] = "認証設定を保存しました。";
            return RedirectToAction(nameof(Security));
        }
        catch (Exception ex) when (ex is ArgumentException or System.Security.Cryptography.CryptographicException)
        {
            ModelState.AddModelError("", "認証設定を保存できませんでした。URL・証明書と、JITを有効にする場合は許可メールドメインをご確認ください。");
            return View(settings.Current);
        }
    }
}
