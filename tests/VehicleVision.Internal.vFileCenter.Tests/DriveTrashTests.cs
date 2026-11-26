// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveTrashTests
{
    [Fact]
    public async Task SelectedAndEmptyTrashRemoveOnlyTrashedItemsAndTheirDescendants()
    {
        await using var fixture = new DriveTestFixture();
        var owner = await fixture.User("owner");
        var site = await fixture.Site(owner);
        var other = await fixture.Site(owner);
        var folder = await fixture.Storage.CreateFolderAsync(site, null, "folder", owner.Id, default);
        var nested = await UploadAsync(fixture, site, folder.Id, owner.Id, "nested.txt");
        var remaining = await UploadAsync(fixture, site, null, owner.Id, "remaining.txt");
        var active = await UploadAsync(fixture, site, null, owner.Id, "active.txt");
        var elsewhere = await UploadAsync(fixture, other, null, owner.Id, "elsewhere.txt");
        var trash = CreateTrash(fixture, TimeProvider.System);
        await trash.RecordTrashedAsync(new[] { folder, remaining, elsewhere }, default);
        await fixture.Db.SaveChangesAsync();

        Assert.Null(await trash.PurgeAsync(site.Id, new[] { active.Id }, default));
        Assert.Null(await trash.PurgeAsync(site.Id, new[] { folder.Id, elsewhere.Id }, default));
        var selected = Assert.IsType<DriveTrashResult>(await trash.PurgeAsync(site.Id, new[] { folder.Id }, default));
        Assert.Equal(2, selected.RemovedItems);
        Assert.False(selected.ObjectsPending);
        Assert.False(File.Exists(fixture.Storage.ObjectPath(nested.Id)));
        Assert.False(await fixture.Db.Nodes.AnyAsync(node => node.Id == folder.Id || node.Id == nested.Id));
        Assert.True(File.Exists(fixture.Storage.ObjectPath(remaining.Id)));

        var emptied = Assert.IsType<DriveTrashResult>(await trash.PurgeAsync(site.Id, null, default));
        Assert.Equal(1, emptied.RemovedItems);
        Assert.False(File.Exists(fixture.Storage.ObjectPath(remaining.Id)));
        Assert.True(File.Exists(fixture.Storage.ObjectPath(active.Id)));
        Assert.True(File.Exists(fixture.Storage.ObjectPath(elsewhere.Id)));
        Assert.True(await fixture.Db.Nodes.AnyAsync(node => node.Id == active.Id && !node.IsDeleted));
    }

    [Fact]
    public async Task RetentionUsesTimeInTrashAndGivesOlderRowsAFullGracePeriod()
    {
        await using var fixture = new DriveTestFixture();
        var owner = await fixture.User("owner");
        var site = await fixture.Site(owner);
        var clock = new TestClock(new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var trash = CreateTrash(fixture, clock);
        var expired = await UploadAsync(fixture, site, null, owner.Id, "expired.txt");
        var fresh = await UploadAsync(fixture, site, null, owner.Id, "fresh.txt");
        var legacy = await UploadAsync(fixture, site, null, owner.Id, "legacy.txt");
        await trash.RecordTrashedAsync(new[] { expired }, default);
        legacy.IsDeleted = true;
        legacy.ModifiedUtc = clock.Now.UtcDateTime.AddYears(-1);
        await fixture.Db.SaveChangesAsync();
        var recorded = await trash.GetDatesAsync(new[] { expired, legacy }, default);
        Assert.Equal(clock.Now.UtcDateTime, recorded[expired.Id].TrashedUtc);
        Assert.Equal(clock.Now.UtcDateTime.AddDays(30), recorded[expired.Id].ScheduledPurgeUtc);
        Assert.False(recorded.ContainsKey(legacy.Id));
        var disabled = new DriveTrash(fixture.Db, new LocalDriveObjectStore(fixture.Paths), new(0), clock, NullLogger<DriveTrash>.Instance);
        Assert.Null((await disabled.GetDatesAsync(new[] { expired }, default))[expired.Id].ScheduledPurgeUtc);

        clock.Now = clock.Now.AddDays(30);
        await trash.RecordTrashedAsync(new[] { fresh }, default);
        await fixture.Db.SaveChangesAsync();
        await trash.PurgeExpiredAsync(default);
        await trash.DeletePendingObjectsAsync(default);

        Assert.False(File.Exists(fixture.Storage.ObjectPath(expired.Id)));
        Assert.True(File.Exists(fixture.Storage.ObjectPath(fresh.Id)));
        Assert.True(File.Exists(fixture.Storage.ObjectPath(legacy.Id)));
        var migrated = await trash.GetDatesAsync(new[] { legacy }, default);
        Assert.Equal(clock.Now.UtcDateTime, migrated[legacy.Id].TrashedUtc);
        Assert.Equal(clock.Now.UtcDateTime.AddDays(30), migrated[legacy.Id].ScheduledPurgeUtc);

        clock.Now = clock.Now.AddDays(30);
        await trash.PurgeExpiredAsync(default);
        await trash.DeletePendingObjectsAsync(default);
        Assert.Empty(await fixture.Db.Nodes.ToListAsync());
        Assert.False(File.Exists(fixture.Storage.ObjectPath(legacy.Id)));
    }

    [Fact]
    public async Task AnObjectStoreFailureRemainsRetryableAfterTheDatabaseCommit()
    {
        await using var fixture = new DriveTestFixture();
        var owner = await fixture.User("owner");
        var site = await fixture.Site(owner);
        var file = await UploadAsync(fixture, site, null, owner.Id, "queued.txt");
        var store = new RetryableObjectStore(new LocalDriveObjectStore(fixture.Paths));
        var trash = CreateTrash(fixture, TimeProvider.System, store);
        await trash.RecordTrashedAsync(new[] { file }, default);
        await fixture.Db.SaveChangesAsync();
        var result = Assert.IsType<DriveTrashResult>(await trash.PurgeAsync(site.Id, new[] { file.Id }, default));
        Assert.True(result.ObjectsPending);
        Assert.False(await fixture.Db.Nodes.AnyAsync(node => node.Id == file.Id));
        Assert.True(File.Exists(fixture.Storage.ObjectPath(file.Id)));
        Assert.Single(await fixture.Db.Configuration.ToListAsync());

        store.FailDeletes = false;
        await using var retryDb = new DriveDbContext(fixture.Options);
        var worker = new DriveTrash(retryDb, store, new(30), TimeProvider.System, NullLogger<DriveTrash>.Instance);
        await worker.DeletePendingObjectsAsync(default);
        Assert.False(File.Exists(fixture.Storage.ObjectPath(file.Id)));
        Assert.Empty(await retryDb.Configuration.ToListAsync());
    }

    private static DriveTrash CreateTrash(DriveTestFixture fixture, TimeProvider time, IDriveObjectStore? store = null) =>
        new(fixture.Db, store ?? new LocalDriveObjectStore(fixture.Paths), new(30), time, NullLogger<DriveTrash>.Instance);

    private static async Task<DriveNode> UploadAsync(DriveTestFixture fixture, DriveSite site, Guid? parentId, string userId, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        await using var stream = new MemoryStream(bytes);
        await fixture.Storage.UploadAsync(site, parentId, new[] { new FormFile(stream, 0, bytes.Length, "files", name) }, userId, 1024, 1, default);
        return await fixture.Db.Nodes.SingleAsync(node => node.SiteId == site.Id && node.Name == name);
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RetryableObjectStore(IDriveObjectStore inner) : IDriveObjectStore
    {
        public bool FailDeletes { get; set; } = true;
        public Task SaveAsync(Guid id, Stream source, CancellationToken cancel) => inner.SaveAsync(id, source, cancel);
        public Task<Stream> OpenReadAsync(Guid id, CancellationToken cancel) => inner.OpenReadAsync(id, cancel);
        public Task DeleteAsync(Guid id, CancellationToken cancel) =>
            FailDeletes ? Task.FromException(new IOException("Synthetic object deletion failure.")) : inner.DeleteAsync(id, cancel);
    }
}
