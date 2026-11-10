// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VehicleVision.Internal.Authentication;
using VehicleVision.Internal.vFileCenter.Controllers;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Models;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveLocalPasswordAccessTests
{
    [Fact]
    public void MissingAllowlistDeniesLocalPasswordButSamlSessionRemainsIndependent()
    {
        var access = new DriveLocalPasswordAccess(new());
        var context = new DefaultHttpContext(); context.Connection.RemoteIpAddress = IPAddress.Loopback;
        Assert.False(access.Allows(context));
        context.User = new(new ClaimsIdentity([AuthenticationMethod.Claim(AuthenticationMethod.Saml)], "cookie"));
        Assert.True(access.AllowsSession(context));
        context.User = new(new ClaimsIdentity([AuthenticationMethod.Claim(AuthenticationMethod.Saml), AuthenticationMethod.Claim(AuthenticationMethod.Saml)], "cookie"));
        Assert.False(access.AllowsSession(context));
    }

    [Fact]
    public async Task HostAutomaticForwardingCannotInstallABroaderPolicyBeforeTheAppGate()
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        var services = new ServiceCollection(); services.AddLogging();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.All;
            options.KnownProxies.Clear(); options.KnownIPNetworks.Clear();
        });
        services.AddDriveServices(f.Paths);
        using var provider = services.BuildServiceProvider();
        Assert.Equal(ForwardedHeaders.None, provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value.ForwardedHeaders);
    }

    [Fact]
    public async Task OnlyExplicitProxiesCanSupplyAResolvedClientAddress()
    {
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(new DriveLocalPasswordAccess(new() { AllowedNetworks = ["192.0.2.0/24", "203.0.113.0/24"], TrustedProxies = ["203.0.113.7"] }));
        await using var app = builder.Build();
        app.Use((context, next) => { context.Connection.RemoteIpAddress = context.Request.Headers["Test-Peer"] is var value && IPAddress.TryParse(value, out var ip) ? ip : null; return next(); });
        app.UseDriveForwarding();
        app.Run(context => context.Response.WriteAsync(app.Services.GetRequiredService<DriveLocalPasswordAccess>().Allows(context) ? "allowed" : "denied"));
        await app.StartAsync(); using var client = app.GetTestClient();
        async Task Check(string? peer, string? forwarded, string expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/");
            if (peer != null) request.Headers.Add("Test-Peer", peer);
            if (forwarded != null) request.Headers.Add("X-Forwarded-For", forwarded);
            request.Headers.Add("X-Original-For", "192.0.2.25");
            Assert.Equal(expected, await (await client.SendAsync(request)).Content.ReadAsStringAsync());
        }
        await Check("192.0.2.25", null, "allowed");
        await Check("198.51.100.9", "192.0.2.25", "denied");
        await Check("203.0.113.7", "192.0.2.25", "allowed");
        await Check("203.0.113.7", null, "denied");
        await Check("203.0.113.7", "invalid", "denied");
        await Check("203.0.113.7", "192.0.2.25, 198.51.100.9", "denied");
        await Check(null, "192.0.2.25", "denied");
    }

    [Fact]
    public async Task RejectedPasswordPostDoesNotReachPasswordVerificationOrLockout()
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddLogging(); builder.Services.AddRouting(); builder.Services.AddAuthorization(); builder.Services.AddDriveServices(f.Paths);
        await using var app = builder.Build(); await app.Services.InitializeDriveAsync();
        app.Run(async context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.9");
            var controller = Controller(context);
            var result = await controller.Login(new DriveLoginModel { UserName = "admin", Password = "wrong" });
            context.Response.StatusCode = Assert.IsType<StatusCodeResult>(result).StatusCode;
        });
        await app.StartAsync(); using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/"); request.Headers.Add("X-Forwarded-For", "192.0.2.25");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        using var scope = app.Services.CreateScope(); var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        Assert.Equal(0, await users.GetAccessFailedCountAsync((await users.FindByNameAsync("admin"))!));
    }

    [Theory]
    [InlineData(AuthenticationMethod.LocalPassword, false)]
    [InlineData(AuthenticationMethod.Saml, true)]
    public async Task TwoFactorContinuationRetainsItsVerifiedAuthenticationMethod(string method, bool outsideAllowed)
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddLogging(); builder.Services.AddRouting(); builder.Services.AddAuthorization(); builder.Services.AddDriveServices(f.Paths);
        await using var app = builder.Build(); await app.Services.InitializeDriveAsync();
        string userId; string recovery;
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); var user = (await users.FindByNameAsync("admin"))!;
            DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user)); DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, true));
            recovery = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 2))!.First(); userId = user.Id;
        }
        app.Use((context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["Test-Peer"].ToString()); return next(); });
        app.UseSession(); app.UseAuthentication();
        app.Run(async context =>
        {
            if (context.Request.Path == "/pending")
            {
                await DriveSignInMethods.StampPendingAsync(context, userId, method, method == AuthenticationMethod.Saml ? DriveSaml.Provider : null);
                return;
            }
            var result = await Controller(context).Verify(new DriveVerifyModel { Code = recovery, RecoveryCode = true });
            context.Response.StatusCode = result is StatusCodeResult status ? status.StatusCode : result is LocalRedirectResult ? 200 : 500;
        });
        await app.StartAsync(); using var client = app.GetTestClient(); client.DefaultRequestHeaders.Add("Test-Peer", "192.0.2.25");
        var pending = await client.GetAsync("/pending");
        client.DefaultRequestHeaders.Add("Cookie", pending.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        client.DefaultRequestHeaders.Remove("Test-Peer"); client.DefaultRequestHeaders.Add("Test-Peer", "198.51.100.9");
        Assert.Equal(outsideAllowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await client.PostAsync("/verify", null)).StatusCode);
        if (!outsideAllowed)
        {
            client.DefaultRequestHeaders.Remove("Test-Peer"); client.DefaultRequestHeaders.Add("Test-Peer", "192.0.2.25");
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/verify", null)).StatusCode);
        }
    }

    [Theory]
    [InlineData(AuthenticationMethod.LocalPassword, "anonymous")]
    [InlineData(AuthenticationMethod.Passkey, "anonymous")]
    [InlineData(AuthenticationMethod.Saml, AuthenticationMethod.Saml)]
    [InlineData(null, "anonymous")]
    public async Task ExistingLocalSessionsCannotBeUsedOutsideButSamlAndAnonymousGuestRoutesRemain(string? method, string expected)
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddLogging(); builder.Services.AddRouting(); builder.Services.AddAuthorization(); builder.Services.AddDriveServices(f.Paths);
        await using var app = builder.Build(); await app.Services.InitializeDriveAsync();
        app.Use((context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["Test-Peer"].ToString()); return next(); });
        app.UseSession(); app.UseAuthentication(); app.UseDriveAccountPolicy();
        app.Run(async context =>
        {
            if (context.Request.Path == "/login")
            {
                var users = context.RequestServices.GetRequiredService<UserManager<DriveUser>>(); var signIn = context.RequestServices.GetRequiredService<SignInManager<DriveUser>>();
                await signIn.SignInWithClaimsAsync((await users.FindByNameAsync("admin"))!, false, method == null ? [] : [AuthenticationMethod.Claim(method)]); return;
            }
            await context.Response.WriteAsync(context.Request.Path == "/guest" ? "guest" : context.User.Identity?.IsAuthenticated == true ? AuthenticationMethod.Get(context.User) : "anonymous");
        });
        await app.StartAsync(); using var client = app.GetTestClient(); client.DefaultRequestHeaders.Add("Test-Peer", "192.0.2.25");
        var login = await client.GetAsync("/login"); client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        client.DefaultRequestHeaders.Remove("Test-Peer"); client.DefaultRequestHeaders.Add("Test-Peer", "198.51.100.9");
        Assert.Equal(expected, await client.GetStringAsync("/status")); Assert.Equal("guest", await client.GetStringAsync("/guest"));
    }

    [Theory]
    [InlineData(1, "192.0.2.25, 203.0.113.8", "denied")]
    [InlineData(2, "192.0.2.25, 203.0.113.8", "allowed")]
    [InlineData(2, "198.51.100.9, 203.0.113.8", "denied")]
    public async Task IncompleteKnownProxyChainIsNotTreatedAsAnOfficeClient(int limit, string forwarded, string expected)
    {
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(new DriveLocalPasswordAccess(new() { AllowedNetworks = ["192.0.2.0/24", "203.0.113.0/24"], TrustedProxies = ["203.0.113.7", "203.0.113.8"], ForwardLimit = limit }));
        await using var app = builder.Build();
        app.Use((context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7"); return next(); });
        app.UseDriveForwarding();
        app.Run(context => context.Response.WriteAsync(app.Services.GetRequiredService<DriveLocalPasswordAccess>().Allows(context) ? "allowed" : "denied"));
        await app.StartAsync(); using var client = app.GetTestClient(); client.DefaultRequestHeaders.Add("X-Forwarded-For", forwarded);
        Assert.Equal(expected, await client.GetStringAsync("/"));
    }

    [Theory]
    [InlineData(AuthenticationMethod.Saml, AuthenticationMethod.Saml + ":mfa")]
    [InlineData(AuthenticationMethod.LocalPassword, "anonymous")]
    [InlineData(AuthenticationMethod.Passkey, AuthenticationMethod.Passkey + ":mfa")]
    public async Task SecurityStampRefreshRetainsOnlyVerifiedMethodAndMfaAndStillEnforcesOfficeAccess(string method, string outsideExpected)
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        if (method == AuthenticationMethod.Passkey) File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "Passkeys.json"), JsonSerializer.Serialize(new DrivePasskeySettings { Enabled = true, Origin = "https://filecenter.example.invalid", RpId = "filecenter.example.invalid" }));
        var clock = new RefreshClock();
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddLogging(); builder.Services.AddRouting(); builder.Services.AddAuthorization(); builder.Services.AddDriveServices(f.Paths);
        builder.Services.ConfigureApplicationCookie(options => options.TimeProvider = clock);
        builder.Services.Configure<SecurityStampValidatorOptions>(options => options.TimeProvider = clock);
        await using var app = builder.Build(); await app.Services.InitializeDriveAsync();
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); var user = (await users.FindByNameAsync("admin"))!;
            DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, true));
        }
        app.Use((context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["Test-Peer"].ToString()); return next(); });
        app.UseSession(); app.UseAuthentication(); app.UseDriveAccountPolicy();
        app.Run(async context =>
        {
            if (context.Request.Path == "/login")
            {
                var users = context.RequestServices.GetRequiredService<UserManager<DriveUser>>(); var signIn = context.RequestServices.GetRequiredService<SignInManager<DriveUser>>();
                await signIn.SignInWithClaimsAsync((await users.FindByNameAsync("admin"))!, false, [AuthenticationMethod.Claim(method), new Claim("amr", "mfa"), new Claim("old-extra", "discard")]); return;
            }
            if (context.User.Identity?.IsAuthenticated != true) { await context.Response.WriteAsync("anonymous"); return; }
            Assert.False(context.User.HasClaim("old-extra", "discard"));
            await context.Response.WriteAsync(AuthenticationMethod.Get(context.User) + (context.User.HasClaim("amr", "mfa") ? ":mfa" : ":missing"));
        });
        await app.StartAsync(); using var client = app.GetTestClient(); client.DefaultRequestHeaders.Add("Test-Peer", "192.0.2.25");
        var login = await client.GetAsync("/login"); client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(x => x.StartsWith("VehicleVision.FileCenter=")).Split(';')[0]);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(method + ":mfa", await client.GetStringAsync("/protected"));
        client.DefaultRequestHeaders.Remove("Test-Peer"); client.DefaultRequestHeaders.Add("Test-Peer", "198.51.100.9");
        Assert.Equal(outsideExpected, await client.GetStringAsync("/protected"));
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync((await users.FindByNameAsync("admin"))!));
        }
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("anonymous", await client.GetStringAsync("/protected"));
    }

    private sealed class RefreshClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan value) => now += value;
    }

    private static AccountController Controller(HttpContext context)
    {
        var controller = ActivatorUtilities.CreateInstance<AccountController>(context.RequestServices);
        controller.ControllerContext = new ControllerContext { HttpContext = context, RouteData = new RouteData(), ActionDescriptor = new ControllerActionDescriptor() };
        controller.Url = new UrlHelper(controller.ControllerContext);
        return controller;
    }
    private static void Prepare(DriveTestFixture f)
    {
        Directory.CreateDirectory(f.Paths.IdentityDirectory);
        File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "Infrastructure.json"), JsonSerializer.Serialize(new DriveInfrastructureSettings { DatabaseConnectionString = new SqliteConnectionStringBuilder { DataSource = f.Paths.DatabaseFile, Pooling = false, ForeignKeys = true }.ToString() }));
        File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "LocalPasswordAccess.json"), JsonSerializer.Serialize(new DriveLocalPasswordSettings { AllowedNetworks = ["192.0.2.0/24"] }));
    }
}


