// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Data;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.Authentication;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;
namespace VehicleVision.Internal.vFileCenter.Tests;

public sealed class DrivePasskeyNativeTests
{
    [Fact]
    public async Task NativeSignedAttestationAndAssertionSucceedButUvOriginRpAndSignatureFailuresDoNot()
    {
        await using var f = await NativeFixture.Create(); using var key = new SyntheticPasskey();
        using var scope = f.Provider.CreateScope(); var context = f.Context(scope.ServiceProvider);
        var native = scope.ServiceProvider.GetRequiredService<IPasskeyHandler<DriveUser>>(); var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); var user = (await users.FindByNameAsync("admin"))!;
        var options = await native.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = user.Id, Name = user.UserName!, DisplayName = "test" }, context);
        var attestation = await native.PerformAttestationAsync(new() { HttpContext = context, AttestationState = options.AttestationState, CredentialJson = key.Create(options.CreationOptionsJson) });
        Assert.True(attestation.Succeeded, attestation.Failure?.Message); Assert.True(attestation.Passkey!.IsUserVerified);
        var db = scope.ServiceProvider.GetRequiredService<DriveDbContext>(); var writes = scope.ServiceProvider.GetRequiredService<DrivePasskeyWriteScope>();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable)) { using (writes.Enter(DrivePasskeyWriteKind.Create)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, attestation.Passkey)); await tx.CommitAsync(); }
        var request = await native.MakeRequestOptionsAsync(null, context);
        var valid = await native.PerformAssertionAsync(new() { HttpContext = context, AssertionState = request.AssertionState, CredentialJson = key.Assert(request.RequestOptionsJson, user.Id) });
        Assert.True(valid.Succeeded, valid.Failure?.Message); Assert.Equal(user.Id, valid.User!.Id);
        foreach (var json in new[] { key.Assert(request.RequestOptionsJson, user.Id, uv: false), key.Assert(request.RequestOptionsJson, user.Id, origin: "https://evil.example.invalid"), key.Assert(request.RequestOptionsJson, user.Id, rpOverride: "evil.example.invalid"), key.Assert(request.RequestOptionsJson, user.Id, corrupt: true) })
            Assert.False((await native.PerformAssertionAsync(new() { HttpContext = context, AssertionState = request.AssertionState, CredentialJson = json })).Succeeded);
        var other = await native.MakeRequestOptionsAsync(null, context);
        Assert.False((await native.PerformAssertionAsync(new() { HttpContext = context, AssertionState = other.AssertionState, CredentialJson = key.Assert(request.RequestOptionsJson, user.Id) })).Succeeded);
        Assert.False((await native.PerformAttestationAsync(new() { HttpContext = context, AttestationState = options.AttestationState, CredentialJson = key.Create(options.CreationOptionsJson, uv: false) })).Succeeded);
    }

    [Fact]
    public async Task IssuanceStampSessionAndOneTimeProofAreEnforcedAcrossNativeLoginAndRevocation()
    {
        await using var f = await NativeFixture.Create(); using var key = new SyntheticPasskey(); await f.Enroll(key);
        var first = await f.LoginOptions();
        var userId = await f.UserId();
        await f.WithUsers(async (users, user) => { DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user)); });
        Assert.False((await f.Login(first, key.Assert(first.Options, userId))).Succeeded); // options -> revocation -> old signed assertion
        var second = await f.LoginOptions();
        var good = key.Assert(second.Options, userId);
        Assert.False((await f.Login(second, good, browser: "different")).Succeeded);
        var success = await f.Login(second, good);
        Assert.True(success.Succeeded); Assert.False(success.RequiresTotp);
        Assert.False((await f.Login(second, good)).Succeeded);
        var bad = await f.LoginOptions(); Assert.False((await f.Login(bad, key.Assert(bad.Options, userId, corrupt: true))).Succeeded);
        Assert.False((await f.Login(bad, key.Assert(bad.Options, userId))).Succeeded); // native failure still consumes
        var unknown = await f.LoginOptions("unknown-account"); Assert.False((await f.Login(unknown, key.Assert(unknown.Options, userId))).Succeeded);
        var locked = await f.LoginOptions();
        await f.WithUsers(async (users, user) => DriveAuthentication.Ensure(await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(15))));
        Assert.False((await f.Login(locked, key.Assert(locked.Options, userId))).Succeeded);
        await f.WithUsers(async (users, user) => DriveAuthentication.Ensure(await users.SetLockoutEndDateAsync(user, null)));        var disabled = await f.LoginOptions();
        await f.WithUsers(async (users, user) => { user.IsDisabled = true; DriveAuthentication.Ensure(await users.UpdateAsync(user)); });
        Assert.False((await f.Login(disabled, key.Assert(disabled.Options, userId))).Succeeded);
    }

    [Fact]
    public async Task ManagementRequiresFreshPurposeAndActualLoginSessionAndChangesRevokeOldProofs()
    {
        await using var f = await NativeFixture.Create(); using var key = new SyntheticPasskey();
        await f.Authenticate();
        var grant = await f.PasswordFresh("add"); Assert.NotNull(grant);
        await f.Authenticate(); // logout/relogin: same browser/user/stamp, different logical login session
        Assert.Null(await f.RegistrationOptions(grant!));
        grant = await f.PasswordFresh("add");
        var options = await f.RegistrationOptions(grant!); Assert.NotNull(options);
        Assert.Null(await f.RegistrationOptions(grant!));
        await f.Authenticate(); Assert.False(await f.Register(options!, key.Create(options!.Options), "test key"));
        grant = await f.PasswordFresh("add"); options = await f.RegistrationOptions(grant!);
        Assert.True(await f.Register(options!, key.Create(options!.Options), "test key"));
        Assert.False(await f.Register(options!, key.Create(options!.Options), "duplicate"));
        await f.Authenticate();
        var target = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(key.Id);
        var wrongPurpose = await f.PasswordFresh("rename", target);
        Assert.False(await f.Change(wrongPurpose!, "remove", target, ""));
        var pending = await f.LoginOptions();
        Assert.True(await f.Change(wrongPurpose!, "rename", target, "renamed key"));
        Assert.False((await f.Login(pending, key.Assert(pending.Options, await f.UserId()))).Succeeded);
        await f.Authenticate();
        var remove = await f.PasswordFresh("remove", target);
        Assert.True(await f.Change(remove!, "remove", target, ""));
        var login = await f.LoginOptions(); Assert.False((await f.Login(login, key.Assert(login.Options, await f.UserId()))).Succeeded);
        await f.Authenticate(); Assert.False(await f.Change(remove!, "remove", target, ""));
    }

    [Fact]
    public async Task PasskeyCannotBypassRequiredTotpAndPendingProofExpiresOnStampChangeOrReplay()
    {
        await using var f = await NativeFixture.Create(); using var key = new SyntheticPasskey(); await f.Enroll(key);
        await f.WithUsers(async (users, user) => { user.RequireTotp = true; DriveAuthentication.Ensure(await users.UpdateAsync(user)); });
        var options = await f.LoginOptions(); Assert.False((await f.Login(options, key.Assert(options.Options, await f.UserId()))).Succeeded); // setup required, no silent MFA grant
        string secret = "";
        await f.WithUsers(async (users, user) => { DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user)); secret = (await users.GetAuthenticatorKeyAsync(user))!; DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, true)); });
        options = await f.LoginOptions(); var pending = await f.Login(options, key.Assert(options.Options, await f.UserId()));
        Assert.True(pending.Succeeded); Assert.True(pending.RequiresTotp); Assert.False(await f.Totp(pending.Ticket!, "not-valid")); Assert.False(await f.Totp(pending.Ticket!, Totp(secret)));
        options = await f.LoginOptions(); pending = await f.Login(options, key.Assert(options.Options, await f.UserId()));
        await f.WithUsers(async (users, user) => DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync(user)));
        Assert.False(await f.Totp(pending.Ticket!, Totp(secret)));
        options = await f.LoginOptions(); pending = await f.Login(options, key.Assert(options.Options, await f.UserId()));
        Assert.True(await f.Totp(pending.Ticket!, Totp(secret))); Assert.False(await f.Totp(pending.Ticket!, Totp(secret)));
        string recoveryCode = "";
        await f.WithUsers(async (users, user) => { recoveryCode = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 1))!.Single(); });
        options = await f.LoginOptions(); pending = await f.Login(options, key.Assert(options.Options, await f.UserId()));
        Assert.True(await f.Totp(pending.Ticket!, recoveryCode, true));
        options = await f.LoginOptions(); pending = await f.Login(options, key.Assert(options.Options, await f.UserId()));
        Assert.False(await f.Totp(pending.Ticket!, recoveryCode, true));
    }
    private static string Totp(string secret)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>(); var buffer = 0; var bits = 0;
        foreach(var c in secret.ToUpperInvariant()) { buffer = (buffer << 5) | alphabet.IndexOf(c); bits += 5; if (bits >= 8) { bits -= 8; bytes.Add((byte)(buffer >> bits)); } }
        var time = new byte[8]; System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(time, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = System.Security.Cryptography.HMACSHA1.HashData(bytes.ToArray(), time); var offset = hash[^1] & 15;
        var value = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset)) & 0x7fffffff;
        return (value % 1000000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }
    private sealed class NativeFixture : IAsyncDisposable
    {
        public ServiceProvider Provider { get; private set; } = null!;
        private readonly string root = Path.Combine(Path.GetTempPath(), "FileCenterPasskey_" + Guid.NewGuid().ToString("N"));
        private string browser = "";
        private ClaimsPrincipal? authenticated;
        public static async Task<NativeFixture> Create()
        {
            var f = new NativeFixture(); var paths = new DrivePaths(f.root); Directory.CreateDirectory(paths.IdentityDirectory);
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "Infrastructure.json"), JsonSerializer.Serialize(new DriveInfrastructureSettings { DatabaseConnectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabaseFile, Pooling = false, ForeignKeys = true }.ToString() }));
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "Passkeys.json"), JsonSerializer.Serialize(new DrivePasskeySettings { Enabled = true, Origin = "https://filecenter.example.invalid", RpId = "filecenter.example.invalid" }));
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "LocalPasswordAccess.json"), JsonSerializer.Serialize(new DriveLocalPasswordSettings { AllowedNetworks = ["192.0.2.0/24"] }));
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "InitialAdministrator.json"), JsonSerializer.Serialize(new DriveAuthentication.InitialAdministrator("admin", "Test-onlyPassword!123", "admin@example.invalid")));
            var services = new ServiceCollection(); services.AddLogging(); services.AddRouting(); services.AddAuthorization(); services.AddDriveServices(paths);
            f.Provider = services.BuildServiceProvider(); await f.Provider.InitializeDriveAsync(); return f;
        }
        public HttpContext Context(IServiceProvider services, string? browserOverride = null, bool auth = false)
        {
            var context = new DefaultHttpContext { RequestServices = services }; context.Request.Scheme = "https"; context.Request.Host = new("filecenter.example.invalid"); context.Request.Method = "POST"; context.Request.Headers.Origin = "https://filecenter.example.invalid"; context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.25");
            if ((browserOverride ?? browser).Length != 0) context.Request.Headers.Cookie = "__Host-vFileCenter.PasskeyBrowser=" + (browserOverride ?? browser);
            if (auth && authenticated is not null) context.User = authenticated;
            services.GetRequiredService<IHttpContextAccessor>().HttpContext = context; return context;
        }
        public async Task<string> UserId() { using var scope = Provider.CreateScope(); return (await scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>().FindByNameAsync("admin"))!.Id; }
        public async Task WithUsers(Func<UserManager<DriveUser>, DriveUser, Task> action) { using var scope = Provider.CreateScope(); var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); await action(users, (await users.FindByNameAsync("admin"))!); }
        public async Task Enroll(SyntheticPasskey key)
        {
            using var scope = Provider.CreateScope(); var services = scope.ServiceProvider; var context = Context(services); var users = services.GetRequiredService<UserManager<DriveUser>>(); var user = (await users.FindByNameAsync("admin"))!; var native = services.GetRequiredService<IPasskeyHandler<DriveUser>>();
            var options = await native.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = user.Id, Name = user.UserName!, DisplayName = "test" }, context); var result = await native.PerformAttestationAsync(new() { HttpContext = context, AttestationState = options.AttestationState, CredentialJson = key.Create(options.CreationOptionsJson) });
            Assert.True(result.Succeeded, result.Failure?.Message);
            var db = services.GetRequiredService<DriveDbContext>(); await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            using (services.GetRequiredService<DrivePasskeyWriteScope>().Enter(DrivePasskeyWriteKind.Create)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, result.Passkey!)); await tx.CommitAsync();
        }
        public async Task<DrivePasskeyOptions> LoginOptions(string userName = "admin")
        {
            using var scope = Provider.CreateScope(); var context = Context(scope.ServiceProvider); var result = await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().LoginOptions(context, userName);
            if (context.Response.Headers.SetCookie.Count > 0) browser = context.Response.Headers.SetCookie.First(x => x!.StartsWith("__Host-vFileCenter.PasskeyBrowser="))!.Split(';')[0].Split('=', 2)[1]; return result;
        }
        public async Task<DrivePasskeyOutcome> Login(DrivePasskeyOptions options, string credential, string? browser = null)
        { using var scope = Provider.CreateScope(); return await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().Login(Context(scope.ServiceProvider, browser), options.Ticket, credential); }
        private void Capture(HttpContext context) { if (context.Response.Headers.SetCookie.Any(x => x!.StartsWith("__Host-vFileCenter.PasskeyBrowser="))) browser = context.Response.Headers.SetCookie.First(x => x!.StartsWith("__Host-vFileCenter.PasskeyBrowser="))!.Split(';')[0].Split('=', 2)[1]; }
        public async Task Authenticate() { using var scope = Provider.CreateScope(); var context = Context(scope.ServiceProvider); var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); authenticated = await scope.ServiceProvider.GetRequiredService<SignInManager<DriveUser>>().CreateUserPrincipalAsync((await users.FindByNameAsync("admin"))!); DrivePasskeySessions.New(authenticated); }
        public async Task<string?> PasswordFresh(string operation, string target = "") { using var scope = Provider.CreateScope(); var context = Context(scope.ServiceProvider, auth: true); var result = await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().PasswordFresh(context, "Test-onlyPassword!123", "", false, operation, target); Capture(context); return result; }
        public async Task<DrivePasskeyOptions?> RegistrationOptions(string grant) { using var scope = Provider.CreateScope(); return await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().RegistrationOptions(Context(scope.ServiceProvider, auth: true), grant); }
        public async Task<bool> Register(DrivePasskeyOptions options, string json, string name) { using var scope = Provider.CreateScope(); return await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().Register(Context(scope.ServiceProvider, auth: true), options.Ticket, json, name); }
        public async Task<bool> Change(string grant, string operation, string target, string name) { using var scope = Provider.CreateScope(); return await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().Change(Context(scope.ServiceProvider, auth: true), grant, operation, target, name); }
        public async Task<bool> Totp(string ticket, string code, bool recovery = false) { using var scope = Provider.CreateScope(); return await scope.ServiceProvider.GetRequiredService<DrivePasskeys>().CompleteTotp(Context(scope.ServiceProvider), ticket, code, recovery) is not null; }        public async ValueTask DisposeAsync() { await Provider.DisposeAsync(); if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "FileCenterPasskey_"), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(); Directory.Delete(root, true); }
    }
}
