// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DrivePasskeySettings
{
    public bool Enabled { get; init; }
    public string Origin { get; init; } = "";
    public string RpId { get; init; } = "";
    public static readonly TimeSpan CeremonyLifetime = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan FreshLifetime = TimeSpan.FromMinutes(5);
    public static DrivePasskeySettings Load(DrivePaths paths)
    {
        var file = Path.Combine(paths.IdentityDirectory, "Passkeys.json");
        var value = File.Exists(file) ? JsonSerializer.Deserialize<DrivePasskeySettings>(File.ReadAllText(file)) ?? new() : new();
        value.Validate();
        return value;
    }
    public void Validate()
    {
        if (!Enabled) return;
        if (!Uri.TryCreate(Origin, UriKind.Absolute, out var origin) || origin.Scheme != "https" || origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0 || origin.AbsolutePath != "/" || Origin != origin.GetLeftPart(UriPartial.Authority)
            || !string.Equals(RpId, origin.IdnHost, StringComparison.Ordinal) || Uri.CheckHostName(RpId) != UriHostNameType.Dns)
            throw new InvalidOperationException("Passkeys require an explicit canonical HTTPS origin and its exact DNS RP host.");
    }
    public bool AllowsRequest(HttpContext context) => Enabled
        && string.Equals(context.Request.Scheme + "://" + context.Request.Host.Value, Origin, StringComparison.Ordinal)
        && (context.Request.Headers.TryGetValue("Origin", out var origin) ? origin.Count == 1 && origin[0] == Origin : !HttpMethods.IsPost(context.Request.Method));
    public void Configure(IdentityPasskeyOptions options)
    {
        options.ServerDomain = Enabled ? RpId : "disabled.invalid";
        options.UserVerificationRequirement = "required";
        options.ResidentKeyRequirement = "required";
        options.AuthenticatorTimeout = CeremonyLifetime;
        options.ValidateOrigin = context => System.Threading.Tasks.ValueTask.FromResult(Enabled && context.Origin == Origin && !context.CrossOrigin && context.TopOrigin is null && AllowsRequest(context.HttpContext));
    }
}
