using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;

namespace VehicleVision.Internal.Authentication;

public sealed class LocalPasswordAccessOptions
{
    public bool Enabled {get;set;}
    public string[] AllowedNetworks {get;set;}=[];
}

public static class AuthenticationMethod
{
    public const string ClaimType="urn:vehiclevision:authentication:method";
    public const string LocalPassword="local-password";
    public const string Saml="saml";
    public const string Passkey="passkey";
    // Distinguishes the server-stamped marker from an inherited provider claim.
    // This label is not proof of WebAuthn; callers must validate the ceremony first.
    public const string PasskeyClaimIssuer="urn:vehiclevision:authentication:server";
    public static string Get(ClaimsPrincipal principal)
    {
        var claims=principal.Identities.Where(i=>i.IsAuthenticated).SelectMany(i=>i.FindAll(ClaimType)).ToArray();
        if(claims.Length!=1)return LocalPassword;
        if(claims[0].Value==Saml)return Saml;
        return claims[0].Value==Passkey && claims[0].Issuer==PasskeyClaimIssuer && claims[0].OriginalIssuer==PasskeyClaimIssuer ? Passkey : LocalPassword;
    }
    public static Claim Claim(string method)=>method switch
    {
        Passkey=>new Claim(ClaimType,method,ClaimValueTypes.String,PasskeyClaimIssuer,PasskeyClaimIssuer),
        LocalPassword or Saml=>new Claim(ClaimType,method),
        _=>throw new ArgumentOutOfRangeException(nameof(method))
    };
    public static void Stamp(ClaimsPrincipal principal,string method)
    {
        var claim=Claim(method);
        var identities=principal.Identities.Where(i=>i.IsAuthenticated).ToArray();
        if(identities.Length==0)throw new InvalidOperationException("Authentication method requires an authenticated identity.");
        foreach(var identity in identities)foreach(var existing in identity.FindAll(ClaimType).ToArray())identity.RemoveClaim(existing);
        identities[0].AddClaim(claim);
    }
}

/// <summary>Only accepts the server's resolved RemoteIpAddress. Never reads forwarded headers.</summary>
public sealed class LocalPasswordAccessPolicy
{
    public const string SectionName="Authentication:LocalPasswordAccess";
    private readonly IPNetwork[] networks;
    public bool Enabled {get;}
    public LocalPasswordAccessPolicy(LocalPasswordAccessOptions options)
    {
        Enabled=options.Enabled;
        if(!Enabled){networks=[];return;}
        if(options.AllowedNetworks is null || options.AllowedNetworks.Length is 0 or >1024)throw new InvalidOperationException("Enabled local-password access requires 1–1024 explicit IP/CIDR entries.");
        networks=options.AllowedNetworks.Select((value,index)=>Parse(value,index)).ToArray();
    }
    public bool AllowsAddress(IPAddress? address)
    {
        if(!Enabled)return true;
        if(address is null)return false;
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
        return networks.Any(n=>n.Contains(address));
    }
    public bool AllowsSession(ClaimsPrincipal principal,IPAddress? remoteIpAddress)=>AuthenticationMethod.Get(principal)==AuthenticationMethod.Saml || AllowsAddress(remoteIpAddress);
    private static IPNetwork Parse(string? value,int index)
    {
        InvalidOperationException Invalid()=>new($"Local-password access entry {index} is invalid; use an IP address or canonical CIDR.");
        if(string.IsNullOrWhiteSpace(value))throw Invalid();
        var parts=value.Trim().Split('/');
        if(parts.Length is <1 or >2 || parts[0].IndexOfAny(['%','[',']'])>=0 || !IPAddress.TryParse(parts[0],out var address))throw Invalid();
        // Reject legacy IPv4 shorthand, octal/hex notation and embedded IPv4 shorthand.
        var ipv4=parts[0].Contains('.') ? parts[0][(parts[0].LastIndexOf(':')+1)..] : address.AddressFamily==AddressFamily.InterNetwork ? parts[0] : null;
        if(ipv4 is not null)
        {
            var octets=ipv4.Split('.');
            if(octets.Length!=4 || octets.Any(o=>!byte.TryParse(o,NumberStyles.None,CultureInfo.InvariantCulture,out var octet) || octet.ToString(CultureInfo.InvariantCulture)!=o))throw Invalid();
        }
        var prefix=address.AddressFamily==AddressFamily.InterNetwork ? 32 : 128;
        if(parts.Length==2 && (!int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out prefix) || prefix<0 || prefix>(address.AddressFamily==AddressFamily.InterNetwork ? 32 : 128)))throw Invalid();
        if(address.IsIPv4MappedToIPv6)
        {
            if(prefix<96)throw Invalid();
            address=address.MapToIPv4();prefix-=96;
        }
        var bytes=address.GetAddressBytes();
        if(prefix%8!=0 && (bytes[prefix/8] & (255>>(prefix%8)))!=0)throw Invalid();
        for(var i=(prefix+7)/8;i<bytes.Length;i++)if(bytes[i]!=0)throw Invalid();
        try{return new IPNetwork(address,prefix);}
        catch(ArgumentException){throw Invalid();}
    }
}
