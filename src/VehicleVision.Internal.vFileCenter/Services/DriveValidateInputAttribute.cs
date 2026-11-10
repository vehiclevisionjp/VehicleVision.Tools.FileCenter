// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace VehicleVision.Internal.vFileCenter.Services;

// Invalid nullable GUIDs must not silently become the root folder.
public sealed class DriveValidateInputAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
            context.Result = new BadRequestObjectResult("入力形式が正しくありません。画面を開き直して操作してください。");
    }
}
