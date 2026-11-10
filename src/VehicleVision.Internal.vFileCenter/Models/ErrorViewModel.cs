// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;

namespace VehicleVision.Internal.vFileCenter.Models;

public class ErrorViewModel
{
    public string RequestId { get; set; } = null!;

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    public Exception ErrorInfo { get; set; } = null!;
}
