// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualBasic.FileIO;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DriveImportRow(int Line, string UserName, string Email, string DisplayName, string Password, string SamlSubject, string[] Groups, bool? RequireTotp, bool? Disabled, string[] Errors);
public sealed record DriveImportPlan(DriveImportRow[] Rows, bool UpdateExisting);
public sealed record DriveImportPreviewRow(int Line, string UserName, string Email, string DisplayName, string Groups, string Action, bool ChangesPassword, bool ChangesSaml, bool? RequireTotp, bool? Disabled, string SamlSubject, string[] Errors);
public sealed record DriveImportPreview(Guid Id, IReadOnlyList<DriveImportPreviewRow> Rows, bool HasErrors);
public sealed record DriveImportResult(int Created, int Updated, int Skipped);

public sealed class DriveAccountImport(DriveDbContext db, UserManager<DriveUser> users, DriveSaml saml, DriveAuthSettingsStore settings, IDataProtectionProvider protection)
{
    private IDataProtector Protector => protection.CreateProtector("DriveAccountImport.v1");
    public static DriveImportRow[] Parse(TextReader reader)
    {
        using var parser = new TextFieldParser(reader) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        var headers = parser.ReadFields() ?? throw new ArgumentException("CSVのヘッダーがありません。");
        var normalized = headers.Select(x => Regex.Replace(x.Trim('\uFEFF'), @"\[[^\]]*\]", "").Replace(" ", "").Trim().ToLowerInvariant()).ToArray();
        if (normalized.Distinct(StringComparer.OrdinalIgnoreCase).Count() != normalized.Length) throw new ArgumentException("CSVのヘッダーが重複しています。");
        int Find(params string[] aliases) => Array.FindIndex(normalized, x => aliases.Contains(x));
        int username = Find("username", "userid", "ユーザーid", "ユーザー名");
        int email = Find("email", "emailaddress", "primaryemail", "メールアドレス");
        int display = Find("displayname", "fullname", "表示名", "名前");
        int first = Find("firstname", "名"), last = Find("lastname", "姓");
        int password = Find("password", "パスワード"), subject = Find("samlsubject", "samlnameid", "nameid");
        int groups = Find("groups", "グループ"), totp = Find("requiretotp", "totp必須"), disabled = Find("disabled", "suspended", "無効");
        if (email < 0 || username < 0 && email < 0) throw new ArgumentException("CSVにはemail列が必要です。userName列を省略した場合はメールアドレスをユーザーIDにします。");
        var rows = new List<DriveImportRow>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int line = 1;
        while (!parser.EndOfData)
        {
            if (rows.Count >= 5000) throw new ArgumentException("CSVは1回5000行以内にしてください。");
            var fields = parser.ReadFields() ?? Array.Empty<string>(); line++;
            string Field(int index) => index < 0 || index >= fields.Length ? "" : fields[index];
            var errors = new List<string>();
            var mail = Field(email).Trim(); var name = username < 0 ? mail : Field(username).Trim();
            var title = Field(display).Trim();
            if (title.Length == 0) title = (Field(last).Trim() + " " + Field(first).Trim()).Trim();
            if (!names.Add(name)) errors.Add("CSV内でユーザーIDが重複しています。");
            if (!emails.Add(mail)) errors.Add("CSV内でメールアドレスが重複しています。");
            if (name.Length == 0 || name.Length > 256) errors.Add("ユーザーIDを確認してください。");
            if (mail.Length > 256 || !new EmailAddressAttribute().IsValid(mail)) errors.Add("メールアドレスを確認してください。");
            bool? Flag(int index)
            {
                var value = Field(index).Trim();
                if (value.Length == 0) return null;
                if (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
                if (value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
                errors.Add("フラグにはtrue/falseまたは1/0を指定してください。"); return null;
            }
            var pass = Field(password);
            if (pass.Length > 0 && pass.All(x => x == '*')) pass = "";
            rows.Add(new(line, name, mail, title, pass, Field(subject).Trim(), Field(groups).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), Flag(totp), Flag(disabled), errors.ToArray()));
        }
        if (rows.Count == 0) throw new ArgumentException("CSVにデータがありません。");
        return rows.ToArray();
    }

    public async Task<DriveImportPreview> PreviewAsync(TextReader reader, string creatorId, bool updateExisting, CancellationToken cancel)
    {
        var parsed = Parse(reader);
        var rows = new List<DriveImportRow>();
        var previews = new List<DriveImportPreviewRow>();
        var subjects = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in parsed)
        {
            var errors = row.Errors.ToList();
            var existing = await users.FindByNameAsync(row.UserName);
            var byEmail = await users.FindByEmailAsync(row.Email);
            bool skip = existing != null && !updateExisting;
            if (byEmail != null && byEmail.Id != existing?.Id) errors.Add("このメールアドレスは別のユーザーIDに登録されています。");
            if (existing != null && updateExisting && await users.IsInRoleAsync(existing, DriveAccess.Administrator)) errors.Add("管理者アカウントは個別のユーザー管理から変更してください。");
            string title = row.DisplayName.Length > 0 ? row.DisplayName : existing?.DisplayName ?? row.UserName;
            try { DriveNames.Validate(title); foreach (var group in row.Groups) DriveNames.Validate(group); }
            catch (ArgumentException ex) { errors.Add(ex.Message); }
            var allowed = users.Options.User.AllowedUserNameCharacters;
            if (allowed != null && row.UserName.Any(c => !allowed.Contains(c))) errors.Add("ユーザーIDに使用できない文字が含まれています。");
            if (!skip)
            {
                if (existing == null && string.IsNullOrWhiteSpace(row.Password) && row.SamlSubject.Length == 0) errors.Add("新規ユーザーにはパスワードまたはSAML NameIDが必要です。");
                if (row.Password.Length > 0)
                    foreach (var validator in users.PasswordValidators)
                        errors.AddRange((await validator.ValidateAsync(users, existing ?? new DriveUser { UserName = row.UserName, Email = row.Email }, row.Password)).Errors.Select(x => x.Description));
                if (row.SamlSubject.Length > 1024) errors.Add("SAML NameIDが長すぎます。");
                if (row.SamlSubject.Length > 0)
                {
                    if (!subjects.Add(row.SamlSubject)) errors.Add("CSV内でSAML NameIDが重複しています。");
                    if (string.IsNullOrWhiteSpace(settings.Current.SamlIdpIssuer)) errors.Add("先にSAMLのIdP Issuerを設定してください。");
                    var linked = await users.FindByLoginAsync(DriveSaml.Provider, saml.ProviderKey(row.SamlSubject));
                    if (linked != null && linked.Id != existing?.Id) errors.Add("SAML NameIDが別のユーザーに紐付いています。");
                }
            }
            var checkedRow = row with { DisplayName = title, Errors = errors.ToArray() };
            rows.Add(checkedRow);
            previews.Add(new(row.Line, row.UserName, row.Email, title, string.Join("; ", row.Groups), skip ? "スキップ" : existing == null ? "新規作成" : "更新", row.Password.Length > 0 && !skip, row.SamlSubject.Length > 0 && !skip, row.RequireTotp, row.Disabled, row.SamlSubject, checkedRow.Errors));
        }
        db.ImportJobs.RemoveRange(db.ImportJobs.Where(x => x.ExpiresUtc <= DateTime.UtcNow));
        if (rows.Any(x => x.Errors.Length > 0)) return new(Guid.Empty, previews, true);
        var job = new DriveImportJob { CreatorId = creatorId, ProtectedPlan = Protector.Protect(JsonSerializer.Serialize(new DriveImportPlan(rows.ToArray(), updateExisting))), ExpiresUtc = DateTime.UtcNow.AddMinutes(15) };
        db.ImportJobs.Add(job); await db.SaveChangesAsync(cancel);
        return new(job.Id, previews, rows.Any(x => x.Errors.Length > 0));
    }

