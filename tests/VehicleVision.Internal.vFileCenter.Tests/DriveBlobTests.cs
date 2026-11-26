// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Text;
using Azure;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public sealed class BlobFactAttribute : FactAttribute
{
    public BlobFactAttribute() { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FILECENTER_TEST_BLOB_CONNECTION_STRING"))) Skip = "Set FILECENTER_TEST_BLOB_CONNECTION_STRING to test private Blob storage."; }
}

public class DriveBlobTests
{
    [Fact]
    public void BlobEndpointRejectsPlainHttpAndEmbeddedCredentials()
    {
        Assert.Throws<ArgumentException>(() => new AzureFileStorage(new() { BlobServiceUri = "http://example.invalid" }));
        Assert.Throws<ArgumentException>(() => new AzureFileStorage(new() { BlobServiceUri = "https://example.invalid/?sig=test" }));
        Assert.Throws<ArgumentException>(() => new AzureFileStorage(new() { BlobPrefix = "../other", BlobConnectionString = "UseDevelopmentStorage=true" }));
    }

    [BlobFact]
    public async Task ObjectsArePrivateImmutableSeekableAndDeletable()
    {
        await using var f = await BlobFixture.Create(); var objects = new BlobDriveObjectStore(f.Storage);
        var id = Guid.NewGuid(); using var first = new MemoryStream(Encoding.UTF8.GetBytes("original-content"));
        await objects.SaveAsync(id, first, default);
        using var duplicate = new MemoryStream(Encoding.UTF8.GetBytes("replacement"));
        await Assert.ThrowsAsync<RequestFailedException>(() => objects.SaveAsync(id, duplicate, default));
        await using (var stream = await objects.OpenReadAsync(id, default))
        {
            Assert.True(stream.CanSeek); stream.Seek(9, SeekOrigin.Begin);
            using var reader = new StreamReader(stream); Assert.Equal("content", await reader.ReadToEndAsync());
        }
        Assert.Equal(PublicAccessType.None, (await f.Storage.Container.GetPropertiesAsync()).Value.PublicAccess);
        await objects.DeleteAsync(id, default); Assert.False((await f.Storage.Object(id).ExistsAsync()).Value);
    }

    [BlobFact]
    public async Task PublicContainersAreRefused()
    {
        await using var f = await BlobFixture.Create();
        await f.Storage.Container.SetAccessPolicyAsync(PublicAccessType.Blob);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Storage.InitializeAsync());
    }

    [BlobFact]
    public async Task NestedDuplicateNamesZipWithoutLocalObjectFiles()
    {
        await using var blob = await BlobFixture.Create(); await using var f = new DriveTestFixture();
        var owner = await f.User("owner"); var site = await f.Site(owner);
        var storage = new DriveStorage(f.Db, f.Access, f.Paths, new BlobDriveObjectStore(blob.Storage));
        var folder = await storage.CreateFolderAsync(site, null, "folder", owner.Id, default);
        using var a = new MemoryStream(Encoding.UTF8.GetBytes("first")); using var b = new MemoryStream(Encoding.UTF8.GetBytes("second"));
        await storage.UploadAsync(site, folder.Id, new[] { new FormFile(a, 0, a.Length, "files", "same.txt"), new FormFile(b, 0, b.Length, "files", "same.txt") }, owner.Id, 1000, 10, default);
        Assert.False(Directory.Exists(f.Paths.ObjectDirectory));
        await using var zipStream = await storage.BuildZipAsync(site.Id, new[] { folder }, default);
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, true);
        Assert.Equal(3, zip.Entries.Count); Assert.Equal(3, zip.Entries.Select(x => x.FullName).Distinct().Count());
        Assert.Equal(2, await f.Db.Nodes.CountAsync(x => !x.IsFolder));
    }

    [BlobFact]
    public async Task PermanentlyDeletingTrashedFilesDeletesTheirBlobs()
    {
        await using var blob = await BlobFixture.Create();
        await using var fixture = new DriveTestFixture();
        var owner = await fixture.User("owner");
        var site = await fixture.Site(owner);
        var objects = new BlobDriveObjectStore(blob.Storage);
        var storage = new DriveStorage(fixture.Db, fixture.Access, fixture.Paths, objects);
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
        await storage.UploadAsync(site, null, new[] { new FormFile(stream, 0, 3, "files", "trash.bin") }, owner.Id, 10, 1, default);
        var node = await fixture.Db.Nodes.SingleAsync();
        var trash = new DriveTrash(fixture.Db, objects, new(30), TimeProvider.System, NullLogger<DriveTrash>.Instance);
        await trash.RecordTrashedAsync(new[] { node }, default);
        await fixture.Db.SaveChangesAsync();

        Assert.True((await blob.Storage.Object(node.Id).ExistsAsync()).Value);
        var result = Assert.IsType<DriveTrashResult>(await trash.PurgeAsync(site.Id, new[] { node.Id }, default));
        Assert.False(result.ObjectsPending);
        Assert.False((await blob.Storage.Object(node.Id).ExistsAsync()).Value);
    }

    [BlobFact]
    public async Task ActualByteLimitRejectsAndRemovesEarlierObjects()
    {
        await using var blob = await BlobFixture.Create(); await using var f = new DriveTestFixture();
        var owner = await f.User("owner"); var site = await f.Site(owner);
        var storage = new DriveStorage(f.Db, f.Access, f.Paths, new BlobDriveObjectStore(blob.Storage));
        using var small = new MemoryStream(new byte[2]);
        await Assert.ThrowsAsync<ArgumentException>(() => storage.UploadAsync(site, null, new IFormFile[] { new FormFile(small, 0, 2, "files", "first.bin"), new MisreportedFile() }, owner.Id, 10, 10, default));
        Assert.Empty(await f.Db.Nodes.ToListAsync());
        var objects = new List<string>(); await foreach (var entry in blob.Storage.Container.GetBlobsAsync()) objects.Add(entry.Name);
        Assert.Empty(objects);
    }

    private sealed class MisreportedFile : IFormFile
    {
        public string ContentType => "application/octet-stream"; public string ContentDisposition => "";
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public long Length => 1; public string Name => "files"; public string FileName => "oversized.bin";
        public Stream OpenReadStream() => new MemoryStream(new byte[64]);
        public void CopyTo(Stream target) => throw new NotSupportedException();
        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class BlobFixture(AzureFileStorage storage) : IAsyncDisposable
    {
        public AzureFileStorage Storage => storage;
        public static async Task<BlobFixture> Create()
        {
            var storage = new AzureFileStorage(new() { BlobConnectionString = Environment.GetEnvironmentVariable("FILECENTER_TEST_BLOB_CONNECTION_STRING")!, BlobContainerName = "filecenter-test-" + Guid.NewGuid().ToString("N") });
            await storage.InitializeAsync(); return new(storage);
        }
        public async ValueTask DisposeAsync()
        {
            if (!storage.Container.Name.StartsWith("filecenter-test-", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe Blob test cleanup.");
            await storage.Container.DeleteIfExistsAsync();
        }
    }
}
