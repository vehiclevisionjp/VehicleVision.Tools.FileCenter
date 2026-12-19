// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

using VehicleVision.Internal.Cores.Web;
using VehicleVision.Internal.Cores.Helper.Web;
using static VehicleVision.Internal.Cores.Globals.Web;

using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http;
using VehicleVision.Internal.vFileCenter.Context;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter;

public class Startup
{
    readonly HttpServerStartupHelper StartupHelper;
    readonly AspNetLib AspNetLib;
    Server? FileCenterServer = null;

    public Startup(IConfiguration configuration)
    {
        Configuration = configuration;

        // HttpServer ヘルパーの初期化
        StartupHelper = new HttpServerStartupHelper(configuration);
        // vFileCenter resolves only explicitly configured proxy IPs; Cores' broad private-network defaults are not used.
        StartupHelper.ServerOptions.ReverseProxyOverride_Enable = false;

        // AspNetLib の初期化: 必要な機能のみ ON にすること
        AspNetLib = new AspNetLib(AspNetLibFeatures.None);
    }

    public IConfiguration Configuration { get; }

    // This method gets called by the runtime. Use this method to add services to the container.
    public void ConfigureServices(IServiceCollection services)
    {
        // AspNetLib による設定を追加


        // 基本的な設定を追加
        StartupHelper.ConfigureServices(services);
// リクエスト数制限機能を追加
        services.AddHttpRequestRateLimiter<HttpRequestRateLimiterHashKeys.SrcIPAddress>(_ => { });

        // Razor ページを追加
        services.AddRazorPages();

        // MVC 機能を追加
        services.AddControllersWithViews()
            .ConfigureMvcWithAspNetLib(AspNetLib);

        // FileCenter サーバーの初期化
        var drivePaths = new DrivePaths(Env.AppLocalDir);
        var infrastructure = DriveInfrastructureSettings.Load(drivePaths);
        AzureFileStorage? blobStorage = null;
        if (infrastructure.FileStorageProvider.Equals("AzureBlob", StringComparison.OrdinalIgnoreCase))
        {
            blobStorage = new AzureFileStorage(infrastructure);
            blobStorage.InitializeAsync().GetAwaiter().GetResult();
        }
        Func<string, FileSystem>? legacyStorage = blobStorage == null ? null : root => new AzureBlobFileSystem(blobStorage, root,
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "VehicleVision.FileCenter", "LegacyWrites"));
        this.FileCenterServer = new Server(enforceSingleInstance: !Configuration.GetValue<bool>("FileCenter:ManagedHosting"), storageFactory: legacyStorage);

        // シングルトンサービスの注入
        services.AddSingleton(this.FileCenterServer);

        // 全ページ共通コンテキストの注入
        services.AddScoped<PageContext>();
        services.AddDriveServices(drivePaths, blobStorage);
        if (Configuration["FileCenter:ManagedHosting"] == "true" &&
            Environment.GetEnvironmentVariable("FILECENTER_CPU_PROFILE") == "1" && FileCenterHosting.DataRoot != null)
            services.AddHostedService<CpuProfileService>();
    }

    // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
    public void Configure(IApplicationBuilder app, IWebHostEnvironment env, IHostApplicationLifetime lifetime)
    {
        app.ApplicationServices.InitializeDriveAsync().GetAwaiter().GetResult();
        app.UseDriveForwarding();

// リクエスト数制限
        app.UseHttpRequestRateLimiter<HttpRequestRateLimiterHashKeys.SrcIPAddress>();

        // wwwroot ディレクトリを static ファイルのルートとして追加
        StartupHelper.AddStaticFileProvider(Env.AppRootDir._CombinePath("wwwroot"));

        // AspNetLib による設定を追加


        // 基本的な設定を追加
        StartupHelper.ConfigurePre(app, env);

        // エラーページを追加
        if (StartupHelper.IsDevelopmentMode)
        {
            app.UseDeveloperExceptionPage();
        }
        else
        {
            app.UseExceptionHandler("/Uploader/Error");
        }

        // エラーログを追加
        app.UseHttpExceptionLogger();

        // Static ファイルを追加
        app.UseStaticFiles();

        app.UseWhen(context => DriveNavigation.IsBrowserGet(context.Request),
            branch => branch.UseStatusCodePagesWithReExecute("/NavigationError/{0}"));

        // ルーティングを有効可 (認証を利用する場合は認証前に呼び出す必要がある)
        app.UseRouting();
        app.Use((context, next) =>
        {
            if (context.GetEndpoint() is not null || !DriveNavigation.IsBrowserGet(context.Request))
                return next(context);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });

        // 認証・認可を実施
        app.UseSession();
        app.UseAuthentication();
        app.UseDriveAccountPolicy();
        app.UseAuthorization();
        StartupHelper.ConfigureAuth(app, env);

        // ルートマップを定義
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapGet("/healthz", async context =>
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("{\"status\":\"ready\"}");
            }).AllowAnonymous();

            endpoints.MapControllerRoute(
                name: "upload_top",
                pattern: $"{FileCenterConsts.FileBrowserUploadInboxHttpDir}/",
                defaults: new { controller = "Inbox", action = "Index" });

            endpoints.MapControllerRoute(
                name: "upload_create",
                pattern: $"{FileCenterConsts.FileBrowserUploadInboxHttpDir}/create/",
                defaults: new { controller = "Inbox", action = "Create" });

            endpoints.MapControllerRoute(
                name: "upload_invite",
                pattern: FileCenterConsts.FileBrowserUploadInboxHttpDir + "/{inboxid}/",
                defaults: new { controller = "Inbox", action = "Invitation" });

            endpoints.MapControllerRoute(
                name: "upload_inbox",
                pattern: FileCenterConsts.FileBrowserUploadInboxHttpDir + "/{inboxid}/{inboxpass}/",
                defaults: new { controller = "Inbox", action = "UploadForm" });

            endpoints.MapControllerRoute(
                name: "default",
                pattern: "{controller=Explorer}/{action=Index}/{id?}");
        });

        // クリーンアップ動作を定義
        lifetime.ApplicationStopping.Register(() =>
        {
            this.FileCenterServer._DisposeSafe();


            StartupHelper._DisposeSafe();
        });
    }
}
