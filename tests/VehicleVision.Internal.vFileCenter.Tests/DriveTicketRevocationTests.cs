// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;
namespace VehicleVision.Internal.vFileCenter.Tests;
public sealed class DriveTicketRevocationTests
{
    [Fact]
    public async Task DelayedRenewCannotResurrectLogoutEvenWithStaleCacheBytesAndFeatureTurnedOff()
    { await using var f = new DriveTestFixture(); var cache = new ControlledCache(); await Race(f, cache, cache); }
    [RedisFact]
    public async Task TwoRedisInstancesUseTheSameAuthoritativeDatabaseJournal()
    {
        await using var f = new DriveTestFixture(); var options = Options.Create(new RedisCacheOptions { Configuration = Environment.GetEnvironmentVariable("FILECENTER_TEST_REDIS_CONFIGURATION"), InstanceName = "PasskeyRevocationTest:" + Guid.NewGuid().ToString("N") + ":" });
        using var first = new RedisCache(options); using var second = new RedisCache(options);
        await Race(f, new ControlledCache(first), new ControlledCache(second));
    }
    [SqlServerFact]
    public async Task SqlServerJournalSerializesDuplicateLogoutAndRejectsDelayedCacheWrites()
    {
        await using var f = new DriveTestFixture(); var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("FILECENTER_TEST_SQLSERVER_CONNECTION")) { InitialCatalog = "FileCenterTicketRevocation_" + Guid.NewGuid().ToString("N") };
        var options = new DbContextOptionsBuilder<DriveDbContext>().UseSqlServer(connection.ConnectionString).Options;
        await using var db = new DriveDbContext(options);
        try { await db.Database.EnsureCreatedAsync(); var cache = new ControlledCache(); await Race(f, cache, cache, options); }
        finally { if(!connection.InitialCatalog.StartsWith("FileCenterTicketRevocation_", StringComparison.Ordinal)) throw new InvalidOperationException(); await db.Database.EnsureDeletedAsync(); }
    }    private static async Task Race(DriveTestFixture f, ControlledCache firstCache, ControlledCache secondCache, DbContextOptions<DriveDbContext>? options = null)
    {
        var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(f.Root, "ticket-keys"))); var factory = new TestDbFactory(options ?? f.Options);
        var first = new DriveTicketStore(firstCache, protection, factory, new() { Enabled = true });
        var second = new DriveTicketStore(secondCache, protection, factory, new() { Enabled = true });
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "synthetic-user")], "test")), new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) }, "test");
        var key = await first.StoreAsync(ticket); var raw = await firstCache.GetAsync("AuthenticationTicket:" + key); Assert.NotNull(raw);
        try
        {
            firstCache.PauseNextSet = true; var renewal = first.RenewAsync(key, ticket);
            await firstCache.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await second.RemoveAsync(key); // logout COMPLETES before the old cache Set is allowed to run
            firstCache.Release.TrySetResult(); await renewal.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(await second.RetrieveAsync(key));
            // Model an old unconditional cache writer or a failed cache removal: bytes alone cannot authorize.
            await firstCache.SetAsync("AuthenticationTicket:" + key, raw!, new() { AbsoluteExpiration = DateTimeOffset.UtcNow.AddHours(8) });
            Assert.NotNull(await secondCache.GetAsync("AuthenticationTicket:" + key)); Assert.Null(await first.RetrieveAsync(key));
            var disabled = new DriveTicketStore(secondCache, protection, factory, new() { Enabled = false });
            Assert.Null(await disabled.RetrieveAsync(key)); await disabled.RenewAsync(key, ticket); Assert.Null(await disabled.RetrieveAsync(key));
            await Task.WhenAll(first.RemoveAsync(key), second.RemoveAsync(key)); await using var stored = new DriveDbContext(options ?? f.Options); Assert.Single(await stored.TicketRevocations.AsNoTracking().ToListAsync());
        }
        finally { firstCache.Release.TrySetResult(); await firstCache.RemoveAsync("AuthenticationTicket:" + key); }
    }
    [Fact]
    public async Task JournalReadOrInsertFailureNeverFallsBackToCacheOrReportsLogoutSuccess()
    {
        await using var f = new DriveTestFixture(); var cache = new ControlledCache(); var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(f.Root, "ticket-keys")));
        var valid = new DriveTicketStore(cache, protection, new TestDbFactory(f.Options), new() { Enabled = true });
        var key = await valid.StoreAsync(new(new ClaimsPrincipal(new ClaimsIdentity([], "test")), new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(1) }, "test"));
        var unavailable = new DriveTicketStore(cache, protection, new UnavailableFactory(), new() { Enabled = true });
        await Assert.ThrowsAsync<InvalidOperationException>(() => unavailable.RetrieveAsync(key));
        await Assert.ThrowsAsync<InvalidOperationException>(() => unavailable.RemoveAsync(key));
        Assert.NotNull(await cache.GetAsync("AuthenticationTicket:" + key)); Assert.NotNull(await valid.RetrieveAsync(key));
        var disabledUnavailable = new DriveTicketStore(cache, protection, new UnavailableFactory(), new() { Enabled = false });
        await Assert.ThrowsAsync<InvalidOperationException>(() => disabledUnavailable.RetrieveAsync(key));
    }
    [Fact]
    public async Task LegacyStoreObservesSchemaInstalledByAnotherInstanceAndNeverForgetsKnownJournal()
    {
        await using var f = new DriveTestFixture();
        await f.Db.Database.ExecuteSqlRawAsync("DROP TABLE TicketRevocations");
        var cache = new ControlledCache(); var protection = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(f.Root, "ticket-keys"))); var factory = new TestDbFactory(f.Options);
        var legacy = new DriveTicketStore(cache, protection, factory, new() { Enabled = false });
        var key = await legacy.StoreAsync(new(new ClaimsPrincipal(new ClaimsIdentity([], "test")), new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(1) }, "test"));
        var payload = await cache.GetAsync("AuthenticationTicket:" + key); Assert.NotNull(await legacy.RetrieveAsync(key));
        // Apply only synthetic schema; case-insensitive SQLite identifiers remain supported.
        await f.Db.Database.ExecuteSqlRawAsync("CREATE TABLE ticketrevocations (Id TEXT NOT NULL PRIMARY KEY, RevokedUtc TEXT NOT NULL)");
        var other = new DriveTicketStore(cache, protection, factory, new() { Enabled = true }); await other.RemoveAsync(key);
        await cache.SetAsync("AuthenticationTicket:" + key, payload!, new() { AbsoluteExpiration = DateTimeOffset.UtcNow.AddMinutes(1) });
        Assert.Null(await legacy.RetrieveAsync(key));
        await f.Db.Database.ExecuteSqlRawAsync("DROP TABLE ticketrevocations");
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => legacy.RetrieveAsync(key));
    }
    private sealed class UnavailableFactory : IDbContextFactory<DriveDbContext> { public DriveDbContext CreateDbContext() => throw new InvalidOperationException("Synthetic database outage."); }
    private sealed class ControlledCache(IDistributedCache? backing = null) : IDistributedCache
    {
        private readonly ConcurrentDictionary<string, byte[]> data = new();
        public bool PauseNextSet { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public byte[]? Get(string key) => backing?.Get(key) ?? data.GetValueOrDefault(key);
        public Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken = default) => backing is not null ? backing.GetAsync(key, cancellationToken) : Task.FromResult(Get(key));
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { if(backing is not null) backing.Set(key, value, options); else data[key] = value.ToArray(); }
        public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken cancellationToken = default) { if(PauseNextSet) { PauseNextSet = false; Entered.TrySetResult(); await Release.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken); } if(backing is not null) await backing.SetAsync(key, value, options, cancellationToken); else Set(key, value, options); }
        public void Remove(string key) { if(backing is not null) backing.Remove(key); else data.TryRemove(key, out _); }
        public Task RemoveAsync(string key, CancellationToken cancellationToken = default) { Remove(key); return Task.CompletedTask; }
        public void Refresh(string key) => backing?.Refresh(key);
        public Task RefreshAsync(string key, CancellationToken cancellationToken = default) => backing?.RefreshAsync(key, cancellationToken) ?? Task.CompletedTask;
    }
}
