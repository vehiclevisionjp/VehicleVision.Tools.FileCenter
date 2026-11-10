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
using System.Threading;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[AutoValidateAntiforgeryToken]
public class DeleteController : Controller
{
    readonly Server Server;

    public DeleteController(Server server)
    {
        this.Server = server;
    }

    [HttpGet]
    public IActionResult Index()
    {
        DeleteForm delete = new DeleteForm();

        return View("Index", delete);
    }

    [HttpPost]
    public async Task<IActionResult> IndexAsync([FromForm] DeleteForm delete, CancellationToken cancel)
    {
        bool authed = User.IsInRole(Services.DriveAccess.Administrator);

        if (delete.Force && authed == false && delete.Code._IsEmpty())
        {
            throw new CoresException("強制削除機能がチェックされていますが、システム管理者モードでログインしていません。ページ上部の「システム設定」ボタンをクリックして、システム管理者モードでログインしてから続行してください。");
        }

        await this.Server.DeleteAsync(DtOffsetNow, Request.HttpContext.Connection.RemoteIpAddress._UnmapIPv4()!.ToString(), delete.Url._NonNullTrim(), delete.Code._NonNullTrim(), delete.Force, cancel);

        return View("Result", delete);
    }
}
