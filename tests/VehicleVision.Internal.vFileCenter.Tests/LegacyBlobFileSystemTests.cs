// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using Azure;
using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

[CollectionDefinition("Legacy Blob filesystem", DisableParallelization = true)]
public sealed class LegacyBlobCollection : ICollectionFixture<LegacyBlobRuntime> { }

public sealed class LegacyBlobRuntime : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "FileCenterBlobRuntime_" + Guid.NewGuid().ToString("N"));
    private readonly string? previous = Environment.GetEnvironmentVariable("CORES_LOCAL_DIRECTORY");
    private readonly bool initialized;
    public LegacyBlobRuntime()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FILECENTER_TEST_BLOB_CONNECTION_STRING"))) return;
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable("CORES_LOCAL_DIRECTORY", Path.Combine(Root, "Local"));
        CoresConfig.LocalLogRouterSettings.LogRootDir.Set(Path.Combine(Root, "Log"));
        CoresLib.Init(new(CoresMode.Library, "FileCenterBlobFsTests", defaultDebugMode: DebugMode.ReleaseNoDebugLogs), "/notelnet");
        initialized = true;
    }
    public void Dispose()
    {
        try { if (initialized) CoresLib.Free(); }
        finally
        {
            Environment.SetEnvironmentVariable("CORES_LOCAL_DIRECTORY", previous);
            if (Directory.Exists(Root) && Path.GetFullPath(Root).StartsWith(Path.Combine(Path.GetTempPath(), "FileCenterBlobRuntime_"), StringComparison.OrdinalIgnoreCase)) Directory.Delete(Root, true);
        }
    }
}

[Collection("Legacy Blob filesystem")]
public class LegacyBlobFileSystemTests(LegacyBlobRuntime runtime)
{
    private async Task WithFilesystem(Func<AzureBlobFileSystem, AzureFileStorage, string, Task> test)
    {
        var storage = new AzureFileStorage(new() { BlobConnectionString = Environment.GetEnvironmentVariable("FILECENTER_TEST_BLOB_CONNECTION_STRING")!, BlobContainerName = "filecenter-test-" + Guid.NewGuid().ToString("N") });
        await storage.InitializeAsync();
        try
        {
            string root = Path.Combine(runtime.Root, "virtual-" + Guid.NewGuid().ToString("N"));
            await using var fs = new AzureBlobFileSystem(storage, root, Path.Combine(runtime.Root, "cache"));
            await test(fs, storage, root);
        }
        finally
        {
            if (!storage.Container.Name.StartsWith("filecenter-test-", StringComparison.Ordinal)) throw new InvalidOperationException("Unsafe Blob cleanup.");
            await storage.Container.DeleteIfExistsAsync();
        }
    }
    private static async Task Write(AzureBlobFileSystem fs, string path, string text)
    {
        await using var file = await fs.CreateAsync(path, flags: FileFlags.AutoCreateDirectory);
        await file.WriteAsync(Encoding.UTF8.GetBytes(text)); await file.FlushAsync();
    }
    private static async Task<string> Read(AzureBlobFileSystem fs, string path)
    {
        await using var file = await fs.OpenAsync(path); using var reader = new StreamReader(file.GetStream(true));
        return await reader.ReadToEndAsync();
    }

    [BlobFact]
    public Task FilesDirectoriesMetadataAndHistoryMovesRemainDistinct() => WithFilesystem(async (fs, _, root) =>
    {
        string empty = Path.Combine(root, "empty"), file = Path.Combine(root, "資料", "sample.txt"), history = Path.Combine(root, "history.txt");
        await fs.CreateDirectoryAsync(empty); await Write(fs, file, "original");
        Assert.True(await fs.IsDirectoryExistsAsync(empty)); Assert.False(await fs.IsFileExistsAsync(empty));
        Assert.True(await fs.IsFileExistsAsync(file)); Assert.False(await fs.IsDirectoryExistsAsync(file));
        Assert.Equal("original", await Read(fs, file));
        var stamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        await fs.SetFileMetadataAsync(file, new FileMetadata(stamp));
        Assert.Equal(stamp, (await fs.GetFileMetadataAsync(file)).LastWriteTime);
        Assert.All(await fs.EnumDirectoryAsync(root), x => Assert.True(x.IsDirectory));
        await fs.MoveFileAsync(file, history);
        Assert.False(await fs.IsFileExistsAsync(file)); Assert.Equal("original", await Read(fs, history));
        Assert.False(Directory.Exists(root));
        if (OperatingSystem.IsWindows())
        {
            await Write(fs, Path.Combine(root, "Case.txt"), "first");
            await Assert.ThrowsAsync<IOException>(() => Write(fs, Path.Combine(root, "case.txt"), "second"));
        }
    });

    [BlobFact]
    public Task RootDeletionAndEscapingPathsAreRejected() => WithFilesystem(async (fs, _, root) =>
    {
        await fs.CreateDirectoryAsync(root);
        await Assert.ThrowsAsync<IOException>(() => fs.DeleteDirectoryAsync(root, true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fs.NormalizePathAsync(Path.GetFullPath(Path.Combine(root, "..", "outside"))));
    });

    [BlobFact]
    public Task AStaleWriterCannotOverwriteNewerContent() => WithFilesystem(async (fs, storage, root) =>
    {
        string path = Path.Combine(root, "shared.txt"); await Write(fs, path, "old");
        await using var other = new AzureBlobFileSystem(storage, root, Path.Combine(runtime.Root, "cache"));
        await using var first = await fs.OpenAsync(path, writeMode: true);
        await using var stale = await other.OpenAsync(path, writeMode: true);
        await first.WriteRandomAsync(0, Encoding.UTF8.GetBytes("one"));
        await stale.WriteRandomAsync(0, Encoding.UTF8.GetBytes("two"));
        await first.FlushAsync();
        await Assert.ThrowsAsync<RequestFailedException>(() => stale.FlushAsync());
        try { await stale.CloseAsync(); } catch (RequestFailedException) { }
        Assert.Equal("one", await Read(fs, path));
    });
}
