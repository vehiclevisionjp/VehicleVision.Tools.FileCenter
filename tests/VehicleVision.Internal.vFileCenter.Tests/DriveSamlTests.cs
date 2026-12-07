// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Security.Authentication;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.MvcCore;
using ITfoxtec.Identity.Saml2.Schemas;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens.Saml2;
using VehicleVision.Internal.vFileCenter.Controllers;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveSamlTests
{
    [Fact]
    public void JitDefaultsToTheOrganizationDomainAndRespectsExplicitDisable()
    {
        var defaults = JsonSerializer.Deserialize<DriveAuthSettings>("{}")!;
        Assert.True(defaults.SamlJitEnabled);
        Assert.Equal("vehiclevision.jp, develop.vehiclevision.jp", defaults.SamlJitDomain);
        Assert.False(JsonSerializer.Deserialize<DriveAuthSettings>("""{"SamlJitEnabled":false}""")!.SamlJitEnabled);
    }

    [Fact]
    public async Task CorrelationIsBrowserBoundAndConsumedAcrossInstances()
    {
        await using var f = new DriveTestFixture();
        var settings = new DriveAuthSettingsStore(f.Paths, new TestDbFactory(f.Options));
        settings.Save(new() { SamlPublicBaseUrl = "https://files.example.test", SamlIdpIssuer = "https://idp.example.test" });
        var factory = new TestDbFactory(f.Options);
        var service = new DriveSaml(settings, new(factory), factory);
        var context = new DefaultHttpContext();
        const string destination = "/Explorer?folderId=42&q=some%20files";
        var state = service.Begin(context.Response, "_request", destination);
        Assert.Throws<AuthenticationException>(() => service.ValidateCorrelation(context.Request, state));
        context.Request.Headers.Cookie = context.Response.Headers.SetCookie.ToString().Split(';')[0];
        var pending = service.ValidateCorrelation(context.Request, state);
        Assert.Equal(destination, pending.ReturnUrl);
        var otherInstance = new DriveSaml(settings, new(factory), factory);
        otherInstance.Consume(state, pending);
        Assert.Throws<AuthenticationException>(() => service.ValidateCorrelation(context.Request, state));
    }

    [Fact]
    public async Task ReplayCacheRejectsTheSameTokenAcrossInstances()
    {
        await using var f = new DriveTestFixture(); var factory = new TestDbFactory(f.Options);
        var first = new DriveSamlReplayCache(factory); var second = new DriveSamlReplayCache(factory);
        Assert.True(first.TryAdd("signed-token", DateTime.UtcNow.AddMinutes(5)));
        Assert.True(second.TryFind("signed-token"));
        Assert.False(second.TryAdd("signed-token", DateTime.UtcNow.AddMinutes(5)));
    }

    [Fact]
    public async Task ValidSignedAssertionIsAccepted()
    {
        await using var f = new DriveTestFixture(); using var certificate = Certificate();
        var service = Service(f, certificate);
        var response = Read(service, certificate);
        service.ValidateResponse(response, Pending());
        Assert.Equal("subject-123", response.Saml2SecurityToken.Assertion.Subject.NameId.Value);
    }

    [Theory]
    [InlineData("employee@example.test", "花子", "山田", "山田 花子")]
    [InlineData("employee@develop.example.test", null, null, "employee@develop.example.test")]
    [InlineData("employee@example.test", "花子", null, "employee@example.test")]
    public async Task SignedSamlLoginCreatesAStandardAccountOnceAndPreservesReturnUrl(
        string subject, string? firstName, string? lastName, string expectedName)
    {
        await using var f = new DriveTestFixture();
        using var certificate = Certificate();
        await using var app = await StartJitApp(f, certificate, enabled: true);
        const string destination = "/Explorer?q=some%20files";
        using var first = await SignIn(app, certificate, subject, destination, firstName, lastName);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(destination, first.Headers.Location?.OriginalString);
        var cookie = first.Headers.GetValues("Set-Cookie").Last(value => value.StartsWith("VehicleVision.FileCenter=")).Split(';')[0];
        using var client = app.GetTestClient();
        using var profile = new HttpRequestMessage(HttpMethod.Get, "https://files.example.test/test-header-name");
        profile.Headers.Add("Cookie", cookie);
        using var header = await client.SendAsync(profile);
        Assert.Equal(expectedName, await header.Content.ReadAsStringAsync());

        using var second = await SignIn(app, certificate, subject, destination);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var user = Assert.Single(await users.Users.ToListAsync());
        Assert.Equal(subject, user.Email);
        Assert.Equal(subject, user.SamlSubject);
        Assert.Null(user.PasswordHash);
        Assert.Empty(await users.GetRolesAsync(user));
        Assert.Single(await users.GetLoginsAsync(user));
    }

    [Theory]
    [InlineData("launcher@example.test", HttpStatusCode.Redirect)]
    [InlineData("other@example.test", HttpStatusCode.BadRequest)]
    public async Task LauncherStartsBrowserBoundSamlAndRequiresTheSameAccount(string callbackSubject, HttpStatusCode expected)
    {
        await using var f = new DriveTestFixture();
        using var certificate = Certificate();
        await using var app = await StartJitApp(f, certificate, enabled: true);
        using var client = app.GetTestClient();
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var signed = EncodeResponse(certificate, subject: "launcher@example.test", requestId: null);
        using var landing = await PostLauncher(client, signed);
        Assert.Equal(HttpStatusCode.SeeOther, landing.StatusCode);
        Assert.Equal("/Saml/Confirm", landing.Headers.Location?.OriginalString);
        Assert.Empty(await landing.Content.ReadAsStringAsync());
        var cookies = landing.Headers.GetValues("Set-Cookie");
        var launcher = Assert.Single(cookies, cookie => cookie.StartsWith("__Host-vfilecenter-saml-launch="));
        Assert.Contains("samesite=lax", launcher, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(cookies, cookie => cookie.StartsWith("VehicleVision.FileCenter="));
        Assert.Empty(await users.Users.ToListAsync());

        using var otherBrowser = await client.GetAsync("https://files.example.test/Saml/Confirm");
        Assert.Equal(HttpStatusCode.BadRequest, otherBrowser.StatusCode);
        var browserCookie = launcher.Split(';')[0];
        using var start = await ContinueLauncher(client, landing, browserCookie);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.Equal("idp.example.test", start.Headers.Location?.Host);
        var correlation = Assert.Single(start.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("VV.Saml."));
        Assert.DoesNotContain(start.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("VehicleVision.FileCenter="));
        using var repeated = await ContinueLauncher(client, landing, browserCookie);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Empty(await users.Users.ToListAsync());

        var correlationCookie = correlation.Split(';')[0];
        var state = correlationCookie.Split('=')[0]["VV.Saml.".Length..];
        var stored = await scope.ServiceProvider.GetRequiredService<DriveDbContext>().SamlRequests.FindAsync(state);
        var pending = JsonSerializer.Deserialize<DriveSaml.PendingRequest>(Assert.IsType<DriveSamlRequestState>(stored).StateJson)!;
        using var callback = new HttpRequestMessage(HttpMethod.Post, "https://files.example.test/Saml/Acs");
        callback.Headers.Add("Cookie", correlationCookie);
        callback.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["RelayState"] = state,
            ["SAMLResponse"] = EncodeResponse(certificate, subject: callbackSubject, requestId: pending.RequestId)
        });
        using var completed = await client.SendAsync(callback);
        Assert.Equal(expected, completed.StatusCode);
        if (expected == HttpStatusCode.Redirect)
        {
            Assert.Equal("/Explorer", completed.Headers.Location?.OriginalString);
            Assert.Contains(completed.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("VehicleVision.FileCenter="));
            Assert.Empty(await users.GetRolesAsync(Assert.Single(await users.Users.ToListAsync())));
        }
        else
        {
            Assert.False(completed.Headers.Contains("Set-Cookie"));
            Assert.Empty(await users.Users.ToListAsync());
        }

        using var repeatedResponse = await PostLauncher(client, signed);
        Assert.Equal(HttpStatusCode.BadRequest, repeatedResponse.StatusCode);
    }

    [Fact]
    public async Task LauncherRequiresThePinnedSigningCertificate()
    {
        await using var f = new DriveTestFixture();
        using var certificate = Certificate();
        using var otherCertificate = Certificate();
        await using var app = await StartJitApp(f, certificate, enabled: true);
        using var client = app.GetTestClient();
        using var response = await PostLauncher(client, EncodeResponse(otherCertificate, requestId: null));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("signed-in@example.test", true)]
    [InlineData("other@example.test", false)]
    public async Task LauncherReusesOnlyTheMatchingActiveSession(string launcherSubject, bool sameAccount)
    {
        await using var f = new DriveTestFixture();
        using var certificate = Certificate();
        await using var app = await StartJitApp(f, certificate, enabled: true);
        using var client = app.GetTestClient();
        using var established = await SignIn(app, certificate, "signed-in@example.test", "/Explorer");
        Assert.Equal(HttpStatusCode.Redirect, established.StatusCode);
        // Browsers keep the last value when the response sets the same cookie twice.
        var session = established.Headers.GetValues("Set-Cookie")
            .Last(cookie => cookie.StartsWith("VehicleVision.FileCenter=")).Split(';')[0];
        using var landing = await PostLauncher(client, EncodeResponse(certificate, subject: launcherSubject, requestId: null));
        Assert.Equal(HttpStatusCode.SeeOther, landing.StatusCode);
        var launcher = Assert.Single(landing.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("__Host-vfilecenter-saml-launch=")).Split(';')[0];
        using var response = await ContinueLauncher(client, landing, session + "; " + launcher);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.DoesNotContain(response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("VehicleVision.FileCenter="));
        if (sameAccount)
        {
            Assert.Equal("/Explorer", response.Headers.Location?.OriginalString);
            Assert.DoesNotContain(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("VV.Saml."));
        }
        else
        {
            Assert.Equal("idp.example.test", response.Headers.Location?.Host);
            Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("VV.Saml."));
        }
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        Assert.Equal("signed-in@example.test", Assert.Single(await users.Users.ToListAsync()).Email);
    }

    [Theory]
    [InlineData(false, "employee@example.test", false)]
    [InlineData(true, "employee@other.test", false)]
    [InlineData(true, "employee@sub.example.test", false)]
    [InlineData(true, "employee@example.test", true)]
    public async Task JitRejectsUnapprovedOrCollidingAccounts(bool enabled, string subject, bool existing)
    {
        await using var f = new DriveTestFixture();
        using var certificate = Certificate();
        await using var app = await StartJitApp(f, certificate, enabled);
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        if (existing)
            DriveAuthentication.Ensure(await users.CreateAsync(new DriveUser { UserName = "pre-existing", Email = subject }));

        using var response = await SignIn(app, certificate, subject, "/Explorer");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(existing ? 1 : 0, await users.Users.CountAsync());
        if (existing) Assert.Empty(await users.GetLoginsAsync((await users.FindByNameAsync("pre-existing"))!));
    }

    [Theory]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("destination")]
    [InlineData("request")]
    [InlineData("signature")]
    [InlineData("expired")]
    public async Task WrongSamlSecurityPropertiesAreRejected(string mistake)
    {
        await using var f = new DriveTestFixture(); using var certificate = Certificate(); using var forged = Certificate();
        var service = Service(f, certificate);
        Assert.ThrowsAny<Exception>(() =>
        {
            var response = Read(service, mistake == "signature" ? forged : certificate, mistake);
            service.ValidateResponse(response, Pending());
        });
    }

    private static DriveSaml.PendingRequest Pending() => new("_request", "", "/Explorer", "https://files.example.test/Saml/Acs", "https://idp.example.test");
    private static DriveSaml Service(DriveTestFixture f, X509Certificate2 certificate)
    {
        var settings = new DriveAuthSettingsStore(f.Paths, new TestDbFactory(f.Options));
        settings.Save(new DriveAuthSettings { SamlEnabled = true, SamlEntityId = "https://files.example.test/Saml/Metadata", SamlPublicBaseUrl = "https://files.example.test", SamlIdpIssuer = "https://idp.example.test", SamlSsoUrl = "https://idp.example.test/login", SamlCertificatePem = certificate.ExportCertificatePem() });
        var factory = new TestDbFactory(f.Options);
        return new(settings, new(factory), factory);
    }

    [Fact]
    public async Task GoogleLauncherCarriesTheVerifiedAccountIntoTheSecondRequest()
    {
        const string subject = "launcher+test@example.test";
        await using var f = new DriveTestFixture();
        using var certificate = Certificate();
        await using var app = await StartJitApp(f, certificate, enabled: true,
            ssoUrl: "https://accounts.google.com/o/saml2/idp?idpid=fixture");
        using var client = app.GetTestClient();
        using var landing = await PostLauncher(client, EncodeResponse(certificate, subject: subject, requestId: null));
        Assert.Equal(HttpStatusCode.SeeOther, landing.StatusCode);
        var launcher = Assert.Single(landing.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("__Host-vfilecenter-saml-launch="));

        using var start = await ContinueLauncher(client, landing, launcher.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var destination = start.Headers.Location!;
        Assert.Equal("accounts.google.com", destination.Host);
        var query = QueryHelpers.ParseQuery(destination.Query);
        Assert.Equal(subject, Assert.Single(query["login_hint"]));
        Assert.Equal("fixture", Assert.Single(query["idpid"]));
        Assert.NotEmpty(Assert.Single(query["SAMLRequest"])!);
        Assert.NotEmpty(Assert.Single(query["RelayState"])!);

        using var direct = await client.GetAsync("https://files.example.test/Saml/Login?returnUrl=%2FExplorer");
        Assert.Equal(HttpStatusCode.Redirect, direct.StatusCode);
        Assert.False(QueryHelpers.ParseQuery(direct.Headers.Location!.Query).ContainsKey("login_hint"));
    }

    private static async Task<WebApplication> StartJitApp(DriveTestFixture f, X509Certificate2 certificate, bool enabled,
        string ssoUrl = "https://idp.example.test/login")
    {
        Directory.CreateDirectory(f.Paths.IdentityDirectory);
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = f.Paths.DatabaseFile,
            Pooling = false,
            ForeignKeys = true
        };
        File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "Infrastructure.json"),
            JsonSerializer.Serialize(new DriveInfrastructureSettings { DatabaseConnectionString = connection.ToString() }));
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDriveServices(f.Paths);
        builder.Services.AddControllersWithViews().AddApplicationPart(typeof(SamlController).Assembly);
        var app = builder.Build();
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<DriveDbContext>().Database.EnsureCreatedAsync();
        app.Services.GetRequiredService<DriveAuthSettingsStore>().Save(new()
        {
            SamlEnabled = true,
            SamlJitEnabled = enabled,
            SamlJitDomain = "example.test, develop.example.test",
            SamlEntityId = "https://files.example.test/Saml/Metadata",
            SamlPublicBaseUrl = "https://files.example.test",
            SamlIdpIssuer = "https://idp.example.test",
            SamlSsoUrl = ssoUrl,
            SamlCertificatePem = certificate.ExportCertificatePem()
        });
        app.UseSession();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapGet("/test-header-name", (HttpContext context) =>
            DriveSignInMethods.SamlDisplayName(context.User) ?? context.User.Identity?.Name ?? "").RequireAuthorization();
        await app.StartAsync();
        return app;
    }

    private static async Task<HttpResponseMessage> SignIn(WebApplication app, X509Certificate2 certificate, string subject, string destination,
        string? firstName = null, string? lastName = null)
    {
        using var scope = app.Services.CreateScope();
        var correlation = new DefaultHttpContext();
        var requestId = "_" + Guid.NewGuid().ToString("N");
        var state = scope.ServiceProvider.GetRequiredService<DriveSaml>().Begin(correlation.Response, requestId, destination);
        using var post = new HttpRequestMessage(HttpMethod.Post, "https://files.example.test/Saml/Acs");
        post.Headers.Add("Cookie", correlation.Response.Headers.SetCookie.ToString().Split(';')[0]);
        post.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["RelayState"] = state,
            ["SAMLResponse"] = EncodeResponse(certificate, subject: subject, requestId: requestId, firstName: firstName, lastName: lastName)
        });
        using var client = app.GetTestClient();
        return await client.SendAsync(post);
    }
    private static X509Certificate2 Certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=FileCenter SAML test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
    private static Saml2AuthnResponse Read(DriveSaml service, X509Certificate2 certificate, string mistake = "")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("files.example.test");
        context.Request.Path = "/Saml/Acs";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Form = new FormCollection(new Dictionary<string, StringValues> { ["SAMLResponse"] = EncodeResponse(certificate, mistake) });
        var generic = context.Request.ToGenericHttpRequest(validate: true);
        var parsed = new Saml2AuthnResponse(service.Configuration());
        new Saml2PostBinding().ReadSamlResponse(generic, parsed);
        new Saml2PostBinding().Unbind(generic, parsed);
        return parsed;
    }

    private static Task<HttpResponseMessage> PostLauncher(HttpClient client, string response) =>
        client.PostAsync("https://files.example.test/Saml/Acs", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["RelayState"] = "https://idp.example.test/ignored",
            ["SAMLResponse"] = response
        }));

    private static async Task<HttpResponseMessage> ContinueLauncher(HttpClient client, HttpResponseMessage landing, string cookies)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri("https://files.example.test"), landing.Headers.Location!));
        request.Headers.Add("Cookie", cookies);
        return await client.SendAsync(request);
    }

    private static string EncodeResponse(X509Certificate2 certificate, string mistake = "", string subject = "subject-123", string? requestId = "_request",
        string? firstName = null, string? lastName = null)
    {
        var response = new Saml2AuthnResponse(new Saml2Configuration { Issuer = mistake == "issuer" ? "https://untrusted.example.test" : "https://idp.example.test", SigningCertificate = certificate })
        {
            Destination = new Uri(mistake == "destination" ? "https://elsewhere.example.test/Saml/Acs" : "https://files.example.test/Saml/Acs"),
            InResponseTo = requestId is null ? null : new Saml2Id(mistake == "request" ? "_different-request" : requestId),
            Status = Saml2StatusCodes.Success,
            ClaimsIdentity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, subject), new Claim(ClaimTypes.Name, "Sample") }, "test")
        };
        if (firstName is not null) response.ClaimsIdentity.AddClaim(new Claim("FirstName", firstName));
        if (lastName is not null) response.ClaimsIdentity.AddClaim(new Claim("LastName", lastName));
        response.CreateSecurityToken(mistake == "audience" ? "https://wrong-audience.example.test" : "https://files.example.test/Saml/Metadata", AuthnContextClassTypes.PasswordProtectedTransport, subjectConfirmationLifetime: mistake == "expired" ? -10 : 5, issuedTokenLifetime: 5);
        var binding = new Saml2PostBinding();
        binding.Bind(response);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(response.XmlDocument.OuterXml));
    }
}
