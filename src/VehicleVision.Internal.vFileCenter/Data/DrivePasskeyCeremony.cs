// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
namespace VehicleVision.Internal.vFileCenter.Data;

public sealed class DrivePasskeyCeremony
{
    public string Id { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string? UserId { get; set; }
    public string SessionHash { get; set; } = "";
    public string BrowserHash { get; set; } = "";
    public string StampHash { get; set; } = "";
    public string? CredentialHash { get; set; }
    public string ProtectedState { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
}
