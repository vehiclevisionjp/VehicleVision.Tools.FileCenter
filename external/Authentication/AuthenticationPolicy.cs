using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

namespace VehicleVision.Internal.Authentication;

/// <summary>Shared vBatch/vProxy policy. App-specific cookie names, keys, stores and roles stay with each app.</summary>
public static class AuthenticationPolicy
{
    public const int PasswordLength = 14;
    public const int MaxFailedAttempts = 5;
    public const int LoginRequestsPerMinute = 20;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SessionDuration = TimeSpan.FromHours(2);
    public static bool IsValidPassword(string password) => password.Length is >= PasswordLength and <= 256 && password.Any(c => c is >= 'A' and <= 'Z') && password.Any(c => c is >= 'a' and <= 'z') && password.Any(c => c is >= '0' and <= '9');
    public static void ConfigureIdentity(IdentityOptions options)
    {
        options.Password.RequiredLength = PasswordLength;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = MaxFailedAttempts;
        options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
    }
    public static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = SessionDuration;
        options.SlidingExpiration = false;
    }
}
