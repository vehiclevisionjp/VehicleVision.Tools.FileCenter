// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveSessionAndGuestTests
{
    [Fact]
    public async Task GuestLinksExpireRotateAndRevokeWithoutListingPrivateFiles()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var site = await f.Site(owner);
        var first = f.Guests.Enable(site, DateTime.UtcNow.AddDays(1));
        Assert.True(f.Guests.Validate(site, first, DateTime.UtcNow));
        Assert.False(f.Guests.Validate(site, first, DateTime.UtcNow.AddDays(2)));
        var second = f.Guests.Enable(site, null);
        Assert.False(f.Guests.Validate(site, first, DateTime.UtcNow));
        Assert.True(f.Guests.Validate(site, second, DateTime.UtcNow));
        Assert.Equal(second, f.Guests.GetToken(site));
        f.Guests.Disable(site);
        Assert.False(f.Guests.Validate(site, second, DateTime.UtcNow));
    }

    [Fact]
    public async Task InprocTicketsAreProtectedRenewableAndRemovedOnLogout()
    {
        await using var f = new DriveTestFixture();
        using var services = new ServiceCollection().AddDistributedMemoryCache().BuildServiceProvider();
        var cache = services.GetRequiredService<IDistributedCache>();
        var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(f.Root, "ticket-keys")));
        var store = new DriveTicketStore(cache, protection);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "private-user") }, "test")), new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, "test");
        var key = await store.StoreAsync(ticket);
        Assert.Equal("private-user", (await store.RetrieveAsync(key))!.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.DoesNotContain("private-user", System.Text.Encoding.UTF8.GetString((await cache.GetAsync("AuthenticationTicket:" + key))!));
        await store.RenewAsync(key, ticket);
        await store.RemoveAsync(key);
        Assert.Null(await store.RetrieveAsync(key));
    }

    [Fact]
    public async Task TamperedTicketIsNotAccepted()
    {
        await using var f = new DriveTestFixture();
        using var services = new ServiceCollection().AddDistributedMemoryCache().BuildServiceProvider();
        var cache = services.GetRequiredService<IDistributedCache>();
        var store = new DriveTicketStore(cache, DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(f.Root, "ticket-keys"))));
        await cache.SetAsync("AuthenticationTicket:tampered", new byte[] { 1, 2, 3 });
        Assert.Null(await store.RetrieveAsync("tampered"));
    }
}
