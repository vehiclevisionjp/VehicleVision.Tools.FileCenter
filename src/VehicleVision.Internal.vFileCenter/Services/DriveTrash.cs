// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DriveTrashSettings(int RetentionDays)
{
    public static DriveTrashSettings Load()
    {
        var value = Environment.GetEnvironmentVariable("FILECENTER_TRASH_RETENTION_DAYS");
        if (string.IsNullOrWhiteSpace(value)) return new(30);
        if (int.TryParse(value, out var days) && days is >= 0 and <= 3650) return new(days);
        throw new InvalidOperationException("FILECENTER_TRASH_RETENTION_DAYS must be between 0 and 3650.");
    }
}

public sealed record DriveTrashResult(int RemovedItems, bool ObjectsPending);
public sealed record DriveTrashDates(DateTime TrashedUtc, DateTime? ScheduledPurgeUtc);

public sealed class DriveTrash(DriveDbContext db, IDriveObjectStore objects, DriveTrashSettings settings, TimeProvider time, ILogger<DriveTrash> logger)
{
    private const string TrashTimePrefix = "drive-trash-time:";
    private const string ObjectDeletePrefix = "drive-trash-object:";
    private const int ImmediateObjectLimit = 20;
    private const int BackgroundObjectLimit = 100;
    public int RetentionDays => settings.RetentionDays;

    private static string TimeKey(Guid id) => TrashTimePrefix + id.ToString("N");
    private static string ObjectKey(Guid id) => ObjectDeletePrefix + id.ToString("N");

    // These entries use the existing configuration table so an existing SQLite or SQL Server database needs no DDL.
    public async Task RecordTrashedAsync(IReadOnlyList<DriveNode> nodes, CancellationToken cancel)
    {
        var stamps = await LoadTrashTimesAsync(nodes, cancel);
        var timestamp = JsonSerializer.Serialize(time.GetUtcNow().UtcDateTime);
        foreach (var node in nodes)
        {
            node.IsDeleted = true;
            var key = TimeKey(node.Id);
            if (stamps.TryGetValue(key, out var stamp)) stamp.ValueJson = timestamp;
            else db.Configuration.Add(new DriveConfiguration { Id = key, ValueJson = timestamp });
        }
    }

    public Task ClearTrashTimeAsync(Guid id, CancellationToken cancel)
    {
        var key = TimeKey(id);
        return db.Configuration.Where(x => x.Id == key).ExecuteDeleteAsync(cancel);
    }

    public async Task<IReadOnlyDictionary<Guid, DriveTrashDates>> GetDatesAsync(IReadOnlyList<DriveNode> nodes, CancellationToken cancel)
    {
        var stamps = await LoadTrashTimesAsync(nodes, cancel);
        var dates = new Dictionary<Guid, DriveTrashDates>();
        foreach (var node in nodes)
        {
            if (!stamps.TryGetValue(TimeKey(node.Id), out var stamp)) continue;
            var trashedUtc = JsonSerializer.Deserialize<DateTime>(stamp.ValueJson);
            dates.Add(node.Id, new(trashedUtc, RetentionDays > 0 ? trashedUtc.AddDays(RetentionDays) : null));
        }
        return dates;
    }

    public async Task<DriveTrashResult?> PurgeAsync(Guid siteId, Guid[]? ids, CancellationToken cancel)
    {
        var removed = await RemoveNodesAsync(siteId, ids, null, cancel);
        if (removed is null) return null;

        var immediate = removed.Value.Objects.Take(ImmediateObjectLimit).Select(ObjectKey).ToArray();
        var deleted = await DeleteObjectsAsync(immediate, cancel);
        return new(removed.Value.Items, deleted != removed.Value.Objects.Length);
    }

