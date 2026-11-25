// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[AllowAnonymous]
public sealed class NavigationErrorController : Controller
{
    [HttpGet("/NavigationError/{status:int}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Show(int status)
    {
        if (HttpContext.Features.Get<IStatusCodeReExecuteFeature>() is null) return NotFound();
        if (status != StatusCodes.Status404NotFound) return StatusCode(status);

        Response.StatusCode = status;
        return View("NotFound");
    }
}
