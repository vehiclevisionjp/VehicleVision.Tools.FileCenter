// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Security.Authentication;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.MvcCore;
using ITfoxtec.Identity.Saml2.Schemas;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens.Saml2;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveSamlTests
{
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
    private static X509Certificate2 Certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=FileCenter SAML test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
    private static Saml2AuthnResponse Read(DriveSaml service, X509Certificate2 certificate, string mistake = "")
    {
        var response = new Saml2AuthnResponse(new Saml2Configuration { Issuer = mistake == "issuer" ? "https://untrusted.example.test" : "https://idp.example.test", SigningCertificate = certificate })
        {
            Destination = new Uri(mistake == "destination" ? "https://elsewhere.example.test/Saml/Acs" : "https://files.example.test/Saml/Acs"),
            InResponseTo = new Saml2Id(mistake == "request" ? "_different-request" : "_request"),
            Status = Saml2StatusCodes.Success,
            ClaimsIdentity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "subject-123"), new Claim(ClaimTypes.Name, "Sample") }, "test")
        };
        response.CreateSecurityToken(mistake == "audience" ? "https://wrong-audience.example.test" : "https://files.example.test/Saml/Metadata", AuthnContextClassTypes.PasswordProtectedTransport, subjectConfirmationLifetime: mistake == "expired" ? -10 : 5, issuedTokenLifetime: 5);
        var binding = new Saml2PostBinding();
        binding.Bind(response);
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("files.example.test");
        context.Request.Path = "/Saml/Acs";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Form = new FormCollection(new Dictionary<string, StringValues> { ["SAMLResponse"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(response.XmlDocument.OuterXml)) });
        var generic = context.Request.ToGenericHttpRequest(validate: true);
        var parsed = new Saml2AuthnResponse(service.Configuration());
        new Saml2PostBinding().ReadSamlResponse(generic, parsed);
        new Saml2PostBinding().Unbind(generic, parsed);
        return parsed;
    }
}
