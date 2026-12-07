// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.Authentication;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DriveLocalPasswordSettings
{
    public string[] AllowedNetworks { get; init; } = [];
    public string[] TrustedProxies { get; init; } = [];
    public int ForwardLimit { get; init; } = 1;

    public static DriveLocalPasswordSettings Load(DrivePaths paths)
    {
        var path = Path.Combine(paths.IdentityDirectory, "LocalPasswordAccess.json");
        var configured = File.Exists(path) ? JsonSerializer.Deserialize<DriveLocalPasswordSettings>(File.ReadAllText(path)) ?? new() : new();
        static string[]? EnvironmentList(string name) => Environment.GetEnvironmentVariable(name) is { } value
            ? value.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : null;
        return configured with
        {
            AllowedNetworks = EnvironmentList("FILECENTER_LOCAL_PASSWORD_ALLOWED_CIDRS") ?? configured.AllowedNetworks,
            TrustedProxies = EnvironmentList("FILECENTER_TRUSTED_PROXY_IPS") ?? configured.TrustedProxies
        };
    }
}

public sealed class DriveLocalPasswordAccess
{
    private readonly IPAddress[] proxies;
    private readonly int forwardLimit;
    private readonly LocalPasswordSignInGuard guard;

    public DriveLocalPasswordAccess(DriveLocalPasswordSettings settings)
    {
        if (settings.AllowedNetworks is null || settings.TrustedProxies is null || settings.ForwardLimit is < 1 or > 8)
            throw new InvalidOperationException("Local-password networks/proxies and a forward limit of 1-8 must be explicit.");
        guard = new LocalPasswordSignInGuard(new LocalPasswordAccessPolicy(new LocalPasswordAccessOptions
        {
            Enabled = settings.AllowedNetworks.Length > 0,
            AllowedNetworks = settings.AllowedNetworks
        }));
        proxies = settings.TrustedProxies.Select(value =>
            IPAddress.TryParse(value, out var address) && address.ToString().Equals(value, StringComparison.OrdinalIgnoreCase)
                ? address : throw new InvalidOperationException("Trusted proxies must be canonical IP addresses.")).ToArray();
        forwardLimit = settings.ForwardLimit;
    }

    private static bool Same(IPAddress? left, IPAddress? right) =>
        left is not null && right is not null && left.MapToIPv6().Equals(right.MapToIPv6());

    public IPAddress? ResolvedAddress(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        // Missing/rejected forwarding and a chain stopped at another known proxy remain unknown.
        return proxies.Any(proxy => Same(proxy, address)) ? null : address;
    }

    public bool Allows(HttpContext context) => guard.AllowsAddress(ResolvedAddress(context));
    public bool AllowsSession(HttpContext context) => guard.AllowsSession(context.User, ResolvedAddress(context));
    public bool Enforce(HttpContext context)
    {
        if (Allows(context)) return true;
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return false;
    }

    public void ConfigureForwarding(IApplicationBuilder app)
    {
        if (proxies.Length == 0) return; // Never enable the framework's trust-all empty-list behavior.
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = forwardLimit
        };
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in proxies) options.KnownProxies.Add(proxy);
        // The framework may process headers when RemoteIpAddress is null. Gate entry itself,
        // rather than relying only on KnownProxies, so an unknown sender stays unknown.
        app.UseWhen(context => proxies.Any(proxy => Same(proxy, context.Connection.RemoteIpAddress)), branch =>
        {
            branch.UseForwardedHeaders(options);
        });
    }
}

public static class DriveSignInMethods
{
    private const string ReturnUrlClaim = "vfilecenter:return-url";

    private const string SamlDisplayNameClaim = "vfilecenter:saml-display-name";

    public static string? SamlDisplayName(ClaimsPrincipal principal) =>
        AuthenticationMethod.Get(principal) == AuthenticationMethod.Saml ? principal.FindFirstValue(SamlDisplayNameClaim) : null;

    public static Claim[] Claims(ClaimsPrincipal principal, bool includeMfa = true) =>
        Claims(AuthenticationMethod.Get(principal), SamlDisplayName(principal), includeMfa && principal.HasClaim("amr", "mfa"));

    public static Claim[] Claims(string method, string? displayName, bool mfa = false)
    {
        var claims = new List<Claim> { AuthenticationMethod.Claim(method) };
        if (mfa) claims.Add(new Claim("amr", "mfa"));
        if (method == AuthenticationMethod.Saml && displayName is not null)
            claims.Add(new Claim(SamlDisplayNameClaim, displayName));
        return claims.ToArray();
    }

    public static void RefreshSessionClaims(ClaimsPrincipal current, ClaimsPrincipal refreshed)
    {
        var identity = (ClaimsIdentity)refreshed.Identity!;
        if (current.HasClaim("amr", "mfa"))
            identity.AddClaim(new Claim("amr", "mfa"));
        if (SamlDisplayName(current) is { } displayName)
            identity.AddClaim(new Claim(SamlDisplayNameClaim, displayName));
    }

    public static async Task StampPendingAsync(HttpContext context, string userId, string method, string? loginProvider = null, string? returnUrl = null, string? displayName = null)
    {
        // SignInManager has just queued this cookie in the response; it cannot be read from this request yet.
        var identity = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
        identity.AddClaim(new Claim(ClaimTypes.Name, userId));
        if (loginProvider != null) identity.AddClaim(new Claim(ClaimTypes.AuthenticationMethod, loginProvider));
        identity.AddClaim(new Claim(ReturnUrlClaim, DriveNavigation.ReturnUrl(returnUrl)));
        var principal = new ClaimsPrincipal(identity);
        AuthenticationMethod.Stamp(principal, method);
        if (method == AuthenticationMethod.Saml && displayName is not null)
            identity.AddClaim(new Claim(SamlDisplayNameClaim, displayName));
        await context.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, principal);
    }

    public static async Task<string> PendingReturnUrlAsync(HttpContext context) =>
        DriveNavigation.ReturnUrl((await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme)).Principal?.FindFirstValue(ReturnUrlClaim));

    public static async Task<string?> PendingSamlDisplayNameAsync(HttpContext context) =>
        (await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme)).Principal is { } pending
            ? SamlDisplayName(pending) : null;

    public static async Task<string> PendingMethodAsync(HttpContext context) =>
        AuthenticationMethod.Get((await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme)).Principal ?? new ClaimsPrincipal());
}

public static class DriveForwarding
{
    public static void UseDriveForwarding(this IApplicationBuilder app) =>
        app.ApplicationServices.GetRequiredService<DriveLocalPasswordAccess>().ConfigureForwarding(app);
}
