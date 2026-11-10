// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

namespace VehicleVision.Internal.vFileCenter;

public class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--health-check")
        {
            try
            {
                using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                using var response = client.GetAsync("http://127.0.0.1:8080/healthz").GetAwaiter().GetResult();
                return response.IsSuccessStatusCode ? 0 : 1;
            }
            catch (System.Net.Http.HttpRequestException) { return 1; }
            catch (TaskCanceledException) { return 1; }
        }
        if (FileCenterHosting.IsManagedHost(args)) return FileCenterHosting.Run(args);

        const string appName = FileCenterConsts.AppName;

        return StandardMainFunctions.DaemonMain.DoMain(
            new CoresLibOptions(CoresMode.Application,
                appName: appName,
                defaultDebugMode: DebugMode.Debug,
                defaultPrintStatToConsole: false,
                defaultRecordLeakFullStack: false),
            args: args,
            getDaemonProc: () => new HttpServerDaemon<Startup>(appName, appName, new HttpServerOptions
            {
                HttpPortsList = 80._SingleList(),
                HttpsPortsList = 443._SingleList(),
                UseKestrelWithIPACoreStack = false,
                DebugKestrelToConsole = false,
                UseSimpleBasicAuthentication = false,
                HoldSimpleBasicAuthenticationDatabase = false,
                AutomaticRedirectToHttpsIfPossible = false,
                DenyRobots = true,
            }));

        //CreateHostBuilder(args).Build().Run();
    }

    //public static IHostBuilder CreateHostBuilder(string[] args) =>
    //    Host.CreateDefaultBuilder(args)
    //        .ConfigureWebHostDefaults(webBuilder =>
    //        {
    //            webBuilder.UseStartup<Startup>();
    //        });
}
