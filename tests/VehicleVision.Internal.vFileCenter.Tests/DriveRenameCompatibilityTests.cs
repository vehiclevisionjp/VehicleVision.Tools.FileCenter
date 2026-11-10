// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using Microsoft.AspNetCore.DataProtection;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveRenameCompatibilityTests
{
    [Fact]
    public void ProductRenameKeepsThePersistentRuntimeIdentity()
    {
        Assert.Equal("VehicleVision.Internal.vFileCenter", typeof(FileCenterConsts).Namespace);
        Assert.Equal("vFileCenter", FileCenterConsts.ProductName);
        Assert.Equal("VehicleVision.Internal.FileCenter", FileCenterConsts.RuntimeApplicationId);
        Assert.Equal(FileCenterConsts.RuntimeApplicationId, FileCenterConsts.AppName);
        Assert.Equal(FileCenterConsts.RuntimeApplicationId, FileCenterConsts.SingleInstanceKey);
        Assert.Equal("VehicleVision.FileCenter:", new DriveInfrastructureSettings().RedisInstanceName);
        Assert.Equal("FileCenter/Settings", FileCenterConsts.HiveSettingsName);
    }

    [Fact]
    public void ExistingProtectedPayloadRemainsReadableAfterTheCodeRename()
    {
        var root = Path.Combine(Path.GetTempPath(), "vFileCenterRename_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var previous = DataProtectionProvider.Create(new DirectoryInfo(root), builder => builder.SetApplicationName("VehicleVision.Internal.FileCenter"));
            string payload = previous.CreateProtector("rename-compatibility-check").Protect("existing-reference");
            var renamed = DataProtectionProvider.Create(new DirectoryInfo(root), builder => builder.SetApplicationName(FileCenterConsts.AppName));
            Assert.Equal("existing-reference", renamed.CreateProtector("rename-compatibility-check").Unprotect(payload));
        }
        finally { Directory.Delete(root, true); }
    }
}