    public async Task PurgeExpiredAsync(CancellationToken cancel)
    {
        if (RetentionDays == 0) return;
        var now = time.GetUtcNow().UtcDateTime;
        var siteIds = await db.Nodes.AsNoTracking()
            .Where(node => node.IsDeleted && db.Sites.Any(site => site.Id == node.SiteId && !site.IsDeleted))
            .Select(node => node.SiteId).Distinct().ToListAsync(cancel);
        foreach (var siteId in siteIds)
        {
            try { await RemoveNodesAsync(siteId, null, now, cancel); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Expired trash cleanup failed ({ErrorType}).", ex.GetType().Name);
            }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    public async Task DeletePendingObjectsAsync(CancellationToken cancel)
    {
        var keys = await db.Configuration.AsNoTracking().Where(x => x.Id.StartsWith(ObjectDeletePrefix))
            .OrderBy(x => x.ValueJson).ThenBy(x => x.Id).Take(BackgroundObjectLimit).Select(x => x.Id).ToListAsync(cancel);
        await DeleteObjectsAsync(keys, cancel);
    }

    private async Task<Dictionary<string, DriveConfiguration>> LoadTrashTimesAsync(IEnumerable<DriveNode> nodes, CancellationToken cancel)
    {
        var entries = new Dictionary<string, DriveConfiguration>(StringComparer.Ordinal);
        foreach (var keys in nodes.Select(node => TimeKey(node.Id)).Chunk(500))
        {
            var rows = await db.Configuration.Where(x => keys.Contains(x.Id)).ToListAsync(cancel);
            foreach (var row in rows) entries.Add(row.Id, row);
        }
        return entries;
    }

    private async Task<(int Items, Guid[] Objects)?> RemoveNodesAsync(Guid siteId, Guid[]? ids, DateTime? nowUtc, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancel);
        if (!await db.Sites.AnyAsync(site => site.Id == siteId && !site.IsDeleted, cancel)) return null;
        var nodes = await db.Nodes.Where(node => node.SiteId == siteId).ToListAsync(cancel);
        var trashed = nodes.Where(node => node.IsDeleted).ToList();
        var roots = ids is null ? trashed : trashed.Where(node => ids.Contains(node.Id)).ToList();
        if (ids is not null && roots.Count != ids.Length) return null;

        var stamps = await LoadTrashTimesAsync(trashed, cancel);
        if (nowUtc is DateTime now)
        {
            var cutoff = now.AddDays(-RetentionDays);
            roots = new List<DriveNode>();
            foreach (var node in trashed)
            {
                var key = TimeKey(node.Id);
                if (!stamps.TryGetValue(key, out var stamp))
                {
                    // Older rows have no reliable deletion date. Give them the full retention period.
                    stamp = new DriveConfiguration { Id = key, ValueJson = JsonSerializer.Serialize(now) };
                    db.Configuration.Add(stamp);
                    stamps.Add(key, stamp);
                }
                else if (JsonSerializer.Deserialize<DateTime>(stamp.ValueJson) <= cutoff) roots.Add(node);
            }
        }

        var children = nodes.ToLookup(node => node.ParentId);
        var pending = new Queue<DriveNode>(roots);
        var selectedIds = new HashSet<Guid>();
        var selected = new List<DriveNode>();
        while (pending.TryDequeue(out var node))
        {
            if (!selectedIds.Add(node.Id)) continue;
            selected.Add(node);
            foreach (var child in children[node.Id]) pending.Enqueue(child);
        }

        var objectIds = selected.Where(node => !node.IsFolder).Select(node => node.Id).ToArray();
        var queuedAt = JsonSerializer.Serialize(time.GetUtcNow().UtcDateTime);
        foreach (var id in objectIds)
            db.Configuration.Add(new DriveConfiguration { Id = ObjectKey(id), ValueJson = queuedAt });
        foreach (var node in selected)
            if (stamps.TryGetValue(TimeKey(node.Id), out var stamp)) db.Configuration.Remove(stamp);

        // Persist the object-deletion queue with the database removal. A failed Blob request stays retryable.
        db.Nodes.RemoveRange(selected);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return (selected.Count, objectIds);
    }

    private async Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken cancel)
    {
        int deleted = 0;
        foreach (var key in keys)
        {
            if (!Guid.TryParseExact(key[ObjectDeletePrefix.Length..], "N", out var id)) continue;
            try
            {
                await objects.DeleteAsync(id, cancel);
                await db.Configuration.Where(x => x.Id == key).ExecuteDeleteAsync(cancel);
                deleted++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Permanently deleted trash has a pending object cleanup ({ErrorType}).", ex.GetType().Name);
            }
        }
        return deleted;
    }
}
