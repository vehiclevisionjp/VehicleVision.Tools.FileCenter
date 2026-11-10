// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveIdentityTests
{
    [Fact]
    public async Task PasswordsAreHashedAndFailedAttemptsLockTheAccount()
    {
        await using var f = new DriveTestFixture();
        Prepare(f);
        using var services = Services(f);
        await services.InitializeDriveAsync();
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<DriveUser>>();
        var user = new DriveUser { UserName = "local-user", Email = "local@example.invalid" };
        DriveAuthentication.Ensure(await users.CreateAsync(user, "LocalTest-Password123!"));
        Assert.NotEqual("LocalTest-Password123!", user.PasswordHash);
        Assert.True(await users.CheckPasswordAsync(user, "LocalTest-Password123!"));
        for (int i = 0; i < 5; i++) Assert.False((await signIn.CheckPasswordSignInAsync(user, "wrong", true)).Succeeded);
        Assert.True(await users.IsLockedOutAsync(user));
        Assert.True((await signIn.CheckPasswordSignInAsync(user, "LocalTest-Password123!", true)).IsLockedOut);
    }

    [Fact]
    public async Task TotpAndRecoveryCodesValidateAndRecoveryCodesCannotBeReused()
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        using var services = Services(f); await services.InitializeDriveAsync();
        using var scope = services.CreateScope(); var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var user = new DriveUser { UserName = "totp-user", Email = "totp@example.invalid" };
        DriveAuthentication.Ensure(await users.CreateAsync(user, "LocalTest-Password123!"));
        DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user));
        var key = await users.GetAuthenticatorKeyAsync(user);
        Assert.True(await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Totp(key!)));
        Assert.False(await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, "invalid"));
        DriveAuthentication.Ensure(await users.SetTwoFactorEnabledAsync(user, true));
        var recovery = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 2))!.ToArray();
        Assert.True((await users.RedeemTwoFactorRecoveryCodeAsync(user, recovery[0])).Succeeded);
        Assert.False((await users.RedeemTwoFactorRecoveryCodeAsync(user, recovery[0])).Succeeded);
    }

    [Fact]
    public async Task ServerSideSessionHonorsForcedTotpAndImmediateDisable()
    {
        await using var f = new DriveTestFixture(); Prepare(f);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddLogging(); builder.Services.AddRouting(); builder.Services.AddAuthorization(); builder.Services.AddDriveServices(f.Paths);
        await using var app = builder.Build();
        {
            await app.Services.InitializeDriveAsync();
            app.Use((context, next) => { context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback; return next(); });
            app.UseRouting(); app.UseSession(); app.UseAuthentication(); app.UseDriveAccountPolicy(); app.UseAuthorization();
            app.Run(async context =>
            {
                if (context.Request.Path == "/Account/TestLogin")
                {
                    var users = context.RequestServices.GetRequiredService<UserManager<DriveUser>>();
                    var signIn = context.RequestServices.GetRequiredService<SignInManager<DriveUser>>();
                    await signIn.SignInAsync((await users.FindByNameAsync("admin"))!, false);
                }
                else if (context.User.Identity?.IsAuthenticated != true) context.Response.StatusCode = 401;
                else await context.Response.WriteAsync("allowed");
            });
        }
        await app.StartAsync();
        var server = app.GetTestServer();
        using var client = server.CreateClient();
        var login = await client.GetAsync("/Account/TestLogin");
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(x => x.StartsWith("VehicleVision.FileCenter=")).Split(';')[0]);
        Assert.Equal("allowed", await client.GetStringAsync("/protected"));
        server.Services.GetRequiredService<DriveAuthSettingsStore>().Save(new() { RequireTotp = true });
        var challenge = await client.GetAsync("/protected");
        Assert.Equal(System.Net.HttpStatusCode.Redirect, challenge.StatusCode);
        Assert.EndsWith("/Account/Authenticator", challenge.Headers.Location!.ToString());
        server.Services.GetRequiredService<DriveAuthSettingsStore>().Save(new());
        using (var scope = server.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
            var user = (await users.FindByNameAsync("admin"))!; user.IsDisabled = true; await users.UpdateAsync(user);
        }
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/protected")).StatusCode);
    }

    [Fact]
    public async Task AuthenticatorManagementLocksAfterRepeatedFailuresAndResetsAfterSuccess()
    {
        await using var f = new DriveTestFixture(); Prepare(f); using var services = Services(f);
        await services.InitializeDriveAsync(); using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var user = (await users.FindByNameAsync("admin"))!;
        DriveAuthentication.Ensure(await users.ResetAuthenticatorKeyAsync(user));
        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        for (int i = 0; i < 5; i++) Assert.False(await DriveAuthentication.VerifyAuthenticatorAsync(users, user, "invalid"));
        Assert.True(await users.IsLockedOutAsync(user));
        Assert.False(await DriveAuthentication.VerifyAuthenticatorAsync(users, user, Totp(key)));
        DriveAuthentication.Ensure(await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.True(await DriveAuthentication.VerifyAuthenticatorAsync(users, user, Totp(key)));
        Assert.Equal(0, await users.GetAccessFailedCountAsync(user));
    }

    public static string Totp(string key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>(); int bits = 0; int value = 0;
        foreach (char c in key.TrimEnd('=')) { value = (value << 5) | alphabet.IndexOf(char.ToUpperInvariant(c)); bits += 5; if (bits >= 8) { bits -= 8; bytes.Add((byte)(value >> bits)); } }
        Span<byte> counter = stackalloc byte[8]; BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(bytes.ToArray(), counter); int offset = hash[^1] & 15;
        int number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & int.MaxValue;
        return (number % 1000000).ToString("D6");
    }
    private static void Prepare(DriveTestFixture f)
    {
        Directory.CreateDirectory(f.Paths.IdentityDirectory);
        File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "Infrastructure.json"), JsonSerializer.Serialize(new DriveInfrastructureSettings { DatabaseConnectionString = new SqliteConnectionStringBuilder { DataSource = f.Paths.DatabaseFile, Pooling = false, ForeignKeys = true }.ToString() }));
        File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "LocalPasswordAccess.json"), JsonSerializer.Serialize(new DriveLocalPasswordSettings { AllowedNetworks = ["127.0.0.1/32"] }));
    }
    private static ServiceProvider Services(DriveTestFixture f)
    {
        var services = new ServiceCollection(); services.AddLogging(); services.AddDriveServices(f.Paths); return services.BuildServiceProvider();
    }
}
