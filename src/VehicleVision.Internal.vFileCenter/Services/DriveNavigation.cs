// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;

namespace VehicleVision.Internal.vFileCenter.Services;

internal static class DriveNavigation
{
    private const string DefaultPage = "/";
    internal const string VHubHome = "https://vhub.vehiclevision.jp/";
    private static readonly HashSet<string> Pages = new(StringComparer.OrdinalIgnoreCase)
    {
        "/Explorer", "/Explorer/Index", "/Explorer/Site", "/Explorer/Sharing",
        "/Administration", "/Administration/Index", "/Administration/Groups", "/Administration/Security",
        "/AppSettings", "/AppSettings/Index", "/AccountImport", "/AccountImport/Index",
        "/Account/Authenticator", "/Account/Password", "/Passkey", "/Passkey/Index",
        "/u", "/Inbox", "/Inbox/Index", "/Uploader", "/Uploader/Index",
        "/urls", "/urls/code",
    };

    public static bool IsBrowserGet(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) &&
        !request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) &&
        !request.Headers.Accept.Any(value => value?.Contains("json", StringComparison.OrdinalIgnoreCase) == true);

    public static bool IsBrowserLogout(HttpRequest request) =>
        HttpMethods.IsPost(request.Method) &&
        string.Equals(request.Path.Value?.TrimEnd('/'), "/Account/Logout", StringComparison.OrdinalIgnoreCase) &&
        request.Headers.Accept.Any(value => value?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true) &&
        request.Headers["Sec-Fetch-Site"].All(value => string.Equals(value, "same-origin", StringComparison.OrdinalIgnoreCase));

    public static bool IsPage(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (path == "/") return true;
        if (path.EndsWith('/')) path = path[..^1];
        if (Pages.Contains(path)) return true;
        int finalSlash = path.LastIndexOf('/');
        if (finalSlash <= 0 || !Guid.TryParse(path[(finalSlash + 1)..], out _)) return false;
        string prefix = path[..finalSlash];
        return prefix.Equals("/Explorer/Site", StringComparison.OrdinalIgnoreCase)
            || prefix.Equals("/Explorer/Sharing", StringComparison.OrdinalIgnoreCase)
            || prefix.Equals("/Explorer/DeleteSite", StringComparison.OrdinalIgnoreCase)
            || prefix.Equals("/urls/send", StringComparison.OrdinalIgnoreCase)
            || prefix.Equals("/urls/receive", StringComparison.OrdinalIgnoreCase);
    }

    public static string ReturnUrl(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 2048 || value.Contains('#') ||
            Uri.UnescapeDataString(value).Any(char.IsControl)) return DefaultPage;
        int query = value.IndexOf('?');
        string path = query < 0 ? value : value[..query];
        return IsPage(path) ? value : DefaultPage;
    }
}