    public async Task<DriveImportResult> ApplyAsync(Guid id, string creatorId, CancellationToken cancel)
    {
        var job = await db.ImportJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.CreatorId == creatorId && x.AppliedUtc == null && x.ExpiresUtc > DateTime.UtcNow, cancel)
            ?? throw new ArgumentException("プレビューが無効または期限切れです。CSVを選択し直してください。");
        var plan = JsonSerializer.Deserialize<DriveImportPlan>(Protector.Unprotect(job.ProtectedPlan))!;
        if (plan.Rows.Any(x => x.Errors.Length > 0)) throw new ArgumentException("エラーのあるCSVは取り込めません。");
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (await db.ImportJobs.Where(x => x.Id == id && x.CreatorId == creatorId && x.AppliedUtc == null && x.ExpiresUtc > DateTime.UtcNow).ExecuteUpdateAsync(update => update.SetProperty(x => x.AppliedUtc, DateTime.UtcNow), cancel) != 1) throw new ArgumentException("このプレビューは処理済みです。");
        int created = 0, updated = 0, skipped = 0;
        foreach (var row in plan.Rows)
        {
            var user = await users.FindByNameAsync(row.UserName);
            if (user != null && !plan.UpdateExisting) { skipped++; continue; }
            if (user != null && await users.IsInRoleAsync(user, DriveAccess.Administrator)) throw new ArgumentException("管理者アカウントはCSVから変更できません。");
            var emailOwner = await users.FindByEmailAsync(row.Email);
            if (emailOwner != null && emailOwner.Id != user?.Id) throw new ArgumentException("取り込み後にユーザー情報が変わりました。プレビューをやり直してください。");
            if (user == null)
            {
                user = new DriveUser { UserName = row.UserName, Email = row.Email, DisplayName = row.DisplayName, RequireTotp = row.RequireTotp ?? false, IsDisabled = row.Disabled ?? false };
                DriveAuthentication.Ensure(row.Password.Length == 0 ? await users.CreateAsync(user) : await users.CreateAsync(user, row.Password));
                created++;
            }
            else
            {
                user.Email = row.Email; user.DisplayName = row.DisplayName;
                if (row.RequireTotp.HasValue) user.RequireTotp = row.RequireTotp.Value;
                if (row.Disabled.HasValue) user.IsDisabled = row.Disabled.Value;
                DriveAuthentication.Ensure(await users.UpdateAsync(user));
                if (row.Password.Length > 0) DriveAuthentication.Ensure(await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), row.Password));
                DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user));
                updated++;
            }
            if (row.SamlSubject.Length > 0)
            {
                foreach (var login in (await users.GetLoginsAsync(user)).Where(x => x.LoginProvider == DriveSaml.Provider)) DriveAuthentication.Ensure(await users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey));
                DriveAuthentication.Ensure(await users.AddLoginAsync(user, new UserLoginInfo(DriveSaml.Provider, saml.ProviderKey(row.SamlSubject), "SAML")));
                user.SamlSubject = row.SamlSubject; DriveAuthentication.Ensure(await users.UpdateAsync(user));
            }
            foreach (var name in row.Groups)
            {
                var normalized = name.ToUpperInvariant();
                var group = await db.Groups.FirstOrDefaultAsync(x => x.Name.ToUpper() == normalized, cancel);
                if (group == null) { group = new DriveGroup { Name = name }; db.Groups.Add(group); await db.SaveChangesAsync(cancel); }
                if (!await db.GroupMembers.AnyAsync(x => x.GroupId == group.Id && x.UserId == user.Id, cancel)) db.GroupMembers.Add(new DriveGroupMember { GroupId = group.Id, UserId = user.Id });
            }
            await db.SaveChangesAsync(cancel);
        }
        await db.ImportJobs.Where(x => x.Id == id).ExecuteUpdateAsync(update => update.SetProperty(x => x.ProtectedPlan, ""), cancel);
        await transaction.CommitAsync(cancel);
        return new(created, updated, skipped);
    }
}
