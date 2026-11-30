// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.Authentication;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DriveAuthSettings
{
    public bool RequireTotp { get; init; }
    public bool SamlEnabled { get; init; }
    public bool SamlJitEnabled { get; init; } = true;
    public string SamlJitDomain { get; init; } = "vehiclevision.jp, develop.vehiclevision.jp";
    public string SamlEntityId { get; init; } = "";
    public string SamlPublicBaseUrl { get; init; } = "";
    public string SamlIdpIssuer { get; init; } = "";
    public string SamlSsoUrl { get; init; } = "";
    public string SamlCertificatePem { get; init; } = "";
    public string SamlSigningPfxPath { get; init; } = "";
    public string SamlSigningPfxPassword { get; init; } = "";
}

public sealed class DriveAuthSettingsStore
{
    private readonly object sync = new();
    private readonly DriveAuthSettings initial;
    private readonly IDbContextFactory<DriveDbContext> factory;
    public DriveAuthSettingsStore(DrivePaths paths, IDbContextFactory<DriveDbContext> factory)
    {
        this.factory = factory;
        Directory.CreateDirectory(paths.IdentityDirectory);
        var path = Path.Combine(paths.IdentityDirectory, "Authentication.json");
        initial = File.Exists(path) ? JsonSerializer.Deserialize<DriveAuthSettings>(File.ReadAllText(path)) ?? new() : new();
    }
    public DriveAuthSettings Current
    {
        get
        {
            using var db = factory.CreateDbContext();
            var entry = db.Configuration.AsNoTracking().SingleOrDefault(x => x.Id == "Authentication");
            var settings = entry == null ? initial : JsonSerializer.Deserialize<DriveAuthSettings>(entry.ValueJson) ?? initial;
            return settings with { SamlSigningPfxPath = initial.SamlSigningPfxPath, SamlSigningPfxPassword = initial.SamlSigningPfxPassword };
        }
    }
    public void Initialize()
    {
        using var db = factory.CreateDbContext();
        if (db.Configuration.Any(x => x.Id == "Authentication")) return;
        db.Configuration.Add(new DriveConfiguration { Id = "Authentication", ValueJson = JsonSerializer.Serialize(initial with { SamlSigningPfxPath = "", SamlSigningPfxPassword = "" }) });
        try { db.SaveChanges(); }
        catch (DbUpdateException) when (db.Configuration.AsNoTracking().Any(x => x.Id == "Authentication")) { }
    }
    public void Save(DriveAuthSettings value)
    {
        if (value.SamlEnabled && value.SamlJitEnabled && DriveSamlProvisioning.ParseDomains(value.SamlJitDomain).Length == 0)
            throw new ArgumentException("JITプロビジョニングには有効なメールドメインが必要です。");
        if (value.SamlEnabled && (!Uri.TryCreate(value.SamlSsoUrl, UriKind.Absolute, out var sso) || sso.Scheme != "https" || !Uri.TryCreate(value.SamlPublicBaseUrl, UriKind.Absolute, out var origin) || origin.Scheme != "https" || string.IsNullOrWhiteSpace(value.SamlEntityId) || string.IsNullOrWhiteSpace(value.SamlIdpIssuer) || string.IsNullOrWhiteSpace(value.SamlCertificatePem)))
            throw new ArgumentException("SAMLにはSP Entity ID、IdP Issuer、HTTPSのSSO URL、IdP署名証明書が必要です。");
        lock (sync)
        {
            using var db = factory.CreateDbContext();
            var entry = db.Configuration.SingleOrDefault(x => x.Id == "Authentication");
            if (entry == null) { entry = new DriveConfiguration { Id = "Authentication" }; db.Configuration.Add(entry); }
            entry.ValueJson = JsonSerializer.Serialize(value with { SamlSigningPfxPath = "", SamlSigningPfxPassword = "" });
            db.SaveChanges();
        }
    }
}

