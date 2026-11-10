// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class AzureFileStorage
{
    public BlobContainerClient Container { get; }
    public string Prefix { get; }

    public AzureFileStorage(DriveInfrastructureSettings settings)
    {
        var clientOptions = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2026_06_06);
        Prefix = settings.BlobPrefix.Trim('/');
        if (Prefix.Split('/').Any(x => x is "." or "..") || Prefix.Contains('\\')) throw new ArgumentException("Invalid Blob prefix.");
        if (Prefix.Length > 0) Prefix += "/";
        if (!string.IsNullOrWhiteSpace(settings.BlobConnectionString))
            Container = new BlobServiceClient(settings.BlobConnectionString, clientOptions).GetBlobContainerClient(settings.BlobContainerName);
        else
        {
            if (!Uri.TryCreate(settings.BlobServiceUri, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 || uri.Query.Length != 0)
                throw new ArgumentException("BlobServiceUri must be an HTTPS service URL without credentials or SAS.");
            var credentialOptions = new DefaultAzureCredentialOptions();
            if (!string.IsNullOrWhiteSpace(settings.BlobManagedIdentityClientId)) credentialOptions.ManagedIdentityClientId = settings.BlobManagedIdentityClientId;
            var credential = new DefaultAzureCredential(credentialOptions);
            Container = new BlobServiceClient(uri, credential, clientOptions).GetBlobContainerClient(settings.BlobContainerName);
        }
    }

    public async Task InitializeAsync(CancellationToken cancel = default)
    {
        await Container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancel);
        var properties = await Container.GetPropertiesAsync(cancellationToken: cancel);
        if (properties.Value.PublicAccess != PublicAccessType.None)
            throw new InvalidOperationException("FileCenter requires a private Blob container. Disable anonymous Blob access.");
    }

    public BlobClient Object(Guid id) => Container.GetBlobClient(Prefix + "objects/" + id.ToString("N"));
}

public interface IDriveObjectStore
{
    Task SaveAsync(Guid id, Stream source, CancellationToken cancel);
    Task<Stream> OpenReadAsync(Guid id, CancellationToken cancel);
    Task DeleteAsync(Guid id, CancellationToken cancel);
}

public sealed class LocalDriveObjectStore(DrivePaths paths) : IDriveObjectStore
{
    private string FilePath(Guid id) => Path.Combine(paths.ObjectDirectory, id.ToString("N"));
    public async Task SaveAsync(Guid id, Stream source, CancellationToken cancel)
    {
        Directory.CreateDirectory(paths.ObjectDirectory);
        // Do not delete another object's file if CreateNew fails.
        await using var destination = new FileStream(FilePath(id), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous);
        try { await source.CopyToAsync(destination, cancel); }
        catch { await destination.DisposeAsync(); File.Delete(FilePath(id)); throw; }
    }
    public Task<Stream> OpenReadAsync(Guid id, CancellationToken cancel)
        => Task.FromResult<Stream>(new FileStream(FilePath(id), FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous));
    public Task DeleteAsync(Guid id, CancellationToken cancel) { File.Delete(FilePath(id)); return Task.CompletedTask; }
}

public sealed class BlobDriveObjectStore(AzureFileStorage storage) : IDriveObjectStore
{
    public async Task SaveAsync(Guid id, Stream source, CancellationToken cancel)
    {
        await storage.Object(id).UploadAsync(source, new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/octet-stream" },
            TransferOptions = new Azure.Storage.StorageTransferOptions { MaximumConcurrency = 1, InitialTransferSize = 4 * 1024 * 1024, MaximumTransferSize = 4 * 1024 * 1024 }
        }, cancel);
    }
    public async Task<Stream> OpenReadAsync(Guid id, CancellationToken cancel)
        => await storage.Object(id).OpenReadAsync(new BlobOpenReadOptions(false), cancel);
    public async Task DeleteAsync(Guid id, CancellationToken cancel)
        => await storage.Object(id).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancel);
}

// Counts actual bytes even if the multipart file's declared Length is inaccurate.
internal sealed class DriveUploadReadStream(Stream inner, Action<int> read) : Stream
{
    public long BytesRead { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count)
    {
        int n = inner.Read(buffer, offset, count); read(n); BytesRead += n; return n;
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
    {
        int n = await inner.ReadAsync(buffer, cancel); read(n); BytesRead += n; return n;
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
