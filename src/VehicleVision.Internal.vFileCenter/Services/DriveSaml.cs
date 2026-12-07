// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.ServiceModel.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ITfoxtec.Identity.Saml2;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.Tokens.Saml2;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveSamlReplayCache(IDbContextFactory<DriveDbContext> factory) : ITokenReplayCache
{
    private static string Key(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public bool TryAdd(string securityToken, DateTime expiresOn)
    {
        if (expiresOn <= DateTime.UtcNow) return false;
        using var db = factory.CreateDbContext();
        var id = Key(securityToken);
        db.SamlReplays.Where(x => x.ExpiresUtc <= DateTime.UtcNow).ExecuteDelete();
        db.SamlReplays.Add(new DriveSamlReplay { Id = id, ExpiresUtc = expiresOn });
        try { db.SaveChanges(); return true; }
        catch (DbUpdateException) when (db.SamlReplays.AsNoTracking().Any(x => x.Id == id)) { return false; }
    }
    public bool TryFind(string securityToken)
    {
        using var db = factory.CreateDbContext();
        var id = Key(securityToken);
        return db.SamlReplays.AsNoTracking().Any(x => x.Id == id && x.ExpiresUtc > DateTime.UtcNow);
    }
}

public sealed class DriveSaml(DriveAuthSettingsStore store, DriveSamlReplayCache replay, IDbContextFactory<DriveDbContext> factory)
{
    public const string Provider = "Saml2";
    public sealed record PendingRequest(string RequestId, string CookieHash, string ReturnUrl, string Acs, string Issuer,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpectedSubject = null);

    public Saml2Configuration Configuration()
    {
        var settings = store.Current;
        if (!settings.SamlEnabled) throw new AuthenticationException("SAMLは有効になっていません。");
        var certificate = X509Certificate2.CreateFromPem(settings.SamlCertificatePem);
        if (certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow || certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
            throw new AuthenticationException("IdP署名証明書の有効期間を確認してください。");
        var config = new Saml2Configuration
        {
            Issuer = settings.SamlEntityId,
            AllowedIssuer = settings.SamlIdpIssuer,
            SingleSignOnDestination = new Uri(settings.SamlSsoUrl),
            AudienceRestricted = true,
            CertificateValidationMode = X509CertificateValidationMode.None,
            RevocationMode = X509RevocationMode.NoCheck,
            DetectReplayedTokens = true,
            TokenReplayCache = replay,
            SignAuthnRequest = false
        };
        // Trust the administrator's pinned IdP key, never a certificate supplied by a response.
        config.SignatureValidationCertificates.Add(certificate);
        config.AllowedAudienceUris.Add(settings.SamlEntityId);
        if (!string.IsNullOrWhiteSpace(settings.SamlSigningPfxPath))
        {
            config.SigningCertificate = X509CertificateLoader.LoadPkcs12FromFile(settings.SamlSigningPfxPath, settings.SamlSigningPfxPassword);
            config.DecryptionCertificates.Add(config.SigningCertificate);
            config.SignAuthnRequest = true;
        }
        return config;
    }

    public string Acs => new Uri(store.Current.SamlPublicBaseUrl.TrimEnd('/') + "/Saml/Acs").AbsoluteUri;
    public string ProviderKey(string subject) => ProviderKey(store.Current.SamlIdpIssuer, subject);

    public static string? DisplayName(Saml2Assertion assertion)
    {
        var attributes = assertion.Statements.OfType<Saml2AttributeStatement>()
            .SelectMany(statement => statement.Attributes).ToLookup(attribute => attribute.Name, StringComparer.Ordinal);
        var first = Value("FirstName");
        var last = Value("LastName");
        return first is not null && last is not null ? $"{last} {first}" : null;

        string? Value(string key)
        {
            var values = attributes[key].SelectMany(attribute => attribute.Values).Take(2).ToArray();
            var value = values.Length == 1 ? values[0]?.Trim() : null;
            return value is { Length: > 0 and <= 128 } && !value.Any(char.IsControl) ? value : null;
        }
    }

    public static string ProviderKey(string issuer, string subject) => Hash(issuer + "|" + subject);

    public string Begin(HttpResponse response, string requestId, string returnUrl, string? expectedSubject = null)
    {
        string key = Guid.NewGuid().ToString("N");
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var db = factory.CreateDbContext();
        db.SamlRequests.Where(x => x.ExpiresUtc <= DateTime.UtcNow).ExecuteDelete();
        db.SamlRequests.Add(new DriveSamlRequestState { Id = key, StateJson = JsonSerializer.Serialize(new PendingRequest(requestId, Hash(secret), returnUrl, Acs, store.Current.SamlIdpIssuer, expectedSubject)), ExpiresUtc = DateTime.UtcNow.AddMinutes(5) });
        db.SaveChanges();
        response.Cookies.Append("VV.Saml." + key, secret, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.None, MaxAge = TimeSpan.FromMinutes(5), IsEssential = true, Path = "/Saml" });
        return key;
    }

    public PendingRequest ValidateCorrelation(HttpRequest request, string? state)
    {
        if (state?.Length != 32 || !Guid.TryParseExact(state, "N", out _))
            throw new AuthenticationException("SAMLログインを開始し直してください。");
        using var db = factory.CreateDbContext();
        var stored = db.SamlRequests.AsNoTracking().SingleOrDefault(x => x.Id == state && x.ExpiresUtc > DateTime.UtcNow);
        var pending = stored == null ? null : JsonSerializer.Deserialize<PendingRequest>(stored.StateJson);
        if (pending == null) throw new AuthenticationException("SAMLログインを開始し直してください。");
        var secret = request.Cookies["VV.Saml." + state];
        if (string.IsNullOrEmpty(secret) || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(pending.CookieHash), Convert.FromHexString(Hash(secret))))
            throw new AuthenticationException("SAMLログインのブラウザ確認に失敗しました。");
        return pending;
    }

    public void Consume(string state, PendingRequest pending)
    {
        using var db = factory.CreateDbContext();
        string expected = JsonSerializer.Serialize(pending);
        if (db.SamlRequests.Where(x => x.Id == state && x.StateJson == expected && x.ExpiresUtc > DateTime.UtcNow).ExecuteDelete() != 1)
            throw new AuthenticationException("SAML応答は処理済みです。");
    }

    public void ValidateResponse(Saml2AuthnResponse response, PendingRequest pending)
    {
        if (response.Issuer != pending.Issuer || response.Destination?.AbsoluteUri != pending.Acs || response.XmlDocument.DocumentElement?.GetAttribute("InResponseTo") != pending.RequestId)
            throw new AuthenticationException("SAML応答の宛先または要求IDが一致しません。");
        var subject = response.Saml2SecurityToken?.Assertion?.Subject;
        if (subject == null || !subject.SubjectConfirmations.Any(c => c.SubjectConfirmationData?.Recipient?.AbsoluteUri == pending.Acs && c.SubjectConfirmationData.InResponseTo?.Value == pending.RequestId && c.SubjectConfirmationData.NotOnOrAfter > DateTime.UtcNow))
            throw new AuthenticationException("SAMLアサーションの受信者または有効期間が一致しません。");
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
