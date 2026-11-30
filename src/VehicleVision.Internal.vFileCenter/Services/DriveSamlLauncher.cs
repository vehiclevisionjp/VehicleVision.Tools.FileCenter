// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.MvcCore;
using ITfoxtec.Identity.Saml2.Schemas;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.WebUtilities;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveSamlLauncher(DriveSaml saml, DriveAuthSettingsStore settings, DriveSamlReplayCache replay, IDbContextFactory<DriveDbContext> factory)
{
    private const int MaxResponseLength = 256 * 1024;
    private const string CookieName = "__Host-vfilecenter-saml-launch";
    private const string StatePrefix = "launcher:";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    public sealed record Confirmation(string Issuer, string NameId, string Token);

    public bool IsLauncherResponse(string? encoded)
    {
        if (encoded is not { Length: > 0 and <= MaxResponseLength }) return false;
        try
        {
            using var payload = new MemoryStream(Convert.FromBase64String(encoded), writable: false);
            using var reader = XmlReader.Create(payload, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxResponseLength
            });
            return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "Response" &&
                reader.NamespaceURI == "urn:oasis:names:tc:SAML:2.0:protocol" &&
                reader.GetAttribute("Destination") == saml.Acs && reader.GetAttribute("InResponseTo") is null;
        }
        catch (Exception ex) when (ex is FormatException or XmlException)
        {
            return false;
        }
    }

    public void Begin(HttpContext context)
    {
        var current = settings.Current;
        var config = saml.Configuration();
        config.SignatureValidationAlgorithms = [Saml2SecurityAlgorithms.RsaSha256Signature];
        var response = new Saml2AuthnResponse(config);
        var validation = response.Saml2SecurityTokenHandler.TokenValidationParameters;
        validation.ValidateLifetime = true;
        validation.RequireExpirationTime = true;
        validation.ClockSkew = TimeSpan.FromMinutes(1);
        new Saml2PostBinding().Unbind(context.Request.ToGenericHttpRequest(validate: true), response);

        // As in the vCommon launcher flow, require a response signature covering
        // Destination and the absence of InResponseTo, using the pinned IdP key.
        var root = response.XmlDocument.DocumentElement;
        var signatures = root?.SelectNodes("*[local-name()='Signature' and namespace-uri()='http://www.w3.org/2000/09/xmldsig#']");
        if (signatures?.Count != 1 || response.Status != Saml2StatusCodes.Success ||
            response.Issuer != current.SamlIdpIssuer || response.Destination?.AbsoluteUri != saml.Acs ||
            root!.HasAttribute("InResponseTo"))
            throw new AuthenticationException("Invalid launcher response.");

        var assertion = response.Saml2SecurityToken.Assertion;
        var now = DateTime.UtcNow;
        if (assertion.Conditions?.NotBefore is not DateTime notBefore || assertion.Conditions.NotOnOrAfter is not DateTime expires ||
            notBefore > now.AddMinutes(1) || expires <= now || assertion.Issuer.Value != current.SamlIdpIssuer ||
            assertion.Subject?.SubjectConfirmations.Any(confirmation =>
                confirmation.Method.OriginalString == "urn:oasis:names:tc:SAML:2.0:cm:bearer" &&
                confirmation.SubjectConfirmationData is { } data &&
                data.Recipient?.AbsoluteUri == saml.Acs && data.InResponseTo is null &&
                data.NotOnOrAfter > now && (data.NotBefore is null || data.NotBefore <= now.AddMinutes(1))) != true)
            throw new AuthenticationException("Invalid launcher assertion.");

        var subject = assertion.Subject.NameId?.Value;
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 256 || string.IsNullOrEmpty(assertion.Id.Value) ||
            !replay.TryAdd(StatePrefix + assertion.Id.Value, expires))
            throw new AuthenticationException("Invalid or already used launcher subject.");

        var nonce = NewToken();
        var pending = new Confirmation(current.SamlIdpIssuer, subject, NewToken());
        using var db = factory.CreateDbContext();
        db.SamlRequests.Where(x => x.ExpiresUtc <= now).ExecuteDelete();
        db.SamlRequests.Add(new DriveSamlRequestState
        {
            Id = StatePrefix + nonce,
            StateJson = JsonSerializer.Serialize(pending),
            ExpiresUtc = now.Add(Lifetime)
        });
        db.SaveChanges();
        context.Response.Cookies.Append(CookieName, nonce, Cookie());
    }

    public Confirmation? Find(HttpContext context)
    {
        if (context.Request.Cookies[CookieName] is not { Length: 43 } nonce) return null;
        using var db = factory.CreateDbContext();
        var now = DateTime.UtcNow;
        var state = db.SamlRequests.AsNoTracking().SingleOrDefault(x => x.Id == StatePrefix + nonce && x.ExpiresUtc > now);
        return state is null ? null : JsonSerializer.Deserialize<Confirmation>(state.StateJson);
    }

    public bool Consume(HttpContext context, Confirmation pending, string? token)
    {
        return token is { Length: 43 } &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(pending.Token)) &&
            Consume(context, pending);
    }

    public bool Consume(HttpContext context, Confirmation pending)
    {
        if (context.Request.Cookies[CookieName] is not { Length: 43 } nonce) return false;
        using var db = factory.CreateDbContext();
        var now = DateTime.UtcNow;
        var json = JsonSerializer.Serialize(pending);
        if (db.SamlRequests.Where(x => x.Id == StatePrefix + nonce && x.StateJson == json && x.ExpiresUtc > now).ExecuteDelete() != 1)
            return false;
        context.Response.Cookies.Delete(CookieName, Cookie());
        return true;
    }

    private static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    private static CookieOptions Cookie() => new()
    {
        Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax, MaxAge = Lifetime, IsEssential = true
    };
}
