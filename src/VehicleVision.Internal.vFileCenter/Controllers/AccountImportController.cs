// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualBasic.FileIO;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Controllers;

[Authorize(Roles = DriveAccess.Administrator), AutoValidateAntiforgeryToken]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountImportController(DriveAccountImport importer) : Controller
{
    [HttpGet]
    public IActionResult Index() => View();

    [HttpGet]
    public IActionResult Template()
    {
        var csv = "userName,email,displayName,password,samlSubject,groups,requireTotp,disabled\r\nuser001,user001@example.com,表示名,,user001@example.com,開発;営業,true,false\r\n";
        return File(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", "account-import-template.csv");
    }

    [HttpPost, RequestSizeLimit(2097152)]
    public async Task<IActionResult> Preview(IFormFile? csv, bool updateExisting, CancellationToken cancel)
    {
        try
        {
            if (csv == null || csv.Length == 0 || csv.Length > 2097152) throw new ArgumentException("2MB以内のUTF-8 CSVを指定してください。");
            using var reader = new StreamReader(csv.OpenReadStream(), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            return View(await importer.PreviewAsync(reader, User.FindFirstValue(ClaimTypes.NameIdentifier)!, updateExisting, cancel));
        }
        catch (Exception ex) when (ex is ArgumentException or MalformedLineException or DecoderFallbackException)
        {
            ModelState.AddModelError("", ex is DecoderFallbackException ? "CSVをUTF-8で保存し直してください。" : ex.Message);
            return View("Index");
        }
    }

    [HttpPost]
    public async Task<IActionResult> Apply(Guid id, CancellationToken cancel)
    {
        try
        {
            var result = await importer.ApplyAsync(id, User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancel);
            TempData["DriveMessage"] = $"CSV取り込み: 新規{result.Created}件、更新{result.Updated}件、スキップ{result.Skipped}件。";
            return RedirectToAction("Index", "Administration");
        }
        catch (Exception ex) when (ex is ArgumentException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            TempData["DriveError"] = "CSVを適用できませんでした。変更は取り消しました。入力内容を確認してプレビューをやり直してください。";
            return RedirectToAction(nameof(Index));
        }
    }
}
