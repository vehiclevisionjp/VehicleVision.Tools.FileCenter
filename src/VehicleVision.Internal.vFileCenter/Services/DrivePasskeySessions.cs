// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Linq;
using System.Security.Claims;
namespace VehicleVision.Internal.vFileCenter.Services;

public static class DrivePasskeySessions
{
    public const string ClaimType = "urn:vehiclevision:filecenter:authentication-session";
    private const string Issuer = "VehicleVision.Internal.vFileCenter.Session.v1";
    private static void Remove(ClaimsPrincipal principal)
    {
        foreach (var identity in principal.Identities) foreach (var claim in identity.FindAll(ClaimType).ToArray()) identity.RemoveClaim(claim);
    }
    public static string? Get(ClaimsPrincipal principal)
    {
        var values = principal.Identities.Where(x => x.IsAuthenticated).SelectMany(x => x.FindAll(ClaimType)).ToArray();
        return values.Length == 1 && values[0].Issuer == Issuer && values[0].OriginalIssuer == Issuer && DrivePasskeyCeremonies.IsToken(values[0].Value) ? values[0].Value : null;
    }
    public static void New(ClaimsPrincipal principal)
    {
        Remove(principal);
        var identity = principal.Identities.First(x => x.IsAuthenticated);
        identity.AddClaim(new Claim(ClaimType, DrivePasskeyCeremonies.NewToken(), ClaimValueTypes.String, Issuer, Issuer));
    }
    public static void Refresh(ClaimsPrincipal current, ClaimsPrincipal refreshed)
    {
        var value = Get(current); Remove(refreshed);
        if (value is not null) refreshed.Identities.First(x => x.IsAuthenticated).AddClaim(new Claim(ClaimType, value, ClaimValueTypes.String, Issuer, Issuer));
    }
}
