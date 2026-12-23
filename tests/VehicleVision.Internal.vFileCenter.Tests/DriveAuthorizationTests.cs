// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VehicleVision.Internal.vFileCenter.Controllers;
using VehicleVision.Internal.vFileCenter.Data;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveAuthorizationTests
{
    [Fact]
    public async Task DirectAndGroupGrantsCombineAndRevocationTakesEffectImmediately()
    {
        await using var f = new DriveTestFixture();
        var owner = await f.User("owner"); var user = await f.User("member"); var site = await f.Site(owner);
        var group = new DriveGroup { Name = "Team" }; f.Db.Groups.Add(group);
        f.Db.GroupMembers.Add(new() { GroupId = group.Id, UserId = user.Id });
        f.Db.Grants.Add(new() { SiteId = site.Id, UserId = user.Id, Permission = DrivePermission.Read });
        f.Db.Grants.Add(new() { SiteId = site.Id, GroupId = group.Id, Permission = DrivePermission.Edit });
        await f.Db.SaveChangesAsync();
        Assert.Equal(DrivePermission.Manage, await f.Access.GetPermissionAsync(site.Id, f.Principal(owner)));
        Assert.Equal(DrivePermission.Edit, await f.Access.GetPermissionAsync(site.Id, f.Principal(user)));
        Assert.Equal(site.Id, Assert.Single(await f.Access.ListVisibleSitesAsync(f.Principal(user), default)).Id);
        f.Db.GroupMembers.Remove(await f.Db.GroupMembers.FindAsync(group.Id, user.Id) ?? throw new Exception()); await f.Db.SaveChangesAsync();
        Assert.Equal(DrivePermission.Read, await f.Access.GetPermissionAsync(site.Id, f.Principal(user)));
        user.IsDisabled = true; await f.Db.SaveChangesAsync();
        Assert.Equal(DrivePermission.None, await f.Access.GetPermissionAsync(site.Id, f.Principal(user)));
        Assert.Empty(await f.Access.ListVisibleSitesAsync(f.Principal(user), default));
    }

    [Fact]
    public async Task UnsharedAndDeletedSitesDenyEvenKnownGuids()
    {
        await using var f = new DriveTestFixture();
        var owner = await f.User("owner"); var other = await f.User("other"); var site = await f.Site(owner);
        Assert.Equal(DrivePermission.None, await f.Access.GetPermissionAsync(site.Id, f.Principal(other)));
        Assert.Empty(await f.Access.ListVisibleSitesAsync(f.Principal(other), default));
        Assert.Equal(site.Id, Assert.Single(await f.Access.ListVisibleSitesAsync(f.Principal(owner), default)).Id);
        site.IsDeleted = true; await f.Db.SaveChangesAsync();
        Assert.Equal(DrivePermission.None, await f.Access.GetPermissionAsync(site.Id, f.Principal(owner)));
        Assert.Empty(await f.Access.ListVisibleSitesAsync(f.Principal(owner), default));
    }

    [Fact]
    public async Task MixedSiteDownloadDoesNotReturnAPartialArchive()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner");
        var one = await f.Site(owner); var two = await f.Site(owner);
        var a = new DriveNode { SiteId = one.Id, Name = "a.txt" }; var b = new DriveNode { SiteId = two.Id, Name = "b.txt" };
        f.Db.Nodes.AddRange(a, b); await f.Db.SaveChangesAsync();
        var controller = new ExplorerController(f.Db, f.Access, f.Storage, f.Guests, null!, f.Trash) { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = f.Principal(owner) } } };
        Assert.IsType<NotFoundResult>(await controller.Download(one.Id, new[] { a.Id, b.Id }, default));
    }

    [Fact]
    public async Task DeletingAnAncestorBlocksDirectChildDownloadAndMovingIt()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var site = await f.Site(owner);
        var folder = await f.Storage.CreateFolderAsync(site, null, "folder", owner.Id, default);
        var file = new DriveNode { SiteId = site.Id, ParentId = folder.Id, Name = "private.txt" }; f.Db.Nodes.Add(file); await f.Db.SaveChangesAsync();
        folder.IsDeleted = true; await f.Db.SaveChangesAsync();
        Assert.False(await f.Access.IsReachableAsync(file));
        var controller = new ExplorerController(f.Db, f.Access, f.Storage, f.Guests, null!, f.Trash) { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = f.Principal(owner) } } };
        Assert.IsType<NotFoundResult>(await controller.File(file.Id, default));
        Assert.IsType<NotFoundResult>(await controller.Move(site.Id, new[] { file.Id }, null, null, default));
    }

    [Fact]
    public async Task ReadOnlyUsersCannotCreateFoldersOrRenameNodes()
    {
        await using var f = new DriveTestFixture(); var owner = await f.User("owner"); var reader = await f.User("reader"); var site = await f.Site(owner);
        f.Db.Grants.Add(new() { SiteId = site.Id, UserId = reader.Id, Permission = DrivePermission.Read }); await f.Db.SaveChangesAsync();
        var folder = await f.Storage.CreateFolderAsync(site, null, "folder", owner.Id, default);
        var controller = new ExplorerController(f.Db, f.Access, f.Storage, f.Guests, null!, f.Trash) { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = f.Principal(reader) } } };
        Assert.IsType<NotFoundResult>(await controller.Folder(site.Id, null, "new", default));
        Assert.IsType<NotFoundResult>(await controller.Rename(site.Id, folder.Id, "renamed", null, default));
        Assert.Equal("folder", folder.Name);
    }
}
