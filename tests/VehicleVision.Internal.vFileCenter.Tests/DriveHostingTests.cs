// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using Xunit;

namespace VehicleVision.Internal.vFileCenter.Tests;

public class DriveHostingTests
{
    [Fact]
    public void AppServiceRequiresPortableDataProtectionInsteadOfMachineBoundDpapi()
    {
        Assert.Throws<InvalidOperationException>(() => new Services.DriveInfrastructureSettings().ValidateForHosting(true));
        new Services.DriveInfrastructureSettings { DataProtectionCertificateThumbprint = new string('A', 40) }.ValidateForHosting(true);
        new Services.DriveInfrastructureSettings().ValidateForHosting(false);
    }

    [Fact]
    public void ConflictingOrInvalidCertificateSettingsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new Services.DriveInfrastructureSettings { DataProtectionCertificateThumbprint = "invalid" }.ValidateForHosting(false));
        Assert.Throws<ArgumentException>(() => new Services.DriveInfrastructureSettings { DataProtectionCertificatePath = "example.pfx", DataProtectionCertificateThumbprint = new string('A', 40) }.ValidateForHosting(true));
    }

    [Fact]
    public void ExplicitPersistentRootOverridesAzureHome()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "filecenter-test-data"));
        Assert.Equal(root, FileCenterHosting.ResolveDataRoot(root, Path.GetTempPath(), true));
    }

    [Fact]
    public void AppServiceDefaultsToHomeDataAndRejectsRelativeOrMissingRoots()
    {
        Assert.Equal(Path.Combine(Path.GetTempPath(), "data", "FileCenter"), FileCenterHosting.ResolveDataRoot(null, Path.GetTempPath(), true));
        Assert.Throws<ArgumentException>(() => FileCenterHosting.ResolveDataRoot("relative", Path.GetTempPath(), true));
        Assert.Throws<ArgumentException>(() => FileCenterHosting.ResolveDataRoot(null, null, true));
        Assert.Null(FileCenterHosting.ResolveDataRoot(null, null, false));
    }
}
