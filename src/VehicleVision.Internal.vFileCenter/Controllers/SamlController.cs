// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Net.Mail;
using System.Security.Authentication;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.MvcCore;
using ITfoxtec.Identity.Saml2.Schemas;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using VehicleVision.Internal.Authentication;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[AllowAnonymous, Route("Saml")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SamlController(DriveSaml saml, DriveSamlLauncher launcher, DriveAuthSettingsStore settings, DriveSamlProvisioning provisioning, SignInManager<DriveUser> signIn, UserManager<DriveUser> users, ILogger<SamlController> logger) : Controller
{
    private const string LauncherDestination = "/Explorer";

    [HttpGet("Login")]
    public IActionResult Login(string? returnUrl = null)
    {
        if (!settings.Current.SamlEnabled) return NotFound();
        if (!Request.IsHttps) return BadRequest("SAMLログインにはHTTPSの公開URLを使用してください。");
        return BeginLogin(DriveNavigation.ReturnUrl(returnUrl));
    }

    private IActionResult BeginLogin(string returnUrl, string? expectedSubject = null)
    {
        var config = saml.Configuration();
        var request = new Saml2AuthnRequest(config) { AssertionConsumerServiceUrl = new Uri(saml.Acs) };
        var state = saml.Begin(Response, request.IdAsString, returnUrl, expectedSubject);
        var binding = new Saml2RedirectBinding { RelayState = state };
        var start = binding.Bind(request).ToActionResult();
        // Google reuses the selected account's session when given its verified NameID.
        // Append this hint after binding so the signed SAML parameters stay intact.
        if (expectedSubject is not null && MailAddress.TryCreate(expectedSubject, out var account) && account.Address == expectedSubject &&
            start is RedirectResult redirect && Uri.TryCreate(redirect.Url, UriKind.Absolute, out var destination) &&
            destination.Scheme == Uri.UriSchemeHttps && destination.IsDefaultPort && destination.UserInfo.Length == 0 &&
            destination.Host is "accounts.google.com" or "www.accounts.google.com" &&
            destination.AbsolutePath == "/o/saml2/idp" && !QueryHelpers.ParseQuery(destination.Query).ContainsKey("login_hint"))
            return Redirect(QueryHelpers.AddQueryString(redirect.Url, "login_hint", expectedSubject));
        return start;
    }

    [HttpPost("Acs"), IgnoreAntiforgeryToken, RequestSizeLimit(1048576)]
    public async Task<IActionResult> Acs()
    {
        try
        {
            if (!settings.Current.SamlEnabled || !Request.IsHttps) return BadRequest();
            var form = await Request.ReadFormAsync(HttpContext.RequestAborted);
            var responses = form["SAMLResponse"];
            if (responses.Count == 1 && launcher.IsLauncherResponse(responses[0]))
            {
                Response.Headers["Referrer-Policy"] = "no-referrer";
                launcher.Begin(HttpContext);
                Response.Headers.Location = Url.Action(nameof(Confirm));
                return StatusCode(StatusCodes.Status303SeeOther);
            }

            var http = Request.ToGenericHttpRequest(validate: true);
            var binding = new Saml2PostBinding();
            var pending = saml.ValidateCorrelation(Request, form["RelayState"]);
            var response = new Saml2AuthnResponse(saml.Configuration());
            binding.ReadSamlResponse(http, response);
            if (response.Status != Saml2StatusCodes.Success) throw new AuthenticationException("SAML認証が拒否されました。");
            binding.Unbind(http, response);
            saml.ValidateResponse(response, pending);
            saml.Consume(form["RelayState"].ToString(), pending);
            var subject = response.Saml2SecurityToken.Assertion.Subject.NameId.Value;
            if (pending.ExpectedSubject is { } expected && !string.Equals(subject, expected, StringComparison.Ordinal))
                return BadRequest("アプリランチャーで選んだGoogleアカウントでログインしてください。");
            return await SignInWithSaml(subject, pending.Issuer, pending.ReturnUrl,
                DriveSaml.DisplayName(response.Saml2SecurityToken.Assertion));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("SAML response rejected ({ErrorType}).", ex.GetType().Name);
            return BadRequest("SAMLログインに失敗しました。ログイン画面からやり直してください。");
        }
    }

    [HttpGet("Confirm")]
    public async Task<IActionResult> Confirm()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        var auth = settings.Current;
        if (!Request.IsHttps || !auth.SamlEnabled) return BadRequest();
        var pending = launcher.Find(HttpContext);
        if (pending is null || auth.SamlIdpIssuer != pending.Issuer) return ConfirmationExpired();
        if (!launcher.Consume(HttpContext)) return ConfirmationExpired();

        if (User.Identity?.IsAuthenticated == true)
        {
            var linked = await users.FindByLoginAsync(DriveSaml.Provider, DriveSaml.ProviderKey(pending.Issuer, pending.NameId));
            if (linked is { IsDisabled: false } && linked.Id == users.GetUserId(User))
            {
                // A launcher response can reuse this session without signing in again.
                return LocalRedirect(LauncherDestination);
            }
        }

        return BeginLogin(LauncherDestination, pending.NameId);
    }

    private BadRequestObjectResult ConfirmationExpired() =>
        BadRequest("ログインの確認が期限切れか無効です。Google Workspaceのアプリランチャーから開き直してください。");

    private async Task<IActionResult> SignInWithSaml(string subject, string issuer, string returnUrl, string? displayName)
    {
        var auth = settings.Current;
        if (!auth.SamlEnabled || auth.SamlIdpIssuer != issuer) return Forbid();
        var key = DriveSaml.ProviderKey(issuer, subject);
        var user = await users.FindByLoginAsync(DriveSaml.Provider, key)
            ?? await provisioning.TryCreateAsync(auth, subject, HttpContext.RequestAborted);
        if (user == null || user.IsDisabled) return Forbid();
        var result = await signIn.ExternalLoginSignInAsync(DriveSaml.Provider, key, false, bypassTwoFactor: false);
        if (result.RequiresTwoFactor)
        {
            await DriveSignInMethods.StampPendingAsync(HttpContext, user.Id, AuthenticationMethod.Saml, DriveSaml.Provider, returnUrl, displayName);
            return RedirectToAction("Verify", "Account");
        }
        if (!result.Succeeded) return Forbid();
        await signIn.SignInWithClaimsAsync(user, false, DriveSignInMethods.Claims(AuthenticationMethod.Saml, displayName));
        return LocalRedirect(returnUrl);
    }

    [HttpGet("Metadata")]
    public IActionResult Metadata()
    {
        var value = settings.Current;
        if (!value.SamlEnabled) return NotFound();
        XNamespace md = "urn:oasis:names:tc:SAML:2.0:metadata";
        var descriptor = new XElement(md + "SPSSODescriptor",
            new XAttribute("protocolSupportEnumeration", "urn:oasis:names:tc:SAML:2.0:protocol"),
            new XAttribute("WantAssertionsSigned", "true"),
            new XAttribute("AuthnRequestsSigned", !string.IsNullOrEmpty(value.SamlSigningPfxPath)));
        descriptor.Add(new XElement(md + "AssertionConsumerService", new XAttribute("Binding", "urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST"), new XAttribute("Location", saml.Acs), new XAttribute("index", "0"), new XAttribute("isDefault", "true")));
        return Content(new XElement(md + "EntityDescriptor", new XAttribute("entityID", value.SamlEntityId), descriptor).ToString(), "application/samlmetadata+xml", Encoding.UTF8);
    }
}
