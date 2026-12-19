// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VehicleVision.Internal.vFileCenter.Services;

// Capture managed samples only. Never enable request, SQL, exception or heap providers.
internal sealed class CpuProfileService(ILogger<CpuProfileService> logger) : BackgroundService
{
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var directory = Path.Combine(FileCenterHosting.DataRoot!, "Diagnostics", "Cpu");
        using var process = Process.GetCurrentProcess();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            Directory.CreateDirectory(directory);
            // Validate that the worker can open its own diagnostics pipe; discard the probe.
            await SampleAsync(Stream.Null, TimeSpan.FromSeconds(1), stoppingToken);
            logger.LogWarning("vFileCenter CPU sampling armed (5 s window, 0.8 CPU cores, 10 s capture).");
            while (!stoppingToken.IsCancellationRequested)
            {
                var before = process.TotalProcessorTime;
                var start = Stopwatch.GetTimestamp();
                await Task.Delay(Interval, stoppingToken);
                var elapsed = Stopwatch.GetElapsedTime(start);
                if ((process.TotalProcessorTime - before).TotalSeconds < elapsed.TotalSeconds * 0.8) continue;

                try
                {
                    await CaptureAsync(directory, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("CPU capture failed ({ErrorType}).", ex.GetType().Name);
                }
                await Task.Delay(Cooldown, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogWarning("CPU sampling disabled ({ErrorType}).", ex.GetType().Name);
        }
    }

    async Task CaptureAsync(string directory, CancellationToken token)
    {
        var name = $"vfc-cpu-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}.nettrace";
        var path = Path.Combine(directory, name);
        var temp = path + ".partial";
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                await SampleAsync(output, TimeSpan.FromSeconds(10), token);
            File.Move(temp, path);
            logger.LogWarning("CPU sample saved: {TraceName}", name);
            foreach (var old in Directory.EnumerateFiles(directory, "vfc-cpu-*.nettrace")
                         .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(3))
                File.Delete(old);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    static async Task SampleAsync(Stream output, TimeSpan duration, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(duration + TimeSpan.FromSeconds(20));
        var client = new DiagnosticsClient(Environment.ProcessId);
        var provider = new EventPipeProvider("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational);
        using var session = await client.StartEventPipeSessionAsync(provider, true, 8, timeout.Token);
        var copy = session.EventStream.CopyToAsync(output, timeout.Token);
        await Task.Delay(duration, timeout.Token);
        await session.StopAsync(timeout.Token);
        await copy;
    }
}
