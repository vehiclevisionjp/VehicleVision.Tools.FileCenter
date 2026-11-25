// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Data;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.Authentication;
using VehicleVision.Internal.vFileCenter.Data;
namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DrivePasskeyOptions(string Options, string Ticket);
public sealed record DrivePasskeyTicket(string Token, string Purpose, DrivePasskeyBinding Binding, string? CredentialHash);
public sealed record DrivePasskeyProof(string NativeState, string Operation = "", string Target = "");
public sealed record DrivePasskeyOutcome(bool Succeeded, bool RequiresTotp = false, string? Ticket = null, string? ReturnUrl = null);
internal sealed record DrivePasskeyLoginProof(string State, string ReturnUrl);

// Cryptographic validation is exclusively the .NET 10 Identity handler. Application policy,
// one-time state, ownership and revocation are checked before issuing any cookie or fresh grant.
public sealed class DrivePasskeys(DriveDbContext db, UserManager<DriveUser> users, SignInManager<DriveUser> signIn,
    IPasskeyHandler<DriveUser> native, DrivePasskeySettings configuration, DriveAuthSettingsStore auth,
    DrivePasskeyCeremonies ceremonies, DrivePasskeyWriteScope writes, IDataProtectionProvider protection)
{
    private const string BrowserCookie = "__Host-vFileCenter.PasskeyBrowser";
    private readonly IDataProtector tickets = protection.CreateProtector("DrivePasskeyTicket.v1");
    private readonly IDataProtector browsers = protection.CreateProtector("DrivePasskeyBrowser.v1");
    public bool Available(HttpContext context) => configuration.AllowsRequest(context);
    public static string CredentialHash(byte[] id) => Convert.ToHexString(SHA256.HashData(id));
    public static bool Operation(string operation) => operation is "add" or "rename" or "remove";
    public static byte[]? Credential(string? value)
    {
        try { if (value is null || value.Length > 1366) return null; var bytes = WebEncoders.Base64UrlDecode(value); return bytes.Length is > 0 and <= 1024 && WebEncoders.Base64UrlEncode(bytes) == value ? bytes : null; }
        catch (FormatException) { return null; }
    }
    private string? Browser(HttpContext context, bool create)
    {
        var cookie = context.Request.Cookies[BrowserCookie];
        if (cookie is not null)
        {
            try { var value = browsers.Unprotect(cookie); if (DrivePasskeyCeremonies.IsToken(value)) return value; }
            catch (CryptographicException) { }
        }
        if (!create) return null;
        var nonce = DrivePasskeyCeremonies.NewToken();
        context.Response.Cookies.Append(BrowserCookie, browsers.Protect(nonce), new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/" });
        return nonce;
    }
    private DrivePasskeyBinding Binding(HttpContext context, DriveUser? user, string browser, bool authenticated) => new(user?.Id,
        DrivePasskeyCeremonies.Hash(authenticated ? DrivePasskeySessions.Get(context.User) ?? throw new InvalidOperationException("Reauthentication is required.") : "anonymous:" + browser),
        DrivePasskeyCeremonies.Hash(browser), DrivePasskeyCeremonies.Hash(user?.SecurityStamp ?? DrivePasskeyCeremonies.NewToken()));
    private async Task<string> Issue(string purpose, DrivePasskeyBinding binding, string state, TimeSpan lifetime, string? credential = null) =>
        tickets.Protect(JsonSerializer.Serialize(new DrivePasskeyTicket(await ceremonies.IssueAsync(purpose, binding, state, lifetime, credential), purpose, binding, credential)));
    private async Task<DrivePasskeyState?> Consume(HttpContext context, string? ticket, string purpose, bool authenticated, string? credential = null)
    {
        if (!authenticated && context.User.Identity?.IsAuthenticated == true) return null;
        if (!Available(context) || ticket is null || ticket.Length > 8192 || Browser(context, false) is not { } browser) return null;
        try
        {
            var value = JsonSerializer.Deserialize<DrivePasskeyTicket>(tickets.Unprotect(ticket));
            if (value is null || value.Purpose != purpose || value.CredentialHash != credential || value.Binding.BrowserHash != DrivePasskeyCeremonies.Hash(browser)) return null;
            var session = authenticated ? DrivePasskeySessions.Get(context.User) : "anonymous:" + browser;
            if (session is null || value.Binding.SessionHash != DrivePasskeyCeremonies.Hash(session) || authenticated && value.Binding.UserId != users.GetUserId(context.User)) return null;
            return await ceremonies.ConsumeAsync(value.Token, purpose, value.Binding, credential);
        }
        catch (Exception error) when (error is CryptographicException or JsonException or ArgumentException or FormatException) { return null; }
    }
    private async Task<DriveUser?> Current(DrivePasskeyState state)
    {
        var user = state.UserId is null ? null : await users.FindByIdAsync(state.UserId);
        return user is not null && !user.IsDisabled && !string.IsNullOrEmpty(user.SecurityStamp) && DrivePasskeyCeremonies.Hash(user.SecurityStamp) == state.StampHash
            && await signIn.CanSignInAsync(user) && !await users.IsLockedOutAsync(user) ? user : null;
    }
    private bool NeedsTotp(DriveUser user) => auth.Current.RequireTotp || user.RequireTotp || user.TwoFactorEnabled;
    private async Task<bool> Totp(DriveUser user, string? code, bool recovery)
    {
        if (!NeedsTotp(user)) return true;
        if (!user.TwoFactorEnabled || string.IsNullOrWhiteSpace(code) || code.Length > 128) return false;
        var normalized = code.Replace(" ", "").Replace("-", "");
        var valid = recovery ? (await users.RedeemTwoFactorRecoveryCodeAsync(user, code.Replace(" ", ""))).Succeeded
            : await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, normalized);
        if (!valid) DriveAuthentication.Ensure(await users.AccessFailedAsync(user));
        return valid;
    }
    private async Task SignIn(DriveUser snapshot, bool mfa)
    {
        DriveAuthentication.Ensure(await users.ResetAccessFailedCountAsync(snapshot));
        var principal = await signIn.CreateUserPrincipalAsync(snapshot);
        AuthenticationMethod.Stamp(principal, AuthenticationMethod.Passkey);
        if (mfa) ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim("amr", "mfa"));
        // Uses the assertion-time snapshot, never a newer stamp fetched after revocation.
        await signIn.Context.SignInAsync(IdentityConstants.ApplicationScheme, principal);
    }
    public async Task InvalidateBrowser(HttpContext context)
    {
        if (Browser(context, false) is { } browser) await ceremonies.RevokeBrowserAsync(DrivePasskeyCeremonies.Hash(browser));
        context.Response.Cookies.Delete(BrowserCookie, new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
        context.Response.Cookies.Delete("__Host-vFileCenter.PasskeyPending", new CookieOptions { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
    }

    private static DrivePasskeyLoginProof? ReadLoginProof(string state)
    {
        try { return JsonSerializer.Deserialize<DrivePasskeyLoginProof>(state); }
        catch (JsonException) { return null; }
    }

    public async Task<DrivePasskeyOptions> LoginOptions(HttpContext context, string userName, string? returnUrl = null)
    {
        if (!Available(context) || context.User.Identity?.IsAuthenticated == true || userName.Length is < 1 or > 256) throw new InvalidOperationException("Passkey is unavailable.");
        var user = await users.FindByNameAsync(userName);
        var binding = Binding(context, user, Browser(context, true)!, false);
        // Username is resolved server-side at issuance. Completion cannot select a new subject.
        // Unrecognized names receive the same discoverable options; their state cannot authenticate.
        var options = await native.MakeRequestOptionsAsync(null, context);
        var proof = new DrivePasskeyLoginProof(options.AssertionState ?? throw new InvalidOperationException("Missing assertion state."),
            DriveNavigation.ReturnUrl(returnUrl));
        return new(options.RequestOptionsJson, await Issue("login", binding, JsonSerializer.Serialize(proof), DrivePasskeySettings.CeremonyLifetime));
    }
    public async Task<DrivePasskeyOutcome> Login(HttpContext context, string ticket, string credentialJson)
    {
        var state = await Consume(context, ticket, "login", false);
        if (state is null || ReadLoginProof(state.State) is not { } proof) return new(false);
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await Current(state);
        if (user is null) return new(false);
        var assertion = await native.PerformAssertionAsync(new PasskeyAssertionContext { HttpContext = context, CredentialJson = credentialJson, AssertionState = proof.State });
        if (!assertion.Succeeded || assertion.User?.Id != user.Id || assertion.Passkey is not { IsUserVerified: true } passkey) return new(false);
        using (writes.Enter(DrivePasskeyWriteKind.Update)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, passkey));
        if (NeedsTotp(user) && !user.TwoFactorEnabled) return new(false);
        await transaction.CommitAsync();
        if (NeedsTotp(user))
        {
            var pendingProof = new DrivePasskeyLoginProof(WebEncoders.Base64UrlEncode(passkey.CredentialId), proof.ReturnUrl);
            var pending = await Issue("login-mfa", new(state.UserId, state.SessionHash, state.BrowserHash, state.StampHash),
                JsonSerializer.Serialize(pendingProof), DrivePasskeySettings.CeremonyLifetime);
            return new(true, true, pending);
        }
        await SignIn(user, false);
        return new(true, ReturnUrl: DriveNavigation.ReturnUrl(proof.ReturnUrl));
    }
    public async Task<string?> CompleteTotp(HttpContext context, string ticket, string code, bool recovery)
    {
        var state = await Consume(context, ticket, "login-mfa", false);
        if (state is null || ReadLoginProof(state.State) is not { } proof) return null;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await Current(state);
        var id = Credential(proof.State);
        if (user is null || id is null || await users.GetPasskeyAsync(user, id) is null || !NeedsTotp(user)) return null;
        if (!await Totp(user, code, recovery)) { await transaction.CommitAsync(); return null; }
        await transaction.CommitAsync();
        await SignIn(user, true);
        return DriveNavigation.ReturnUrl(proof.ReturnUrl);
    }
    private async Task<DriveUser?> Authenticated(HttpContext context)
    {
        var user = await users.GetUserAsync(context.User);
        return user is not null && !user.IsDisabled && !await users.IsLockedOutAsync(user) && await signIn.CanSignInAsync(user)
            && context.User.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType) == user.SecurityStamp && DrivePasskeySessions.Get(context.User) is not null ? user : null;
    }
    public async Task<string?> PasswordFresh(HttpContext context, string password, string code, bool recovery, string operation, string target)
    {
        // Caller must enforce local CIDR BEFORE this method: also enforce here to prevent a future bypass.
        if (!Available(context) || !Operation(operation) || !context.RequestServices.GetRequiredService<DriveLocalPasswordAccess>().Allows(context)) return null;
        var browser = Browser(context, true)!; // DP may initialize its database key ring: do this before acquiring the Identity write transaction.
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await Authenticated(context);
        if (user is null || !(await signIn.CheckPasswordSignInAsync(user, password, true)).Succeeded) { await transaction.CommitAsync(); return null; }
        if (!await Totp(user, code, recovery)) { await transaction.CommitAsync(); return null; }
        var binding = Binding(context, user, browser, true);
        await transaction.CommitAsync();
        return await Issue("fresh-" + operation, binding, "", DrivePasskeySettings.FreshLifetime, TargetHash(operation, target));
    }
    public async Task<DrivePasskeyOptions> FreshOptions(HttpContext context, string operation, string target)
    {
        if (!Available(context) || !Operation(operation) || await Authenticated(context) is not { } user) throw new InvalidOperationException("Reauthentication is required.");
        var options = await native.MakeRequestOptionsAsync(user, context);
        var proof = JsonSerializer.Serialize(new DrivePasskeyProof(options.AssertionState, operation, target));
        return new(options.RequestOptionsJson, await Issue("fresh-assert", Binding(context, user, Browser(context, true)!, true), proof, DrivePasskeySettings.CeremonyLifetime));
    }
    public async Task<string?> Fresh(HttpContext context, string ticket, string credentialJson, string code, bool recovery)
    {
        var state = await Consume(context, ticket, "fresh-assert", true);
        if (state is null) return null;
        var proof = JsonSerializer.Deserialize<DrivePasskeyProof>(state.State);
        if (proof is null || !Operation(proof.Operation)) return null;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await Current(state); if (user is null) return null;
        var result = await native.PerformAssertionAsync(new PasskeyAssertionContext { HttpContext = context, CredentialJson = credentialJson, AssertionState = proof.NativeState });
        if (!result.Succeeded || result.User?.Id != user.Id || result.Passkey is not { IsUserVerified: true } passkey) return null;
        using (writes.Enter(DrivePasskeyWriteKind.Update)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, passkey));
        if (!await Totp(user, code, recovery)) { await transaction.CommitAsync(); return null; }
        await transaction.CommitAsync();
        return await Issue("fresh-" + proof.Operation, new(state.UserId, state.SessionHash, state.BrowserHash, state.StampHash), "", DrivePasskeySettings.FreshLifetime, TargetHash(proof.Operation, proof.Target));
    }
    private static string? TargetHash(string operation, string target) => operation == "add" ? null : Credential(target) is { } id ? CredentialHash(id) : throw new ArgumentException("Invalid credential.");
    public async Task<DrivePasskeyOptions?> RegistrationOptions(HttpContext context, string grant)
    {
        var state = await Consume(context, grant, "fresh-add", true);
        if (state is null || await Current(state) is not { } user) return null;
        var options = await native.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = user.Id, Name = user.UserName!, DisplayName = user.DisplayName }, context);
        return new(options.CreationOptionsJson, await Issue("register", new(state.UserId, state.SessionHash, state.BrowserHash, state.StampHash), options.AttestationState, DrivePasskeySettings.CeremonyLifetime));
    }
    public async Task<bool> Register(HttpContext context, string ticket, string credentialJson, string name)
    {
        if (name.Length is < 1 or > 100 || name.Any(char.IsControl)) return false;
        var state = await Consume(context, ticket, "register", true);
        if (state is null) return false;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await Current(state); if (user is null || (await users.GetPasskeysAsync(user)).Count >= 20) return false;
        var result = await native.PerformAttestationAsync(new PasskeyAttestationContext { HttpContext = context, CredentialJson = credentialJson, AttestationState = state.State });
        if (!result.Succeeded || result.UserEntity?.Id != user.Id || result.Passkey is not { IsUserVerified: true } passkey) return false;
        passkey.Name = name;
        using (writes.Enter(DrivePasskeyWriteKind.Create)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, passkey));
        DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user));
        await transaction.CommitAsync();
        await ceremonies.RevokeAsync(user.Id); await signIn.SignOutAsync(); return true;
    }
    public async Task<bool> Change(HttpContext context, string grant, string operation, string target, string name)
    {
        if (operation is not ("rename" or "remove") || operation == "rename" && (name.Length is < 1 or > 100 || name.Any(char.IsControl))) return false;
        var id = Credential(target); if (id is null) return false;
        var state = await Consume(context, grant, "fresh-" + operation, true, CredentialHash(id));
        if (state is null) return false;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var user = await Current(state); if (user is null || await users.GetPasskeyAsync(user, id) is not { } passkey) return false;
        if (operation == "remove") { using (writes.Enter(DrivePasskeyWriteKind.Remove)) DriveAuthentication.Ensure(await users.RemovePasskeyAsync(user, id)); }
        else { passkey.Name = name; using (writes.Enter(DrivePasskeyWriteKind.Update)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, passkey)); }
        DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user));
        await transaction.CommitAsync();
        await ceremonies.RevokeAsync(user.Id); await signIn.SignOutAsync(); return true;
    }
}
