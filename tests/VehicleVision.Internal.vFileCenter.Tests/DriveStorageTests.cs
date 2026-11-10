// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveStorageTests
{
    [Fact]
    public async Task FolderPolicyIsEnforcedAndSameNamesHaveDistinctGuids()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var site = await f.Site(owner, false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Storage.CreateFolderAsync(site, null, "folder", owner.Id, default));
        site.AllowFolderCreation = true; await f.Db.SaveChangesAsync();
        var a = await f.Storage.CreateFolderAsync(site, null, "same", owner.Id, default);
        var b = await f.Storage.CreateFolderAsync(site, null, "same", owner.Id, default);
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2, await f.Db.Nodes.CountAsync());
    }

    [Fact]
    public async Task MoveRejectsDescendantsAndCrossSiteTargetsWithoutPartialMoves()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var site = await f.Site(owner); var other = await f.Site(owner);
        var root = await f.Storage.CreateFolderAsync(site, null, "root", owner.Id, default);
        var child = await f.Storage.CreateFolderAsync(site, root.Id, "child", owner.Id, default);
        var external = await f.Storage.CreateFolderAsync(other, null, "other", owner.Id, default);
        await Assert.ThrowsAsync<ArgumentException>(() => f.Storage.MoveAsync(site, new[] { root }, child.Id, default));
        await Assert.ThrowsAsync<ArgumentException>(() => f.Storage.MoveAsync(site, new[] { root }, external.Id, default));
        Assert.Null(root.ParentId);
        Assert.Equal(root.Id, child.ParentId);
    }

    [Fact]
    public async Task ZipPreservesDuplicateNamesEmptyFoldersAndNestedSelectionWithoutDuplicates()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var site = await f.Site(owner);
        var first = await f.Storage.CreateFolderAsync(site, null, "same", owner.Id, default);
        var second = await f.Storage.CreateFolderAsync(site, null, "same", owner.Id, default);
        await f.Storage.CreateFolderAsync(site, first.Id, "empty", owner.Id, default);
        await Upload(f, site, first.Id, "same.txt", "one");
        await Upload(f, site, first.Id, "same.txt", "two");
        await Upload(f, site, second.Id, "same.txt", "three");
        var child = await f.Db.Nodes.FirstAsync(x => x.ParentId == first.Id && !x.IsFolder);
        await using var stream = await f.Storage.BuildZipAsync(site.Id, new[] { first, second, child }, default);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        Assert.Contains(zip.Entries, x => x.FullName.EndsWith("/empty/"));
        Assert.Equal(3, zip.Entries.Count(x => !x.FullName.EndsWith('/')));
        Assert.Equal(zip.Entries.Count, zip.Entries.Select(x => x.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var contents = new List<string>();
        foreach (var entry in zip.Entries.Where(x => !x.FullName.EndsWith('/'))) { using var reader = new StreamReader(entry.Open()); contents.Add(await reader.ReadToEndAsync()); }
        Assert.Equal(new[] { "one", "three", "two" }, contents.Order().ToArray());
        Assert.All(zip.Entries, x => Assert.DoesNotContain("../", x.FullName));
    }

    [Fact]
    public async Task UploadChecksActualBytesAndCleansIncompleteObjects()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var site = await f.Site(owner);
        var dishonest = new MisreportedFile();
        await Assert.ThrowsAsync<ArgumentException>(() => f.Storage.UploadAsync(site, null, new[] { dishonest }, owner.Id, 4, 10, default));
        Assert.Empty(Directory.GetFiles(f.Paths.ObjectDirectory));
        Assert.Equal(0, await f.Db.Nodes.CountAsync());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("back\\slash")]
    [InlineData("..")]
    [InlineData("\u0000bad")]
    public void NamesRejectTraversalAndControlCharacters(string name) => Assert.Throws<ArgumentException>(() => DriveNames.Validate(name));

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("A/B.txt", "A_B.txt")]
    [InlineData("name.", "name")]
    public void ZipNamesArePortable(string name, string expected) => Assert.Equal(expected, DriveNames.ForZip(name));

    [Fact]
    public void ZipSuffixesRespectExtensionsAndExistingSuffixes()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("same.txt", DriveNames.AllocateZipName("same.txt", false, used));
        Assert.Equal("same (2).txt", DriveNames.AllocateZipName("same.txt", false, used));
        Assert.Equal("same (2) (2).txt", DriveNames.AllocateZipName("same (2).txt", false, used));
    }

    private static async Task Upload(DriveTestFixture f, DriveSite site, Guid? parent, string name, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        using var stream = new MemoryStream(bytes);
        await f.Storage.UploadAsync(site, parent, new[] { new FormFile(stream, 0, bytes.Length, "files", name) }, "owner", 10000, 10, default);
    }

    private sealed class MisreportedFile : IFormFile
    {
        public string ContentType => "application/octet-stream";
        public string ContentDisposition => "";
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public long Length => 1;
        public string Name => "files";
        public string FileName => "oversized.bin";
        public Stream OpenReadStream() => new MemoryStream(new byte[64]);
        public void CopyTo(Stream target) => OpenReadStream().CopyTo(target);
        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) => OpenReadStream().CopyToAsync(target, cancellationToken);
    }
}
