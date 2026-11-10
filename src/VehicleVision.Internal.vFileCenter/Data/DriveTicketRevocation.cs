// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
namespace VehicleVision.Internal.vFileCenter.Data;
// Permanent logout tombstones contain only a hash of a random ticket key, never a credential or ticket.
public sealed class DriveTicketRevocation
{
    public string Id { get; set; } = "";
    public DateTime RevokedUtc { get; set; }
}
