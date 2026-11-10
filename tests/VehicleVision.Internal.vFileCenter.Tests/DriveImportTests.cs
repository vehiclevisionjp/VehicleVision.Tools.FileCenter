// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveImportTests
{
    [Fact]
    public void ParserSupportsQuotedUtf8AndGoogleWorkspaceHeaderNames()
    {
        var rows = DriveAccountImport.Parse(new StringReader("\uFEFFFirst Name [Required],Last Name [Required],Email Address [Required],Password [Required]\n太郎,山田,user@example.com,********\n"));
        Assert.Single(rows); Assert.Equal("user@example.com", rows[0].UserName); Assert.Equal("山田 太郎", rows[0].DisplayName); Assert.Equal("", rows[0].Password);
        var quoted = DriveAccountImport.Parse(new StringReader("userName,email,displayName,groups\nuser,u@example.com,\"Name, With Comma\",\"Team, One;Team Two\""));
        Assert.Equal("Name, With Comma", quoted[0].DisplayName); Assert.Equal(2, quoted[0].Groups.Length);
    }

    [Fact]
    public void DuplicateHeadersAndInvalidFlagsDoNotSilentlyChangeMeaning()
    {
        Assert.Throws<ArgumentException>(() => DriveAccountImport.Parse(new StringReader("email,email\na@x.test,a@x.test")));
        var rows = DriveAccountImport.Parse(new StringReader("userName,email,requireTotp\nu,u@example.test,maybe\nu,u@example.test,true"));
        Assert.NotEmpty(rows[0].Errors); Assert.NotEmpty(rows[1].Errors);
    }

    [Fact]
    public async Task PreviewDoesNotExposePasswordsAndApplyCreatesGroupsExactlyOnce()
    {
        await using var f = new DriveTestFixture(); using var services = Services(f); await services.InitializeDriveAsync();
        using var scope = services.CreateScope(); var importer = scope.ServiceProvider.GetRequiredService<DriveAccountImport>(); var db = scope.ServiceProvider.GetRequiredService<DriveDbContext>();
        var csv = "userName,email,displayName,password,groups,requireTotp,disabled\nu1,u1@example.test,利用者1,Import-TestPassword123!,開発;営業,true,false\nu2,u2@example.test,利用者2,Import-TestPassword123!,開発,false,true";
        var preview = await importer.PreviewAsync(new StringReader(csv), "creator", false, default);
        Assert.False(preview.HasErrors); Assert.Equal(1, await db.Users.CountAsync());
        Assert.True(preview.Rows[0].RequireTotp); Assert.True(preview.Rows[1].Disabled);
        Assert.DoesNotContain("Import-TestPassword123!", JsonSerializer.Serialize(preview));
        Assert.DoesNotContain("Import-TestPassword123!", (await db.ImportJobs.SingleAsync()).ProtectedPlan);
        var result = await importer.ApplyAsync(preview.Id, "creator", default);
        Assert.Equal(2, result.Created); Assert.Equal(3, await db.Users.CountAsync()); Assert.Equal(2, await db.Groups.CountAsync()); Assert.Equal(3, await db.GroupMembers.CountAsync());
        Assert.True((await db.Users.SingleAsync(x => x.UserName == "u1")).RequireTotp);
        Assert.True((await db.Users.SingleAsync(x => x.UserName == "u2")).IsDisabled);
        Assert.Equal("", (await db.ImportJobs.AsNoTracking().SingleAsync()).ProtectedPlan);
        await Assert.ThrowsAsync<ArgumentException>(() => importer.ApplyAsync(preview.Id, "creator", default));
    }

    [Fact]
    public async Task AdminAccountsCannotBeOverwrittenByCsvAndErrorsAreNotStored()
    {
        await using var f = new DriveTestFixture(); using var services = Services(f); await services.InitializeDriveAsync();
        using var scope = services.CreateScope(); var importer = scope.ServiceProvider.GetRequiredService<DriveAccountImport>(); var db = scope.ServiceProvider.GetRequiredService<DriveDbContext>();
        var preview = await importer.PreviewAsync(new StringReader("userName,email,displayName\nadmin,admin@filecenter.invalid,Changed"), "creator", true, default);
        Assert.True(preview.HasErrors); Assert.Contains(preview.Rows[0].Errors, x => x.Contains("管理者")); Assert.Empty(await db.ImportJobs.ToListAsync());
    }

    [Fact]
    public async Task OtherAdministratorsAndExpiredPlansCannotApplyAnImport()
    {
        await using var f = new DriveTestFixture(); using var services = Services(f); await services.InitializeDriveAsync();
        using var scope = services.CreateScope(); var importer = scope.ServiceProvider.GetRequiredService<DriveAccountImport>(); var db = scope.ServiceProvider.GetRequiredService<DriveDbContext>();
        var preview = await importer.PreviewAsync(new StringReader("userName,email,password\nu,u@example.test,Import-TestPassword123!"), "creator", false, default);
        await Assert.ThrowsAsync<ArgumentException>(() => importer.ApplyAsync(preview.Id, "another-admin", default));
        await db.ImportJobs.Where(x => x.Id == preview.Id).ExecuteUpdateAsync(x => x.SetProperty(v => v.ExpiresUtc, DateTime.UtcNow.AddMinutes(-1)));
        await Assert.ThrowsAsync<ArgumentException>(() => importer.ApplyAsync(preview.Id, "creator", default));
        Assert.Equal(1, await db.Users.CountAsync());
    }

    [Fact]
    public async Task AConflictAfterPreviewRollsBackAllEarlierRows()
    {
        await using var f = new DriveTestFixture(); using var services = Services(f); await services.InitializeDriveAsync();
        using var scope = services.CreateScope(); var importer = scope.ServiceProvider.GetRequiredService<DriveAccountImport>(); var db = scope.ServiceProvider.GetRequiredService<DriveDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<DriveUser>>();
        var preview = await importer.PreviewAsync(new StringReader("userName,email,password\nfirst,first@example.test,Import-TestPassword123!\nsecond,second@example.test,Import-TestPassword123!"), "creator", false, default);
        DriveAuthentication.Ensure(await users.CreateAsync(new DriveUser { UserName = "conflict", Email = "second@example.test" }, "Import-TestPassword123!"));
        await Assert.ThrowsAsync<ArgumentException>(() => importer.ApplyAsync(preview.Id, "creator", default));
        await using var fresh = await services.GetRequiredService<IDbContextFactory<DriveDbContext>>().CreateDbContextAsync();
        Assert.False(await fresh.Users.AnyAsync(x => x.UserName == "first")); Assert.Null((await fresh.ImportJobs.SingleAsync()).AppliedUtc);
    }

    private static ServiceProvider Services(DriveTestFixture f)
    {
        Directory.CreateDirectory(f.Paths.IdentityDirectory);
        File.WriteAllText(Path.Combine(f.Paths.IdentityDirectory, "Infrastructure.json"), JsonSerializer.Serialize(new DriveInfrastructureSettings { DatabaseConnectionString = new SqliteConnectionStringBuilder { DataSource = f.Paths.DatabaseFile, Pooling = false, ForeignKeys = true }.ToString() }));
        var services = new ServiceCollection(); services.AddLogging(); services.AddDriveServices(f.Paths); return services.BuildServiceProvider();
    }
}
