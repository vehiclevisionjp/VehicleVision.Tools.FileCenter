// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
namespace VehicleVision.Internal.vFileCenter.Models;
public sealed record DrivePasskeyItem(string Id, string Name, DateTimeOffset CreatedAt);
public sealed class DrivePasskeyManageModel
{
    public DrivePasskeyItem[] Items { get; set; } = [];
    public bool LocalPasswordAllowed { get; set; }
    public bool HasPassword { get; set; }
    public bool RequiresTotp { get; set; }
    public string Grant { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Target { get; set; } = "";
    public string Name { get; set; } = "";
}
