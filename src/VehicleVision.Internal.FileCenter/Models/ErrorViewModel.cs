using System;

namespace VehicleVision.Internal.FileCenter.Models;

public class ErrorViewModel
{
    public string RequestId { get; set; } = null!;

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    public Exception ErrorInfo { get; set; } = null!;
}
