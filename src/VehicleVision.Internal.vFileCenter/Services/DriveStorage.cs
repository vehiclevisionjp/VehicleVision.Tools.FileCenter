// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DrivePaths(string Root, string? SharedObjectDirectory = null)
{
    public string ObjectDirectory => string.IsNullOrWhiteSpace(SharedObjectDirectory) ? Path.Combine(Root, "PrivateFiles") : Path.GetFullPath(SharedObjectDirectory);
    public string TemporaryDirectory => Path.Combine(Root, "PrivateTemp");
    public string IdentityDirectory => Path.Combine(Root, "Config", "Identity");
    public string DatabaseFile => Path.Combine(Root, "Drive.db");
}

public sealed class DriveStorage(DriveDbContext db, DriveAccess access, DrivePaths paths, IDriveObjectStore? objectStore = null)
{
    private readonly IDriveObjectStore objects = objectStore ?? new LocalDriveObjectStore(paths);
    public Task<Stream> OpenReadAsync(Guid id, CancellationToken cancel = default) => objects.OpenReadAsync(id, cancel);
    public string ObjectPath(Guid id) => Path.Combine(paths.ObjectDirectory, id.ToString("N"));

    public async Task CheckParentAsync(Guid siteId, Guid? parentId, CancellationToken cancel)
    {
        if (parentId == null) return;
        var parent = await db.Nodes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == parentId && x.SiteId == siteId, cancel);
        if (parent == null || !parent.IsFolder || !await access.IsReachableAsync(parent, cancel))
            throw new ArgumentException("保存先のフォルダが存在しません。");
    }

    public async Task<DriveNode> CreateFolderAsync(DriveSite site, Guid? parentId, string name, string userId, CancellationToken cancel)
    {
        if (!site.AllowFolderCreation) throw new InvalidOperationException("このサイトではフォルダを作成できません。");
        await CheckParentAsync(site.Id, parentId, cancel);
        var folder = new DriveNode { SiteId = site.Id, ParentId = parentId, Name = DriveNames.Validate(name), IsFolder = true, UploaderId = userId };
        db.Nodes.Add(folder);
        await db.SaveChangesAsync(cancel);
        return folder;
    }

    public async Task UploadAsync(DriveSite site, Guid? parentId, IReadOnlyCollection<IFormFile> files, string userId, long byteLimit, int fileLimit, CancellationToken cancel)
    {
        await CheckParentAsync(site.Id, parentId, cancel);
        if (files.Count == 0 || files.Count > fileLimit || files.Any(x => x.Length < 0) || files.Aggregate(0m, (sum, x) => sum + x.Length) > byteLimit)
            throw new ArgumentException("ファイル数または合計サイズがアップロード上限を超えています。");
        var created = new List<Guid>();
        var pending = new List<DriveNode>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        try
        {
            long total = 0;
            foreach (var file in files)
            {
                var name = DriveNames.Validate(file.FileName.Replace('\\', '/').Split('/').Last());
                var node = new DriveNode { SiteId = site.Id, ParentId = parentId, Name = name, UploaderId = userId };
                await using (var input = file.OpenReadStream())
                {
                    ArgumentException? limitFailure = null;
                    using var counted = new DriveUploadReadStream(input, count =>
                    {
                        total = checked(total + count);
                        if (total > byteLimit) throw limitFailure = new ArgumentException("アップロードの合計サイズが上限を超えています。");
                    });
                    try { await objects.SaveAsync(node.Id, counted, cancel); }
                    catch (Exception) when (limitFailure != null) { throw limitFailure; }
                    created.Add(node.Id);
                    node.Length = counted.BytesRead;
                }
                pending.Add(node);
                db.Nodes.Add(node);
            }
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
        }
        catch
        {
            foreach (var id in created) await objects.DeleteAsync(id, CancellationToken.None);
            foreach (var node in pending) db.Entry(node).State = EntityState.Detached;
            throw;
        }
    }

    public async Task MoveAsync(DriveSite site, IReadOnlyCollection<DriveNode> nodes, Guid? parentId, CancellationToken cancel)
    {
        await CheckParentAsync(site.Id, parentId, cancel);
        foreach (var node in nodes)
        {
            if (node.SiteId != site.Id) throw new ArgumentException("別のサイトへは移動できません。");
            var ancestorId = parentId;
            var seen = new HashSet<Guid>();
            while (ancestorId != null)
            {
                if (ancestorId == node.Id || !seen.Add(ancestorId.Value)) throw new ArgumentException("自分自身や配下のフォルダへは移動できません。");
                ancestorId = await db.Nodes.Where(x => x.Id == ancestorId && x.SiteId == site.Id).Select(x => x.ParentId).SingleAsync(cancel);
            }
        }
        foreach (var node in nodes) { node.ParentId = parentId; node.ModifiedUtc = DateTime.UtcNow; }
        await db.SaveChangesAsync(cancel);
    }

    public async Task<FileStream> BuildZipAsync(Guid siteId, IReadOnlyCollection<DriveNode> selected, CancellationToken cancel)
    {
        var all = await db.Nodes.AsNoTracking().Where(x => x.SiteId == siteId && !x.IsDeleted).ToListAsync(cancel);
        var byId = all.ToDictionary(x => x.Id);
        if (selected.Any(x => x.SiteId != siteId || x.IsDeleted || !byId.ContainsKey(x.Id))) throw new ArgumentException("ダウンロード対象を確認してください。");
        var selectedIds = selected.Select(x => x.Id).ToHashSet();
        var roots = selected.Where(node => {
            var parentId = node.ParentId;
            var seen = new HashSet<Guid>();
            while (parentId != null && seen.Add(parentId.Value))
            {
                if (selectedIds.Contains(parentId.Value)) return false;
                parentId = byId.TryGetValue(parentId.Value, out var parent) ? parent.ParentId : null;
            }
            return true;
        }).OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Id).ToList();
        var children = all.Where(x => x.ParentId != null).ToLookup(x => x.ParentId!.Value);
        Directory.CreateDirectory(paths.TemporaryDirectory);
        var stream = new FileStream(Path.Combine(paths.TemporaryDirectory, Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                var queue = new Queue<(DriveNode Node, string Path)>();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var node in roots) queue.Enqueue((node, DriveNames.AllocateZipName(node.Name, node.IsFolder, names)));
                var visited = new HashSet<Guid>();
                while (queue.Count != 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    var (node, path) = queue.Dequeue();
                    if (!visited.Add(node.Id)) continue;
                    if (node.IsFolder)
                    {
                        archive.CreateEntry(path + "/");
                        var childNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var child in children[node.Id].OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Id))
                            queue.Enqueue((child, path + "/" + DriveNames.AllocateZipName(child.Name, child.IsFolder, childNames)));
                    }
                    else
                    {
                        var entry = archive.CreateEntry(path, CompressionLevel.Fastest);
                        await using var target = entry.Open();
                        await using var source = await objects.OpenReadAsync(node.Id, cancel);
                        await source.CopyToAsync(target, cancel);
                    }
                }
            }
            stream.Position = 0;
            return stream;
        }
        catch { await stream.DisposeAsync(); throw; }
    }
}
