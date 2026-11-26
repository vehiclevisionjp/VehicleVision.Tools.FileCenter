// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Tests;

public sealed class DriveTestFixture : IAsyncDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "FileCenterTests_" + Guid.NewGuid().ToString("N"));
    public DriveDbContext Db { get; }
    public DriveAccess Access { get; }
    public DriveStorage Storage { get; }
    public DriveTrash Trash { get; }
    public DriveGuestLinks Guests { get; }
    public DbContextOptions<DriveDbContext> Options { get; }
    public DrivePaths Paths => new(Root);
    public DriveTestFixture()
    {
        Directory.CreateDirectory(Root);
        Options = new DbContextOptionsBuilder<DriveDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Root, "tests.db"), Pooling = false, ForeignKeys = true }.ToString()).Options;
        Db = new(Options);
        Db.Database.EnsureCreated();
        Access = new(Db); Storage = new(Db, Access, Paths);
        Trash = new(Db, new LocalDriveObjectStore(Paths), new(30), TimeProvider.System, NullLogger<DriveTrash>.Instance);
        Guests = new(DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(Root, "keys"))));
    }
    public async Task<DriveUser> User(string name)
    {
        var user = new DriveUser { Id = Guid.NewGuid().ToString(), UserName = name, NormalizedUserName = name.ToUpperInvariant(), Email = name + "@example.invalid", SecurityStamp = Guid.NewGuid().ToString() };
        Db.Users.Add(user); await Db.SaveChangesAsync(); return user;
    }
    public async Task<DriveSite> Site(DriveUser owner, bool allowFolders = true)
    {
        var site = new DriveSite { Name = "Shared site", OwnerId = owner.Id, AllowFolderCreation = allowFolders };
        Db.Sites.Add(site); await Db.SaveChangesAsync(); return site;
    }
    public ClaimsPrincipal Principal(DriveUser user) => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(ClaimTypes.Name, user.UserName!) }, "test"));
    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        var full = Path.GetFullPath(Root);
        if (!full.StartsWith(Path.Combine(Path.GetTempPath(), "FileCenterTests_"), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unsafe cleanup path");
        Directory.Delete(full, true);
    }
}

public sealed class TestDbFactory(DbContextOptions<DriveDbContext> options) : IDbContextFactory<DriveDbContext>
{
    public DriveDbContext CreateDbContext() => new(options);
}
