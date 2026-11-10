// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.Authentication;
using VehicleVision.Internal.vFileCenter.Controllers;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;
namespace VehicleVision.Internal.vFileCenter.Tests;
public sealed class DrivePasskeyHttpTests
{
    [Fact]
    public async Task RealMvcAntiforgeryOriginHostAndLogicalSessionEnforceManagementBoundaries()
    {
        await using var f = await HttpFixture.Create();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Post("/Passkey/LoginOptions", new() { ["userName"] = "admin" }, csrf: false)).StatusCode);
        await f.Token();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Post("/Passkey/LoginOptions", new() { ["userName"] = "admin" }, origin: "https://evil.example.invalid")).StatusCode);
        var options = await f.Post("/Passkey/LoginOptions", new() { ["userName"] = "admin" }); Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        Assert.DoesNotContain("AssertionState", await options.Content.ReadAsStringAsync());
        await f.TestLogin();
        var grantResponse = await f.Post("/Passkey/PasswordFresh", new() { ["password"] = "Test-onlyPassword!123", ["operation"] = "add" }); Assert.Equal(HttpStatusCode.OK, grantResponse.StatusCode);
        var grant = JsonDocument.Parse(await grantResponse.Content.ReadAsStringAsync()).RootElement.GetProperty("grant").GetString()!;
        Assert.Equal(HttpStatusCode.Redirect, (await f.Post("/Account/Logout", new())).StatusCode);
        await f.TestLogin();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Post("/Passkey/RegistrationOptions", new() { ["grant"] = grant })).StatusCode);
        var rejected = await f.Post("/Passkey/PasswordFresh", new() { ["password"] = "wrong", ["operation"] = "add" }, peer: "198.51.100.9"); Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        using var scope = f.App.Services.CreateScope(); var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); Assert.Equal(0, (await users.FindByNameAsync("admin"))!.AccessFailedCount); // outside denial precedes password validation
    }
    [Fact]
    public async Task NativeSignedControllerLoginIssuesPasskeySessionOutsideOfficeAndRevocationRejectsIt()
    {
        await using var f = await HttpFixture.Create(); using var key = new SyntheticPasskey(); string userId;
        using (var scope = f.App.Services.CreateScope())
        {
            var services = scope.ServiceProvider; var users = services.GetRequiredService<UserManager<DriveUser>>(); var user = (await users.FindByNameAsync("admin"))!; userId = user.Id;
            var native = services.GetRequiredService<IPasskeyHandler<DriveUser>>(); var context = new DefaultHttpContext { RequestServices = services }; context.Request.Scheme = "https"; context.Request.Host = new("filecenter.example.invalid"); context.Request.Method = "POST"; context.Request.Headers.Origin = "https://filecenter.example.invalid";
            var options = await native.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = user.Id, Name = user.UserName!, DisplayName = "synthetic" }, context);
            var attested = await native.PerformAttestationAsync(new() { HttpContext = context, AttestationState = options.AttestationState, CredentialJson = key.Create(options.CreationOptionsJson) }); Assert.True(attested.Succeeded, attested.Failure?.Message);
            var db = services.GetRequiredService<DriveDbContext>(); await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable); using (services.GetRequiredService<DrivePasskeyWriteScope>().Enter(DrivePasskeyWriteKind.Create)) DriveAuthentication.Ensure(await users.AddOrUpdatePasskeyAsync(user, attested.Passkey!)); await tx.CommitAsync();
        }
                await f.Token(); var beforeSession = await f.Post("/Passkey/LoginOptions", new() { ["userName"] = "admin" });
        var old = JsonDocument.Parse(await beforeSession.Content.ReadAsStringAsync()).RootElement;
        await f.TestLogin(); Assert.Equal(HttpStatusCode.Redirect, (await f.Post("/Account/Logout", new())).StatusCode); await f.Token();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Post("/Passkey/Login", new() { ["ticket"] = old.GetProperty("ticket").GetString()!, ["credentialJson"] = key.Assert(old.GetProperty("options").GetString()!, userId) })).StatusCode);
        await f.Token(); var response = await f.Post("/Passkey/LoginOptions", new() { ["userName"] = "admin" }, peer: "198.51.100.9");
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement; var ticket = body.GetProperty("ticket").GetString()!; var signed = key.Assert(body.GetProperty("options").GetString()!, userId);
        Assert.Equal(HttpStatusCode.OK, (await f.Post("/Passkey/Login", new() { ["ticket"] = ticket, ["credentialJson"] = signed }, peer: "198.51.100.9")).StatusCode);
        Assert.Equal(AuthenticationMethod.Passkey, await f.Get("/test/user", "198.51.100.9"));
        await f.Token(); Assert.Equal(HttpStatusCode.BadRequest, (await f.Post("/Passkey/Login", new() { ["ticket"] = ticket, ["credentialJson"] = signed }, peer: "198.51.100.9")).StatusCode);
        using (var scope = f.App.Services.CreateScope()) { var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>(); DriveAuthentication.Ensure(await users.UpdateSecurityStampAsync((await users.FindByNameAsync("admin"))!)); }
        Assert.Equal("anonymous", await f.Get("/test/user", "198.51.100.9"));
    }
    private sealed class HttpFixture : IAsyncDisposable
    {
        public WebApplication App { get; private set; } = null!;
        private HttpClient client = null!;
        private readonly Dictionary<string, string> cookies = new();
        private string token = "";
        private readonly string root = Path.Combine(Path.GetTempPath(), "FileCenterPasskeyHttp_" + Guid.NewGuid().ToString("N"));
        public static async Task<HttpFixture> Create()
        {
            var f = new HttpFixture(); var paths = new DrivePaths(f.root); Directory.CreateDirectory(paths.IdentityDirectory);
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "Infrastructure.json"), JsonSerializer.Serialize(new DriveInfrastructureSettings { DatabaseConnectionString = new SqliteConnectionStringBuilder { DataSource = paths.DatabaseFile, Pooling = false, ForeignKeys = true }.ToString() }));
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "Passkeys.json"), JsonSerializer.Serialize(new DrivePasskeySettings { Enabled = true, Origin = "https://filecenter.example.invalid", RpId = "filecenter.example.invalid" }));
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "LocalPasswordAccess.json"), JsonSerializer.Serialize(new DriveLocalPasswordSettings { AllowedNetworks = ["192.0.2.0/24"] }));
            File.WriteAllText(Path.Combine(paths.IdentityDirectory, "InitialAdministrator.json"), JsonSerializer.Serialize(new DriveAuthentication.InitialAdministrator("admin", "Test-onlyPassword!123", "admin@example.invalid")));
            var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer(); builder.Services.AddDriveServices(paths); builder.Services.AddControllersWithViews().AddApplicationPart(typeof(PasskeyController).Assembly);
            f.App = builder.Build(); await f.App.Services.InitializeDriveAsync();
            f.App.Use((context, next) => { context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers["Test-Peer"].FirstOrDefault() ?? "192.0.2.25"); return next(); });
            f.App.UseRouting(); f.App.UseSession(); f.App.UseAuthentication(); f.App.UseDriveAccountPolicy(); f.App.UseAuthorization();
            f.App.MapGet("/test/token", (HttpContext context, IAntiforgery anti) => Results.Text(anti.GetAndStoreTokens(context).RequestToken!));
            // Deliberately test-only authenticated fixture; never compiled into application source.
            f.App.MapGet("/test/login", async (SignInManager<DriveUser> signIn, UserManager<DriveUser> users) => { await signIn.SignInWithClaimsAsync((await users.FindByNameAsync("admin"))!, false, [AuthenticationMethod.Claim(AuthenticationMethod.Saml)]); return Results.Ok(); });
            f.App.MapGet("/test/user", (HttpContext context) => Results.Text(context.User.Identity?.IsAuthenticated == true ? AuthenticationMethod.Get(context.User) : "anonymous"));
            f.App.MapControllerRoute("default", "{controller=Account}/{action=Login}/{id?}");
            await f.App.StartAsync(); f.client = f.App.GetTestClient(); f.client.BaseAddress = new Uri("https://filecenter.example.invalid"); return f;
        }
        private async Task<HttpResponseMessage> Send(HttpRequestMessage request, string peer)
        {
            request.Headers.Add("Test-Peer", peer); if(cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", cookies.Select(x => x.Key + "=" + x.Value)));
            var response = await client.SendAsync(request);
            if (response.Headers.TryGetValues("Set-Cookie", out var values)) foreach(var value in values) { var pair = value.Split(';')[0].Split('=', 2); if (pair[1].Length == 0) cookies.Remove(pair[0]); else cookies[pair[0]] = pair[1]; }
            return response;
        }
        public async Task<string> Get(string path, string peer = "192.0.2.25") { using var response = await Send(new(HttpMethod.Get, path), peer); Assert.True(response.IsSuccessStatusCode); return await response.Content.ReadAsStringAsync(); }
        public async Task Token() { token = await Get("/test/token"); }
        public async Task TestLogin() { await Get("/test/login"); await Token(); }
        public async Task<HttpResponseMessage> Post(string path, Dictionary<string, string> fields, bool csrf = true, string origin = "https://filecenter.example.invalid", string peer = "192.0.2.25")
        { if(csrf) fields["__RequestVerificationToken"] = token; var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) }; request.Headers.Add("Origin", origin); request.Headers.Accept.ParseAdd("application/json"); return await Send(request, peer); }
        public async ValueTask DisposeAsync() { client.Dispose(); await App.DisposeAsync(); if(!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "FileCenterPasskeyHttp_"), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(); Directory.Delete(root, true); }
    }
}
