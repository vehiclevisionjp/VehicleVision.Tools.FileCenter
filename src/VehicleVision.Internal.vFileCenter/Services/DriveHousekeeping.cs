// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed class DriveHousekeeping(IDbContextFactory<DriveDbContext> factory, ILogger<DriveHousekeeping> logger, DrivePasskeySettings passkeys, IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var db = await factory.CreateDbContextAsync(stoppingToken);
                    var now = DateTime.UtcNow;
                    await db.ImportJobs.Where(x => x.ExpiresUtc <= now || x.AppliedUtc != null).ExecuteDeleteAsync(stoppingToken);
                    await db.SamlRequests.Where(x => x.ExpiresUtc <= now).ExecuteDeleteAsync(stoppingToken);
                    await db.SamlReplays.Where(x => x.ExpiresUtc <= now).ExecuteDeleteAsync(stoppingToken);
                    if (passkeys.Enabled) await db.PasskeyCeremonies.Where(x => x.ExpiresUtc <= now).ExecuteDeleteAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning("Expired authentication data cleanup failed ({ErrorType}).", ex.GetType().Name); }

                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var trash = scope.ServiceProvider.GetRequiredService<DriveTrash>();
                    await trash.PurgeExpiredAsync(stoppingToken);
                    await trash.DeletePendingObjectsAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning("Trash cleanup failed ({ErrorType}).", ex.GetType().Name); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

