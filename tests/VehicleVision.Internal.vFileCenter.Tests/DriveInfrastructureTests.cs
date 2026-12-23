// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute() { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FILECENTER_TEST_SQLSERVER_CONNECTION"))) Skip = "Set FILECENTER_TEST_SQLSERVER_CONNECTION to run against an isolated SQL Server test database."; }
}
public sealed class RedisFactAttribute : FactAttribute
{
    public RedisFactAttribute() { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FILECENTER_TEST_REDIS_CONFIGURATION"))) Skip = "Set FILECENTER_TEST_REDIS_CONFIGURATION to test Redis session storage."; }
}

public class DriveInfrastructureTests
{
    [SqlServerFact]
    public async Task SqlServerCreatesRealSchemaAndSupportsHierarchiesAndGroupPermissions()
    {
        var name = "FileCenterTest_" + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("FILECENTER_TEST_SQLSERVER_CONNECTION")) { InitialCatalog = name };
        var options = new DbContextOptionsBuilder<DriveDbContext>().UseSqlServer(connection.ConnectionString).Options;
        await using var db = new DriveDbContext(options);
        try
        {
            await db.Database.EnsureCreatedAsync();
            var owner = new DriveUser { Id = Guid.NewGuid().ToString(), UserName = "owner" };
            var member = new DriveUser { Id = Guid.NewGuid().ToString(), UserName = "member" };
            db.Users.AddRange(owner, member); await db.SaveChangesAsync();
            var site = new DriveSite { OwnerId = owner.Id, Name = "SQL Server site" }; var group = new DriveGroup { Name = "SQL Server team" };
            db.Sites.Add(site); db.Groups.Add(group); await db.SaveChangesAsync();
            db.GroupMembers.Add(new() { GroupId = group.Id, UserId = member.Id });
            db.Grants.Add(new() { SiteId = site.Id, GroupId = group.Id, Permission = DrivePermission.Edit });
            db.Nodes.AddRange(new DriveNode { SiteId = site.Id, Name = "same", IsFolder = true }, new DriveNode { SiteId = site.Id, Name = "same", IsFolder = true });
            await db.SaveChangesAsync();
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, member.Id) }, "test"));
            Assert.Equal(DrivePermission.Edit, await new DriveAccess(db).GetPermissionAsync(site.Id, principal));
            Assert.Equal(site.Id, Assert.Single(await new DriveAccess(db).ListVisibleSitesAsync(principal, default)).Id);
            Assert.Equal(2, await db.Nodes.CountAsync());
            db.Grants.RemoveRange(db.Grants); await db.SaveChangesAsync();
            Assert.Equal(DrivePermission.None, await new DriveAccess(db).GetPermissionAsync(site.Id, principal));
            Assert.Empty(await new DriveAccess(db).ListVisibleSitesAsync(principal, default));
        }
        finally
        {
            if (!new SqlConnectionStringBuilder(db.Database.GetConnectionString()).InitialCatalog.StartsWith("FileCenterTest_", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe test database cleanup");
            await db.Database.EnsureDeletedAsync();
        }
    }

    [RedisFact]
    public async Task RedisSessionsAreSharedAndLogoutRevokesAcrossInstances()
    {
        await using var f = new DriveTestFixture();
        string prefix = "FileCenterTest:" + Guid.NewGuid().ToString("N") + ":";
        var options = Options.Create(new RedisCacheOptions { Configuration = Environment.GetEnvironmentVariable("FILECENTER_TEST_REDIS_CONFIGURATION"), InstanceName = prefix });
        using var firstCache = new RedisCache(options); using var secondCache = new RedisCache(options);
        var directory = new DirectoryInfo(Path.Combine(f.Root, "shared-keys"));
        var first = new DriveTicketStore(firstCache, DataProtectionProvider.Create(directory));
        var second = new DriveTicketStore(secondCache, DataProtectionProvider.Create(directory));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "session-user") }, "test")), new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(1) }, "test");
        var key = await first.StoreAsync(ticket);
        try { Assert.Equal("session-user", (await second.RetrieveAsync(key))!.Principal.FindFirstValue(ClaimTypes.NameIdentifier)); }
        finally { await second.RemoveAsync(key); }
        Assert.Null(await first.RetrieveAsync(key));
    }
}
