// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.FileProviders;
using VehicleVision.Internal.Cores.Basic;

namespace VehicleVision.Internal.vFileCenter.Services;

// Adapts the legacy guest area's filesystem operations to private block blobs.
// Directories are zero-length markers; display paths remain relative to the legacy root.
public sealed class AzureBlobFileSystem : FileSystem
{
    private readonly AzureFileStorage storage;
    private readonly string root;
    private readonly string prefix;
    private readonly string temporary;

    public AzureBlobFileSystem(AzureFileStorage storage, string root, string temporary)
        : base(new FileSystemParams(LocalFileSystem.Local.PathParser))
    {
        this.storage = storage;
        this.root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        this.temporary = temporary;
        prefix = storage.Prefix + "legacy/";
    }

    private string Key(string path, bool directory = false)
    {
        string relative = Path.GetRelativePath(root, Path.GetFullPath(path));
        if (Path.IsPathFullyQualified(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The path is outside the legacy storage root.");
        string key = prefix + (relative == "." ? "" : relative.Replace('\\', '/'));
        return directory && !key.EndsWith('/') ? key + "/" : key;
    }
    private BlobClient Blob(string path, bool directory = false) => storage.Container.GetBlobClient(Key(path, directory));
    protected override Task<string> NormalizePathImplAsync(string path, CancellationToken cancel = default)
    {
        string full = Path.GetFullPath(path); _ = Key(full); return Task.FromResult(full);
    }
    private async Task RejectCaseOnlyCollision(string key, CancellationToken cancel)
    {
        if (!OperatingSystem.IsWindows()) return;
        key = key.TrimEnd('/');
        int separator = key.LastIndexOf('/');
        string parent = key[..(separator + 1)], requested = key[(separator + 1)..];
        await foreach (var item in storage.Container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix: parent, cancellationToken: cancel))
        {
            string actual = item.Name[parent.Length..].Split('/')[0];
            if (actual.Equals(requested, StringComparison.OrdinalIgnoreCase) && !actual.Equals(requested, StringComparison.Ordinal))
                throw new IOException("Use the existing name casing or choose a distinct file or folder name.");
        }
    }
    protected override async Task<FileObject> CreateFileImplAsync(FileParameters option, CancellationToken cancel = default)
    {
        if (option.Access.HasFlag(FileAccess.Write) && option.Flags.HasFlag(FileFlags.AutoCreateDirectory))
            await CreateDirectoryImplAsync(Path.GetDirectoryName(option.Path)!, cancel: cancel);
        if (option.Access.HasFlag(FileAccess.Write))
        {
            if (!await IsDirectoryExistsImplAsync(Path.GetDirectoryName(option.Path)!, cancel)) throw new DirectoryNotFoundException(option.Path);
            if (!(await Blob(option.Path).ExistsAsync(cancel)).Value) await RejectCaseOnlyCollision(Key(option.Path), cancel);
        }
        return await AzureBlobFileObject.OpenAsync(this, Blob(option.Path), option, temporary, cancel);
    }
    private static bool IsDirectory(BlobProperties value) => value.Metadata.TryGetValue("filecenter_directory", out var flag) && flag == "true";
    protected override async Task<bool> IsFileExistsImplAsync(string path, CancellationToken cancel = default)
    {
        try { return !IsDirectory((await Blob(path).GetPropertiesAsync(cancellationToken: cancel)).Value); }
        catch (RequestFailedException ex) when (ex.Status == 404) { return false; }
    }
    protected override async Task<bool> IsDirectoryExistsImplAsync(string path, CancellationToken cancel = default)
    {
        string key = Key(path, true);
        if (key == prefix) return true;
        try
        {
            var value = (await Blob(path, true).GetPropertiesAsync(cancellationToken: cancel)).Value;
            if (IsDirectory(value)) return true;
            return false;
        }
        catch (RequestFailedException ex) when (ex.Status == 404) { }
        await foreach (var page in storage.Container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix: key, cancellationToken: cancel).AsPages(pageSizeHint: 1))
            return page.Values.Count != 0;
        return false;
    }
    protected override async Task CreateDirectoryImplAsync(string path, FileFlags flags = FileFlags.None, CancellationToken cancel = default)
    {
        string key = Key(path, true);
        var parts = key[prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        string current = prefix;
        foreach (var segment in new[] { "" }.Concat(parts))
        {
            if (segment.Length > 0) current += segment + "/";
            try
            {
                if (segment.Length > 0 && !(await storage.Container.GetBlobClient(current).ExistsAsync(cancel)).Value)
                    await RejectCaseOnlyCollision(current, cancel);
                await storage.Container.GetBlobClient(current).UploadAsync(new MemoryStream(Array.Empty<byte>()),
                    new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }, Metadata = new Dictionary<string, string> { ["filecenter_directory"] = "true" } }, cancel);
            }
            catch (RequestFailedException ex) when (ex.Status is 409 or 412)
            {
                if (!IsDirectory((await storage.Container.GetBlobClient(current).GetPropertiesAsync(cancellationToken: cancel)).Value))
                    throw new IOException("A file already occupies this directory path.");
            }
        }
    }
    protected override async Task DeleteFileImplAsync(string path, FileFlags flags = FileFlags.None, CancellationToken cancel = default)
        => await Blob(path).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancel);
    protected override async Task DeleteDirectoryImplAsync(string path, bool recursive, CancellationToken cancel = default)
    {
        string key = Key(path, true);
        // Never permit recursive deletion of the root namespace.
        if (key == prefix) throw new IOException("The legacy storage root cannot be deleted.");
        var names = new List<string>();
        await foreach (var blob in storage.Container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix: key, cancellationToken: cancel)) names.Add(blob.Name);
        if (!recursive && names.Count != 0) throw new IOException("The directory is not empty.");
        foreach (string name in names) await storage.Container.GetBlobClient(name).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancel);
        await Blob(path, true).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancel);
    }

    private static DateTimeOffset Time(IDictionary<string, string> metadata, string key, DateTimeOffset fallback)
        => metadata.TryGetValue(key, out var text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result) ? result : fallback;
    private static FileMetadata Metadata(BlobProperties value, bool directory)
        => new(isDirectory: directory, attributes: directory ? FileAttributes.Directory : FileAttributes.Normal,
            creationTime: Time(value.Metadata, "created", value.CreatedOn),
            lastWriteTime: Time(value.Metadata, "modified", value.LastModified),
            lastAccessTime: Time(value.Metadata, "accessed", value.LastModified), size: directory ? 0 : value.ContentLength);
    private async Task<FileMetadata> ReadMetadata(string path, bool directory, CancellationToken cancel)
    {
        try
        {
            var value = (await Blob(path, directory).GetPropertiesAsync(cancellationToken: cancel)).Value;
            if (IsDirectory(value) != directory)
            {
                if (directory) throw new DirectoryNotFoundException(path);
                throw new FileNotFoundException("The path is a directory.", path);
            }
            return Metadata(value, directory);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            if (directory && await IsDirectoryExistsImplAsync(path, cancel)) return new FileMetadata(isDirectory: true, attributes: FileAttributes.Directory, creationTime: DateTimeOffset.UnixEpoch, lastWriteTime: DateTimeOffset.UnixEpoch, lastAccessTime: DateTimeOffset.UnixEpoch);
            if (directory) throw new DirectoryNotFoundException(path);
            throw new FileNotFoundException("Blob file was not found.", path);
        }
    }
    protected override Task<FileMetadata> GetFileMetadataImplAsync(string path, FileMetadataGetFlags flags = FileMetadataGetFlags.DefaultAll, CancellationToken cancel = default)
        => ReadMetadata(path, false, cancel);
    protected override Task<FileMetadata> GetDirectoryMetadataImplAsync(string path, FileMetadataGetFlags flags = FileMetadataGetFlags.DefaultAll, CancellationToken cancel = default)
        => ReadMetadata(path, true, cancel);
    private async Task WriteMetadata(string path, bool directory, FileMetadata metadata, CancellationToken cancel)
    {
        if (directory) await CreateDirectoryImplAsync(path, cancel: cancel);
        var blob = Blob(path, directory);
        var current = (await blob.GetPropertiesAsync(cancellationToken: cancel)).Value;
        var values = new Dictionary<string, string>(current.Metadata, StringComparer.OrdinalIgnoreCase);
        if (metadata.CreationTime is { } created) values["created"] = created.ToString("O", CultureInfo.InvariantCulture);
        if (metadata.LastWriteTime is { } modified) values["modified"] = modified.ToString("O", CultureInfo.InvariantCulture);
        if (metadata.LastAccessTime is { } accessed) values["accessed"] = accessed.ToString("O", CultureInfo.InvariantCulture);
        await blob.SetMetadataAsync(values, new BlobRequestConditions { IfMatch = current.ETag }, cancel);
    }
    protected override Task SetFileMetadataImplAsync(string path, FileMetadata metadata, CancellationToken cancel = default) => WriteMetadata(path, false, metadata, cancel);
    protected override Task SetDirectoryMetadataImplAsync(string path, FileMetadata metadata, CancellationToken cancel = default) => WriteMetadata(path, true, metadata, cancel);

    protected override async Task<FileSystemEntity[]> EnumDirectoryImplAsync(string path, EnumDirectoryFlags flags, string wildcard, CancellationToken cancel = default)
    {
        if (!await IsDirectoryExistsImplAsync(path, cancel)) throw new DirectoryNotFoundException(path);
        string key = Key(path, true);
        var entries = new Dictionary<string, FileSystemEntity>(PathParser.PathStringComparer);
        await foreach (var blob in storage.Container.GetBlobsAsync(BlobTraits.Metadata, BlobStates.None, prefix: key, cancellationToken: cancel))
        {
            string relative = blob.Name[key.Length..];
            if (relative.Length == 0) continue;
            int separator = relative.IndexOf('/');
            bool directory = separator >= 0 || (blob.Metadata != null && blob.Metadata.TryGetValue("filecenter_directory", out var directoryFlag) && directoryFlag == "true");
            string name = separator >= 0 ? relative[..separator] : relative;
            if (!PathParser.WildcardMatch(name, wildcard)) continue;
            var metadata = blob.Metadata ?? new Dictionary<string, string>();
            var modified = blob.Properties.LastModified ?? DateTimeOffset.UnixEpoch;
            entries[name] = new FileSystemEntity(Path.Combine(path, name), name, directory ? FileAttributes.Directory : FileAttributes.Normal,
                Time(metadata, "created", modified), Time(metadata, "modified", modified), Time(metadata, "accessed", modified), directory ? 0 : blob.Properties.ContentLength ?? 0, directory ? 0 : blob.Properties.ContentLength ?? 0);
        }
        var result = entries.Values.ToList();
        result.Insert(0, new(path, ".", FileAttributes.Directory, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch));
        if (flags.HasFlag(EnumDirectoryFlags.IncludeParentDirectory) && Key(path, true) != prefix)
            result.Add(new(Path.GetDirectoryName(path)!, "..", FileAttributes.Directory, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch));
        return result.ToArray();
    }

    private static async Task CopyThenDelete(BlobClient source, BlobClient target, CancellationToken cancel)
    {
        var properties = (await source.GetPropertiesAsync(cancellationToken: cancel)).Value;
        await using var stream = await source.OpenReadAsync(new BlobOpenReadOptions(false) { Conditions = new BlobRequestConditions { IfMatch = properties.ETag } }, cancel);
        var metadata = new Dictionary<string, string>(properties.Metadata);
        metadata.TryAdd("created", properties.CreatedOn.ToString("O", CultureInfo.InvariantCulture));
        metadata.TryAdd("modified", properties.LastModified.ToString("O", CultureInfo.InvariantCulture));
        await target.UploadAsync(stream, new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }, Metadata = metadata }, cancel);
        // If another writer changed the source, do not delete their newer content.
        await source.DeleteAsync(DeleteSnapshotsOption.IncludeSnapshots, new BlobRequestConditions { IfMatch = properties.ETag }, cancel);
    }
    protected override Task MoveFileImplAsync(string source, string target, CancellationToken cancel = default) => CopyThenDelete(Blob(source), Blob(target), cancel);
    protected override async Task MoveDirectoryImplAsync(string source, string target, CancellationToken cancel = default)
    {
        string from = Key(source, true), to = Key(target, true);
        if (from == prefix || to.StartsWith(from, StringComparison.Ordinal)) throw new IOException("Invalid directory move.");
        if (await IsDirectoryExistsImplAsync(target, cancel)) throw new IOException("The destination exists.");
        var blobs = new List<string>();
        await foreach (var blob in storage.Container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix: from, cancellationToken: cancel)) blobs.Add(blob.Name);
        foreach (string blob in blobs) await CopyThenDelete(storage.Container.GetBlobClient(blob), storage.Container.GetBlobClient(to + blob[from.Length..]), cancel);
        if ((await Blob(source, true).ExistsAsync(cancel)).Value) await CopyThenDelete(Blob(source, true), Blob(target, true), cancel);
    }
    protected override IFileProvider CreateFileProviderForWatchImpl(string root) => new NullFileProvider();
}

