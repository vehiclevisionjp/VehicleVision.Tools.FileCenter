// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public static class DriveUiFormatting
{
    public static string Label(this DrivePermission permission) => permission switch
    {
        DrivePermission.Read => "閲覧・ダウンロード",
        DrivePermission.Edit => "編集・アップロード",
        DrivePermission.Manage => "共同管理",
        _ => "アクセス権なし"
    };
    public static string ToFileSize(this long bytes) => bytes >= 1024L * 1024 * 1024 ? (bytes / (1024d * 1024 * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " GB"
        : bytes >= 1024 * 1024 ? (bytes / (1024d * 1024)).ToString("0.##", CultureInfo.InvariantCulture) + " MB"
        : bytes >= 1024 ? (bytes / 1024d).ToString("0.##", CultureInfo.InvariantCulture) + " KB" : bytes + " B";
}
