// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VehicleVision.Internal.vFileCenter.Services;

public static class DriveNames
{
    public static string Validate(string? name)
    {
        name = name?.Trim().Normalize(NormalizationForm.FormC);
        if (string.IsNullOrEmpty(name) || name.Length > 200 || name is "." or ".." || name.Any(c => char.IsControl(c) || c is '/' or '\\'))
            throw new ArgumentException("名前は1～200文字で、区切り文字や制御文字を含めずに指定してください。");
        return name;
    }

    public static string ForZip(string name)
    {
        var invalid = "<>:\"/\\|?*";
        var safe = new string(name.Select(c => char.IsControl(c) || invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        if (safe.Length == 0 || safe is "." or "..") safe = "item";
        var stem = safe.Split('.')[0].ToUpperInvariant();
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem)) safe = "_" + safe;
        return safe;
    }

    public static string AllocateZipName(string name, bool isFolder, ISet<string> used)
    {
        var safe = ForZip(name);
        var extension = isFolder ? "" : Path.GetExtension(safe);
        var stem = extension.Length == 0 ? safe : safe[..^extension.Length];
        var candidate = safe;
        for (int i = 2; !used.Add(candidate); i++) candidate = $"{stem} ({i}){extension}";
        return candidate;
    }
}