internal sealed class AzureBlobFileObject : FileObject
{
    private readonly BlobClient blob;
    private readonly Stream stream;
    private readonly bool writable;
    private ETag? etag;
    private bool dirty;
    public override string FinalPhysicalPath => FileParams.Path;

    private AzureBlobFileObject(AzureBlobFileSystem fs, BlobClient blob, FileParameters option, Stream stream, ETag? etag, bool dirty) : base(fs, option)
    {
        this.blob = blob; this.stream = stream; this.etag = etag; this.dirty = dirty;
        writable = option.Access.HasFlag(FileAccess.Write);
        InitAndCheckFileSizeAndPosition(option.Mode == FileMode.Append ? stream.Length : 0, stream.Length);
    }
    public static async Task<AzureBlobFileObject> OpenAsync(AzureBlobFileSystem fs, BlobClient blob, FileParameters option, string temporary, CancellationToken cancel)
    {
        BlobProperties? existing = null;
        try { existing = (await blob.GetPropertiesAsync(cancellationToken: cancel)).Value; }
        catch (RequestFailedException ex) when (ex.Status == 404) { }
        if (existing != null && existing.Metadata.TryGetValue("filecenter_directory", out var directoryFlag) && directoryFlag == "true") throw new IOException("The path is a directory.");
        if (existing == null && option.Mode is FileMode.Open or FileMode.Truncate) throw new FileNotFoundException("Blob file was not found.", option.Path);
        if (existing != null && option.Mode == FileMode.CreateNew) throw new IOException("The Blob file exists.");
        if (!option.Access.HasFlag(FileAccess.Write))
        {
            if (existing == null) throw new FileNotFoundException("Blob file was not found.", option.Path);
            var input = await blob.OpenReadAsync(new BlobOpenReadOptions(false) { Conditions = new BlobRequestConditions { IfMatch = existing.ETag } }, cancel);
            return new(fs, blob, option, input, existing.ETag, false);
        }
        Directory.CreateDirectory(temporary);
        var cache = new FileStream(Path.Combine(temporary, Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            bool truncate = option.Mode is FileMode.Create or FileMode.CreateNew or FileMode.Truncate;
            if (existing != null && !truncate)
            {
                await using var input = await blob.OpenReadAsync(new BlobOpenReadOptions(false) { Conditions = new BlobRequestConditions { IfMatch = existing.ETag } }, cancel);
                await input.CopyToAsync(cache, cancel);
            }
            cache.Position = 0;
            return new(fs, blob, option, cache, existing?.ETag, existing == null || truncate);
        }
        catch { await cache.DisposeAsync(); throw; }
    }
    protected override async Task<int> ReadRandomImplAsync(long position, Memory<byte> data, CancellationToken cancel = default)
    { stream.Position = position; return await stream.ReadAsync(data, cancel); }
    protected override async Task WriteRandomImplAsync(long position, ReadOnlyMemory<byte> data, CancellationToken cancel = default)
    { stream.Position = position; await stream.WriteAsync(data, cancel); dirty = true; }
    protected override Task<long> GetFileSizeImplAsync(CancellationToken cancel = default) => Task.FromResult(stream.Length);
    protected override Task SetFileSizeImplAsync(long size, CancellationToken cancel = default) { stream.SetLength(size); dirty = true; return Task.CompletedTask; }
    protected override async Task FlushImplAsync(CancellationToken cancel = default)
    {
        if (!writable || !dirty) return;
        long position = stream.Position;
        try
        {
            await stream.FlushAsync(cancel); stream.Position = 0;
            var conditions = etag is { } current ? new BlobRequestConditions { IfMatch = current } : new BlobRequestConditions { IfNoneMatch = ETag.All };
            var metadata = new Dictionary<string, string>();
            if (etag != null) metadata = new((await blob.GetPropertiesAsync(conditions, cancel)).Value.Metadata);
            var result = await blob.UploadAsync(stream, new BlobUploadOptions { Conditions = conditions, Metadata = metadata }, cancel);
            etag = result.Value.ETag; dirty = false;
        }
        finally { stream.Position = position; }
    }
    protected override async Task CloseImplAsync()
    { try { await FlushImplAsync(); } finally { await stream.DisposeAsync(); } }
}