public static class DriveAuthentication
{
    public static void AddDriveServices(this IServiceCollection services, DrivePaths paths, AzureFileStorage? blobStorage = null)
    {
        Directory.CreateDirectory(paths.Root);
        var infrastructure = DriveInfrastructureSettings.Load(paths);
        infrastructure.ValidateForHosting(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")));
        if (!string.IsNullOrWhiteSpace(infrastructure.FileStoragePath)) paths = paths with { SharedObjectDirectory = infrastructure.FileStoragePath };
        services.AddSingleton(paths);
        var passkeys = DrivePasskeySettings.Load(paths);
        services.AddSingleton(passkeys);
        services.AddSingleton(TimeProvider.System);
        services.Configure<IdentityPasskeyOptions>(passkeys.Configure);
        services.AddScoped<DrivePasskeyWriteScope>();
        services.AddScoped<DrivePasskeys>();
        services.AddScoped<IPasskeyHandler<DriveUser>, PasskeyHandler<DriveUser>>();
        services.AddSingleton<DrivePasskeyCeremonies>();
        services.AddSingleton(new DriveLocalPasswordAccess(DriveLocalPasswordSettings.Load(paths)));
        // Auto-enabled IIS/App Service forwarding must not run with a broader trust policy before our gate.
        // Our explicit middleware supplies its own options after the sender IP has been checked.
        services.PostConfigure<ForwardedHeadersOptions>(options => options.ForwardedHeaders = ForwardedHeaders.None);
        if (infrastructure.FileStorageProvider.Equals("AzureBlob", StringComparison.OrdinalIgnoreCase))
        {
            if (blobStorage == null) services.AddSingleton<AzureFileStorage>(); else services.AddSingleton(blobStorage);
            services.AddSingleton<IDriveObjectStore, BlobDriveObjectStore>();
        }
        else if (infrastructure.FileStorageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IDriveObjectStore, LocalDriveObjectStore>();
        else throw new ArgumentException("FileStorageProvider must be Local or AzureBlob.");
        services.AddSingleton<DriveAuthSettingsStore>();
        services.AddSingleton(infrastructure);
        services.AddDbContextFactory<DriveDbContext>(options => infrastructure.ConfigureDatabase(options, paths));
        infrastructure.AddCache(services);
        services.AddSession(options => { options.IdleTimeout = TimeSpan.FromHours(8); options.Cookie.Name = "VehicleVision.FileCenter.Session"; options.Cookie.HttpOnly = true; options.Cookie.IsEssential = true; });
        services.AddIdentity<DriveUser, IdentityRole>(options =>
        {
            options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
            options.Password.RequiredLength = 12;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            options.User.RequireUniqueEmail = true;
        }).AddEntityFrameworkStores<DriveDbContext>().AddDefaultTokenProviders();
        services.AddScoped<IUserStore<DriveUser>, DrivePasskeyUserStore>();
        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/Denied";
            options.Cookie.Name = "VehicleVision.FileCenter";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.Events.OnRedirectToLogin = context =>
            {
                var request = context.Request;
                if (DriveNavigation.IsBrowserLogout(request))
                    context.Response.Redirect(DriveNavigation.VHubHome);
                else if (DriveNavigation.IsBrowserGet(request) && DriveNavigation.IsPage(request.Path))
                    context.Response.Redirect(context.RedirectUri);
                else
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                if (DriveNavigation.IsBrowserGet(context.Request) && DriveNavigation.IsPage(context.Request.Path))
                    context.Response.Redirect(context.RedirectUri);
                else
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
            options.Events.OnSigningIn = async context =>
            {
                if (passkeys.Enabled && context.Principal?.Identity?.IsAuthenticated == true)
                {
                    await context.HttpContext.RequestServices.GetRequiredService<DrivePasskeys>().InvalidateBrowser(context.HttpContext);
                    DrivePasskeySessions.New(context.Principal);
                }
            };
            options.Events.OnSigningOut = async context =>
            {
                if (passkeys.Enabled) await context.HttpContext.RequestServices.GetRequiredService<DrivePasskeys>().InvalidateBrowser(context.HttpContext);
            };
        });
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.FromMinutes(1);
            options.OnRefreshingPrincipal = context =>
            {
                // Runs only after Identity validates the existing cookie's user/security stamp.
                // Keep just the server-issued sign-in method and MFA result, never old roles or other claims.
                if (context.NewPrincipal is not { } refreshed) return Task.CompletedTask;
                var current = context.CurrentPrincipal ?? new ClaimsPrincipal();
                if (passkeys.Enabled) DrivePasskeySessions.Refresh(current, refreshed);
                AuthenticationMethod.Stamp(refreshed, AuthenticationMethod.Get(current));
                foreach (var identity in refreshed.Identities)
                    foreach (var claim in identity.FindAll("amr").ToArray()) identity.RemoveClaim(claim);
                if (current.HasClaim("amr", "mfa"))
                    ((ClaimsIdentity)refreshed.Identity!).AddClaim(new Claim("amr", "mfa"));
                return Task.CompletedTask;
            };
        });
        var protection = services.AddDataProtection().SetApplicationName(FileCenterConsts.AppName)
            .PersistKeysToDbContext<DriveDbContext>();
        if (!string.IsNullOrWhiteSpace(infrastructure.DataProtectionCertificatePath))
            protection.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(infrastructure.DataProtectionCertificatePath, infrastructure.DataProtectionCertificatePassword));
        else if (!string.IsNullOrWhiteSpace(infrastructure.DataProtectionCertificateThumbprint))
            protection.ProtectKeysWithCertificate(infrastructure.LoadDataProtectionCertificateFromStore());
        else if (OperatingSystem.IsWindows() && !infrastructure.SessionProvider.Equals("Redis", StringComparison.OrdinalIgnoreCase)) protection.ProtectKeysWithDpapi();
        services.AddSingleton<DriveTicketStore>();
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme).Configure<DriveTicketStore>((options, store) => options.SessionStore = store);
        services.AddMemoryCache();
        services.AddSingleton<DriveSamlReplayCache>();
        services.AddScoped<DriveAccess>();
        services.AddScoped<DriveStorage>();
        services.AddSingleton(DriveTrashSettings.Load());
        services.AddScoped<DriveTrash>();
        services.AddScoped<DriveGuestLinks>();
        services.AddScoped<DriveSentUrls>();
        services.AddScoped<DriveSaml>();
        services.AddScoped<DriveSamlLauncher>();
        services.AddScoped<DriveSamlProvisioning>();
        services.AddScoped<DriveAccountImport>();
        services.AddHostedService<DriveHousekeeping>();
    }

    public static async Task InitializeDriveAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DriveDbContext>();
        await db.Database.EnsureCreatedAsync();
        if (scope.ServiceProvider.GetRequiredService<DrivePasskeySettings>().Enabled) await DrivePasskeySchema.AssertReadyAsync(db);
        if (scope.ServiceProvider.GetService<AzureFileStorage>() is { } blob) await blob.InitializeAsync();
        scope.ServiceProvider.GetRequiredService<DriveAuthSettingsStore>().Initialize();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync(DriveAccess.Administrator))
            Ensure(await roles.CreateAsync(new IdentityRole(DriveAccess.Administrator)));
        if (await db.Users.AnyAsync()) return;
        var paths = scope.ServiceProvider.GetRequiredService<DrivePaths>();
        Directory.CreateDirectory(paths.IdentityDirectory);
        string credentialPath = Path.Combine(paths.IdentityDirectory, "InitialAdministrator.json");
        var credentials = File.Exists(credentialPath)
            ? JsonSerializer.Deserialize<InitialAdministrator>(File.ReadAllText(credentialPath))!
            : new InitialAdministrator("admin", Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "aA1!", "admin@filecenter.invalid");
        if (!File.Exists(credentialPath))
            await File.WriteAllTextAsync(credentialPath, JsonSerializer.Serialize(credentials, new JsonSerializerOptions { WriteIndented = true }));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var admin = new DriveUser { UserName = credentials.UserName, Email = credentials.Email, DisplayName = "管理者" };
        Ensure(await users.CreateAsync(admin, credentials.Password));
        Ensure(await users.AddToRoleAsync(admin, DriveAccess.Administrator));
    }

    public sealed record InitialAdministrator(string UserName, string Password, string Email);

    public static async Task<bool> VerifyAuthenticatorAsync(UserManager<DriveUser> users, DriveUser user, string code)
    {
        if (await users.IsLockedOutAsync(user)) return false;
        if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
        {
            Ensure(await users.AccessFailedAsync(user));
            return false;
        }
        Ensure(await users.ResetAccessFailedCountAsync(user));
        return true;
    }

    public static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded) throw new ArgumentException(string.Join(" / ", System.Linq.Enumerable.Select(result.Errors, x => x.Description)));
    }

    public static IApplicationBuilder UseDriveAccountPolicy(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated == true)
            {
                var users = context.RequestServices.GetRequiredService<UserManager<DriveUser>>();
                var user = await users.GetUserAsync(context.User);
                if (user == null || user.IsDisabled || await users.IsLockedOutAsync(user) || context.User.FindFirstValue(users.Options.ClaimsIdentity.SecurityStampClaimType) != user.SecurityStamp)
                {
                    await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                    context.User = new ClaimsPrincipal(new ClaimsIdentity());
                }
                else
                {
                    if (AuthenticationMethod.Get(context.User) == AuthenticationMethod.Passkey && !context.RequestServices.GetRequiredService<DrivePasskeySettings>().Enabled
                        || !context.RequestServices.GetRequiredService<DriveLocalPasswordAccess>().AllowsSession(context))
                    {
                        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                        context.User = new ClaimsPrincipal(new ClaimsIdentity());
                        await next();
                        return;
                    }
                    // Refresh roles from the database; revocations don't wait for a cookie refresh.
                    var identity = (ClaimsIdentity)context.User.Identity;
                    foreach (var claim in System.Linq.Enumerable.ToArray(identity.FindAll(identity.RoleClaimType))) identity.RemoveClaim(claim);
                    foreach (string role in await users.GetRolesAsync(user)) identity.AddClaim(new Claim(identity.RoleClaimType, role));
                    var settings = context.RequestServices.GetRequiredService<DriveAuthSettingsStore>().Current;
                    bool exempt = context.Request.Path.StartsWithSegments("/Account") || context.Request.Path.StartsWithSegments("/Saml") || context.Request.Path.StartsWithSegments("/NavigationError");
                    if ((settings.RequireTotp || user.RequireTotp || user.TwoFactorEnabled) && (!user.TwoFactorEnabled || !context.User.HasClaim("amr", "mfa")) && !exempt)
                    {
                        if (user.TwoFactorEnabled)
                        {
                            await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                            context.Response.Redirect("/Account/Login");
                        }
                        else context.Response.Redirect("/Account/Authenticator");
                        return;
                    }
                }
            }
            await next();
        });
}
