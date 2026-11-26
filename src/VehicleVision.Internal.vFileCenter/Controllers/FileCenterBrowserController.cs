// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using System.Net;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

using VehicleVision.Internal.Cores.Web;
using VehicleVision.Internal.Cores.Helper.Web;
using static VehicleVision.Internal.Cores.Globals.Web;


using VehicleVision.Internal.vFileCenter;
using VehicleVision.Internal.vFileCenter.Models;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[Route(FileCenterConsts.FileBrowserDownloadHttpDir + "/{*path}")]
public class FileCenterBrowserController : Controller
{
    public async Task<IActionResult> Index([FromServices] Server server, [FromServices] IDataProtectionProvider protection)
    {
        string fullpath = Request._GetRequestPathAndQueryString();

        if (fullpath._TryTrimStartWith(out string path, StringComparison.OrdinalIgnoreCase, FileCenterConsts.FileBrowserDownloadHttpDir) == false)
        {
            return new ContentResult { Content = "Invalid URL", ContentType = "text/plain", StatusCode = 404 };
        }
        else
        {
            string? id = path.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!Request.Headers.ContainsKey("Authorization") && id is { Length: > 0 } &&
                DownloadInvitationController.ReadCredential(Request, protection, id) is string credential)
                Request.Headers.Authorization = "Basic " + credential;

            HttpResult result = await server.ProcessFileBrowserRequestAsync(
                HttpContext.Connection.RemoteIpAddress._UnmapIPv4()!,
                HttpContext.Connection.RemotePort,
                Request._GetRequestPathAndQueryString(),
                Request, Response,
                this._GetRequestCancellationToken());

            return result.GetHttpActionResult();
        }
    }
}
