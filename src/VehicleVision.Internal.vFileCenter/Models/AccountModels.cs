// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel.DataAnnotations;

namespace VehicleVision.Internal.vFileCenter.Models;

public sealed class DriveLoginModel
{
    [Required] public string UserName { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
    public bool SamlEnabled { get; set; }
    public bool PasskeyEnabled { get; set; }
    public bool LocalPasswordAllowed { get; set; }
}

public sealed class DriveVerifyModel
{
    [Required] public string Code { get; set; } = "";
    public bool RecoveryCode { get; set; }
    public string? ReturnUrl { get; set; }
}

public sealed class DriveAuthenticatorModel
{
    public bool IsEnabled { get; set; }
    public bool IsRequired { get; set; }
    public string SharedKey { get; set; } = "";
    public string QrDataUri { get; set; } = "";
    public string Code { get; set; } = "";
}

public sealed class DrivePasswordModel
{
    [Required, DataType(DataType.Password)] public string CurrentPassword { get; set; } = "";
    [Required, MinLength(12), DataType(DataType.Password)] public string NewPassword { get; set; } = "";
    [Required, Compare(nameof(NewPassword)), DataType(DataType.Password)] public string ConfirmPassword { get; set; } = "";
}

