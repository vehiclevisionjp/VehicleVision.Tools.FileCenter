// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.vFileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

using VehicleVision.Internal.Cores.Web;
using VehicleVision.Internal.Cores.Helper.Web;
using static VehicleVision.Internal.Cores.Globals.Web;


using Microsoft.AspNetCore.Mvc.Razor;

namespace VehicleVision.Internal.vFileCenter.Context;

// VehicleVision.Internal.vFileCenter 用のページコンテキスト
public class PageContext : AspPageContext
{
    public DateTimeOffset Now = DateTimeOffset.Now;

    // サイト名
    public PageContext()
    {
        this.SiteName = FileCenterConsts.DefaultWebSiteTitle;
    }
}

