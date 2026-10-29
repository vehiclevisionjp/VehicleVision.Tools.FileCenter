// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.FileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

// IPA Cores.NET
// 
// Copyright (c) 2018-2019 IPA CyberLab.
// Copyright (c) 2003-2018 Daiyuu Nobori.
// Copyright (c) 2013-2018 SoftEther VPN Project, University of Tsukuba, Japan.
// All Rights Reserved.
// 
// License: The Apache License, Version 2.0
// https://www.apache.org/licenses/LICENSE-2.0
// 
// THIS SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
// 
// THIS SOFTWARE IS DEVELOPED IN JAPAN, AND DISTRIBUTED FROM JAPAN, UNDER
// JAPANESE LAWS. YOU MUST AGREE IN ADVANCE TO USE, COPY, MODIFY, MERGE, PUBLISH,
// DISTRIBUTE, SUBLICENSE, AND/OR SELL COPIES OF THIS SOFTWARE, THAT ANY
// JURIDICAL DISPUTES WHICH ARE CONCERNED TO THIS SOFTWARE OR ITS CONTENTS,
// AGAINST US (IPA CYBERLAB, DAIYUU NOBORI, SOFTETHER VPN PROJECT OR OTHER
// SUPPLIERS), OR ANY JURIDICAL DISPUTES AGAINST US WHICH ARE CAUSED BY ANY KIND
// OF USING, COPYING, MODIFYING, MERGING, PUBLISHING, DISTRIBUTING, SUBLICENSING,
// AND/OR SELLING COPIES OF THIS SOFTWARE SHALL BE REGARDED AS BE CONSTRUED AND
// CONTROLLED BY JAPANESE LAWS, AND YOU MUST FURTHER CONSENT TO EXCLUSIVE
// JURISDICTION AND VENUE IN THE COURTS SITTING IN TOKYO, JAPAN. YOU MUST WAIVE
// ALL DEFENSES OF LACK OF PERSONAL JURISDICTION AND FORUM NON CONVENIENS.
// PROCESS MAY BE SERVED ON EITHER PARTY IN THE MANNER AUTHORIZED BY APPLICABLE
// LAW OR COURT RULE.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

using VehicleVision.Internal.Cores.Web;
using VehicleVision.Internal.Cores.Helper.Web;
using static VehicleVision.Internal.Cores.Globals.Web;
using System.Reflection;

namespace VehicleVision.Internal.Cores.Web;

// AspNetLib の機能を識別する bit スイッチ。各 Controller クラスの [AspNetLibFeature] 属性としてメンバを記述すること
[Flags]
public enum AspNetLibFeatures : long
{
    None = 0,
    Any = 1,
    EasyCookieAuth = 2,

}

// [AspNetLibFeature] 属性の実装
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
public class AspNetLibFeatureAttribute : Attribute
{
    public AspNetLibFeatures FeatureSwitch { get; }

    public AspNetLibFeatureAttribute(AspNetLibFeatures featureSwitch = AspNetLibFeatures.None)
    {
        this.FeatureSwitch = featureSwitch;
    }
}

// AspNetLib から必要なクラスだけを ASP.NET MVC に登録する処理の実装
public class AspNetLibControllersProvider : IApplicationFeatureProvider<ControllerFeature>
{
    public AspNetLib Lib { get; }

    public AspNetLibControllersProvider(AspNetLib lib)
    {
        this.Lib = lib;
    }

    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        Assembly asm = Lib.ThisAssembly;

        // AspNetLib に含まれているすべてのクラスに関して、AspNetLibFeatureAttribute が付いているものでかつビットが一致するもののみを追加する
        asm.GetTypes()
            .Where(x => Lib.EnabledFeatures.Bit(x.GetCustomAttribute<AspNetLibFeatureAttribute>()?.FeatureSwitch ?? (AspNetLibFeatures)long.MaxValue))
            ._DoForEach(x => feature.Controllers.Add(x.GetTypeInfo()));
    }
}

public class AspNetLib
{
    public readonly Assembly ThisAssembly = typeof(AspNetLib).Assembly;
    public AspNetLibFeatures EnabledFeatures { get; }

    public AspNetLib(AspNetLibFeatures features)
    {
        EnabledFeatures = features | AspNetLibFeatures.Any;
    }
    public IMvcBuilder ConfigureAspNetLibMvc(IMvcBuilder mvc)
    {
        // MVC の設定
        mvc = mvc.AddViewOptions(opt => opt.HtmlHelperOptions.ClientValidationEnabled = false);

        // Razor views are compiled at build time. Use dotnet watch for development.

        mvc = mvc.ConfigureApplicationPartManager(apm =>
        {
            List<ApplicationPart> removesList = new List<ApplicationPart>();

            apm.ApplicationParts.OfType<AssemblyPart>().Where(x => x.Assembly.Equals(ThisAssembly))._DoForEach(x => removesList.Add(x));

            removesList.ForEach(x => apm.ApplicationParts.Remove(x));

            apm.FeatureProviders.Add(new AspNetLibControllersProvider(this));
        });

        return mvc;
    }

}
