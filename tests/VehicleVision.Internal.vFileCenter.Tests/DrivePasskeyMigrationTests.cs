// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;
namespace VehicleVision.Internal.vFileCenter.Tests;
public sealed class DrivePasskeyMigrationTests
{
    [Fact]
    public async Task AdditiveSqliteScriptPreservesLegacyIdentityAndSupportsNativePasskeys()
    {
        var path = Path.Combine(Path.GetTempPath(), "FileCenterPasskeyMigration_" + Guid.NewGuid().ToString("N") + ".db");
        try { await Verify("sqlite", new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()); }
        finally { if (!Path.GetFullPath(path).StartsWith(Path.Combine(Path.GetTempPath(), "FileCenterPasskeyMigration_"), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(); File.Delete(path); }
    }
    [SqlServerFact]
    public async Task AdditiveSqlServerScriptPreservesLegacyIdentityAndSupportsNativePasskeys()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("FILECENTER_TEST_SQLSERVER_CONNECTION")) { InitialCatalog = "FileCenterPasskeyMigration_" + Guid.NewGuid().ToString("N") };
        try { await Verify("sqlserver", connection.ConnectionString); }
        finally { await using var db = new DriveDbContext(new DbContextOptionsBuilder<DriveDbContext>().UseSqlServer(connection.ConnectionString).Options); if (!connection.InitialCatalog.StartsWith("FileCenterPasskeyMigration_", StringComparison.Ordinal)) throw new InvalidOperationException(); await db.Database.EnsureDeletedAsync(); }
    }
    private static async Task Verify(string provider, string connection)
    {
        var oldOptions = new DbContextOptionsBuilder<LegacyIdentity>(); var newOptions = new DbContextOptionsBuilder<DriveDbContext>();
        if (provider == "sqlserver") { oldOptions.UseSqlServer(connection); newOptions.UseSqlServer(connection); } else { oldOptions.UseSqlite(connection); newOptions.UseSqlite(connection); }
        const string stamp = "unchanged-stamp", passwordHash = "synthetic-existing-hash";
        var user = new DriveUser { Id = "legacy-user", UserName = "legacy", NormalizedUserName = "LEGACY", SecurityStamp = stamp, PasswordHash = passwordHash, PhoneNumber = new string('9', 400), SamlSubject = "existing-subject" };
        await using (var old = new LegacyIdentity(oldOptions.Options))
        {
            await old.Database.EnsureCreatedAsync(); old.Users.Add(user); old.UserLogins.Add(new() { UserId = user.Id, LoginProvider = new string('p', 180), ProviderKey = new string('k', 180) }); await old.SaveChangesAsync();
        }
        await using var db = new DriveDbContext(newOptions.Options);
        await Assert.ThrowsAsync<InvalidOperationException>(() => DrivePasskeySchema.AssertReadyAsync(db));
        var directory = new DirectoryInfo(AppContext.BaseDirectory); while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "deploy", "sql", "passkeys-" + provider + ".sql"))) directory = directory.Parent;
        Assert.NotNull(directory); var sql = await File.ReadAllTextAsync(Path.Combine(directory!.FullName, "deploy", "sql", "passkeys-" + provider + ".sql"));
        await db.Database.ExecuteSqlRawAsync(sql); await db.Database.ExecuteSqlRawAsync(sql); // operator script is idempotent
        await DrivePasskeySchema.AssertReadyAsync(db);
        var saved = await db.Users.SingleAsync(); Assert.Equal(stamp, saved.SecurityStamp); Assert.Equal(passwordHash, saved.PasswordHash); Assert.Equal(user.PhoneNumber, saved.PhoneNumber); Assert.Equal(user.SamlSubject, saved.SamlSubject);
        Assert.Equal(180, (await db.UserLogins.SingleAsync()).ProviderKey.Length);
        var writes = new DrivePasskeyWriteScope(); using var store = new DrivePasskeyUserStore(db, new IdentityErrorDescriber(), writes);
        var info = new UserPasskeyInfo(new byte[1024], [1, 2], DateTimeOffset.UtcNow, 0, null, true, false, false, [], []);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        using (writes.Enter(DrivePasskeyWriteKind.Create)) await store.AddOrUpdatePasskeyAsync(saved, info, default);
        await transaction.CommitAsync(); Assert.Single(await store.GetPasskeysAsync(saved, default));
    }
    private sealed class LegacyIdentity(DbContextOptions<LegacyIdentity> options) : IdentityDbContext<DriveUser>(options)
    {
        protected override void OnModelCreating(ModelBuilder model) { base.OnModelCreating(model); model.Ignore<IdentityUserPasskey<string>>(); model.Entity<DriveUser>().Property(x => x.Id).HasMaxLength(128); model.Entity<DriveUser>().Property(x => x.SamlSubject).HasMaxLength(1024); }
    }
}
