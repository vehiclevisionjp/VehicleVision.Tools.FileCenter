// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;

namespace VehicleVision.Internal.vFileCenter;

public static class FileCenterHosting
{
    public static bool IsManagedHost(string[] args) => args.Contains("--web", StringComparer.OrdinalIgnoreCase)
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));

    public static string? ResolveDataRoot(string? configured, string? azureHome, bool azure)
    {
        string? path = !string.IsNullOrWhiteSpace(configured) ? configured
            : azure && !string.IsNullOrWhiteSpace(azureHome) ? Path.Combine(azureHome, "data", "FileCenter") : null;
        if (path != null && !Path.IsPathFullyQualified(path)) throw new ArgumentException("FILECENTER_DATA_ROOT must be an absolute path.");
        if (azure && path == null) throw new ArgumentException("App Service requires HOME or FILECENTER_DATA_ROOT.");
        return path == null ? null : Path.GetFullPath(path);
    }

    public static string? DataRoot => ResolveDataRoot(Environment.GetEnvironmentVariable("FILECENTER_DATA_ROOT"),
        Environment.GetEnvironmentVariable("HOME"), !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")));

    public static string ResolveLegacyRoot(string applicationRoot, string configured)
    {
        string? explicitPath = Environment.GetEnvironmentVariable("FILECENTER_LEGACY_STORAGE_PATH");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            if (!Path.IsPathFullyQualified(explicitPath)) throw new ArgumentException("FILECENTER_LEGACY_STORAGE_PATH must be an absolute path.");
            return Path.GetFullPath(explicitPath);
        }
        return DataRoot is { } data ? Path.Combine(data, "LegacyFiles") : Path.GetFullPath(Path.Combine(applicationRoot, configured));
    }

    public static int Run(string[] args)
    {
        string? dataRoot = DataRoot;
        if (dataRoot != null)
        {
            Directory.CreateDirectory(dataRoot);
            Environment.SetEnvironmentVariable("CORES_LOCAL_DIRECTORY", Path.Combine(dataRoot, "Local"));
            var logRoot = CoresConfig.LocalLogRouterSettings.LogRootDir;
            logRoot.Set(Path.Combine(dataRoot, "Log"));
            // Copenhagen freezes on first read. Otherwise LocalLogRouter replaces the path during Init.
            _ = logRoot.Value;
        }
        var options = new CoresLibOptions(CoresMode.Application, FileCenterConsts.AppName,
            defaultDebugMode: DebugMode.ReleaseWithLogs, defaultPrintStatToConsole: false);
        CoresLib.Init(options, new[] { "/notelnet" });
        string? parameterToken = null, cancellationToken = null;
        try
        {
            parameterToken = GlobalObjectExchange.Deposit(null);
            cancellationToken = GlobalObjectExchange.Deposit(CancellationToken.None);
            var server = new HttpServerOptions
            {
                UseKestrelWithIPACoreStack = false,
                UseSimpleBasicAuthentication = false,
                HoldSimpleBasicAuthenticationDatabase = false,
                AutomaticRedirectToHttpsIfPossible = false,
                DenyRobots = true,
                HttpPortsList = new(), HttpsPortsList = new()
            };
            server.BeforeObjectToJson();
            var configuration = new Dictionary<string, string?>
            {
                ["coreutil_ServerBuilderConfig"] = server._ObjectToJson(),
                ["coreutil_param_token"] = parameterToken,
                ["coreutil_cancel_token"] = cancellationToken,
                ["FileCenter:ManagedHosting"] = "true"
            };
            using var host = Host.CreateDefaultBuilder(args.Where(x => !x.Equals("--web", StringComparison.OrdinalIgnoreCase)).ToArray())
                .ConfigureAppConfiguration(builder => builder.AddInMemoryCollection(configuration))
                .ConfigureLogging(logging => logging.AddConsole())
                .ConfigureWebHostDefaults(web => web.UseContentRoot(Env.AppRootDir)
                    .UseWebRoot(Path.Combine(Env.AppRootDir, "wwwroot"))
                    .ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = FileCenterConsts.UploadSizeHardLimit)
                    .ConfigureServices(services => services.Configure<IISServerOptions>(iis => iis.MaxRequestBodySize = FileCenterConsts.UploadSizeHardLimit))
                    .UseStartup<Startup>())
                .Build();
            host.Run();
            return 0;
        }
        finally
        {
            if (parameterToken != null) GlobalObjectExchange.TryWithdraw(parameterToken, out _);
            if (cancellationToken != null) GlobalObjectExchange.TryWithdraw(cancellationToken, out _);
            CoresLib.Free();
        }
    }
}
