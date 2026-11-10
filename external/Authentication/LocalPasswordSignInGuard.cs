using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace VehicleVision.Internal.Authentication;

/// <summary>
/// Required vCommon contract for local-password POSTs and sessions. Uses only the
/// resolved connection address; disabled or missing legacy policy never grants access.
/// </summary>
public sealed class LocalPasswordSignInGuard(LocalPasswordAccessPolicy policy)
{
    public bool AllowsAddress(IPAddress? remoteIpAddress) => policy.Enabled && policy.AllowsAddress(remoteIpAddress);

    public bool AllowsSession(ClaimsPrincipal principal, IPAddress? remoteIpAddress) =>
        principal.Identities.Any(identity => identity.IsAuthenticated) &&
        (AuthenticationMethod.Get(principal) is AuthenticationMethod.Saml or AuthenticationMethod.Passkey || AllowsAddress(remoteIpAddress));

    /// <summary>Call after trusted forwarding resolution, before any credential verification.</summary>
    public bool Enforce(HttpContext context)
    {
        if (AllowsAddress(context.Connection.RemoteIpAddress)) return true;
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return false;
    }

    /// <summary>Never invokes credential verification for a rejected source.</summary>
    public async Task<bool> TryAuthenticateAsync(HttpContext context, Func<CancellationToken, Task<bool>> authenticate)
    {
        ArgumentNullException.ThrowIfNull(authenticate);
        if (!Enforce(context)) return false;
        return await authenticate(context.RequestAborted);
    }
}
