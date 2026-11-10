// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

using VehicleVision.Internal.Cores.Web;
using VehicleVision.Internal.Cores.Helper.Web;
using static VehicleVision.Internal.Cores.Globals.Web;


using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;

using VehicleVision.Internal.vFileCenter;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[AutoValidateAntiforgeryToken]
[Authorize(Roles = Services.DriveAccess.Administrator)]
public class AppSettingsController : Controller
{
    readonly Server Server;

    public AppSettingsController(Server server)
    {
        this.Server = server;
    }

    // 編集ページの表示
    [HttpGet]
    public IActionResult Index()
    {
        AppSettings appSettings = Server.DbSnapshot;

        return View("Index", appSettings);
    }

    // 編集ページのボタンのクリック
    [HttpPost]
    public IActionResult Index([FromForm] AppSettings appSettings)
    {
        if (ModelState.IsValid == false)
        {
            return View("Index", appSettings);
        }

        lock (Server.DbLock)
        {
            var db = Server.Db;

            db.PIN = appSettings.PIN;
            db.UploadNumLimit = appSettings.UploadNumLimit;
            db.UploadSizeLimit = appSettings.UploadSizeLimit;
            db.WebSiteTitle = appSettings.WebSiteTitle;
            db.SmtpHostname = appSettings.SmtpHostname;
            db.SmtpPort = appSettings.SmtpPort;
            db.SmtpUsername = appSettings.SmtpUsername;
            db.SmtpPassword = appSettings.SmtpPassword;
            db.SmtpFrom = appSettings.SmtpFrom;
            db.SmtpUseSsl = appSettings.SmtpUseSsl;

            db.Normalize();
        }

        return Redirect("/");
    }
}
