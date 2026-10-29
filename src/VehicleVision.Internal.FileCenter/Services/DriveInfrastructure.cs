// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;

namespace VehicleVision.Internal.FileCenter.Services;

public sealed record DriveInfrastructureSettings
{
    public string DatabaseProvider { get; init; } = "SQLite";
    public string DatabaseConnectionString { get; init; } = "";
    public string SessionProvider { get; init; } = "Inproc";
    public string RedisConfiguration { get; init; } = "localhost:6379";
    public string RedisInstanceName { get; init; } = "VehicleVision.FileCenter:";
    public string FileStoragePath { get; init; } = "";
    public string DataProtectionCertificatePath { get; init; } = "";
    public string DataProtectionCertificatePassword { get; init; } = "";

    public static DriveInfrastructureSettings Load(DrivePaths paths)
    {
        var path = Path.Combine(paths.IdentityDirectory, "Infrastructure.json");
        var value = File.Exists(path) ? JsonSerializer.Deserialize<DriveInfrastructureSettings>(File.ReadAllText(path)) ?? new() : new();
        static string Env(string name, string fallback) => Environment.GetEnvironmentVariable("FILECENTER_" + name) ?? fallback;
        return value with
        {
            DatabaseProvider = Env("DATABASE_PROVIDER", value.DatabaseProvider),
            DatabaseConnectionString = Env("DATABASE_CONNECTION_STRING", value.DatabaseConnectionString),
            SessionProvider = Env("SESSION_PROVIDER", value.SessionProvider),
            RedisConfiguration = Env("REDIS_CONFIGURATION", value.RedisConfiguration),
            RedisInstanceName = Env("REDIS_INSTANCE_NAME", value.RedisInstanceName),
            FileStoragePath = Env("FILE_STORAGE_PATH", value.FileStoragePath),
            DataProtectionCertificatePath = Env("DATA_PROTECTION_CERTIFICATE_PATH", value.DataProtectionCertificatePath),
            DataProtectionCertificatePassword = Env("DATA_PROTECTION_CERTIFICATE_PASSWORD", value.DataProtectionCertificatePassword)
        };
    }

    public void ConfigureDatabase(DbContextOptionsBuilder builder, DrivePaths paths)
    {
        if (DatabaseProvider.Equals("SQLite", StringComparison.OrdinalIgnoreCase))
            builder.UseSqlite(string.IsNullOrWhiteSpace(DatabaseConnectionString) ? new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = paths.DatabaseFile, ForeignKeys = true }.ToString() : DatabaseConnectionString);
        else if (DatabaseProvider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(DatabaseConnectionString)) throw new ArgumentException("SQL Serverの接続文字列を設定してください。");
            builder.UseSqlServer(DatabaseConnectionString);
        }
        else throw new ArgumentException("DatabaseProviderにはSQLiteまたはSqlServerを指定してください。");
    }

    public void AddCache(IServiceCollection services)
    {
        if (SessionProvider.Equals("Inproc", StringComparison.OrdinalIgnoreCase)) services.AddDistributedMemoryCache();
        else if (SessionProvider.Equals("Redis", StringComparison.OrdinalIgnoreCase))
            services.AddStackExchangeRedisCache(options => { options.Configuration = RedisConfiguration; options.InstanceName = RedisInstanceName; });
        else throw new ArgumentException("SessionProviderにはInprocまたはRedisを指定してください。");
    }
}

public sealed class DriveTicketStore(IDistributedCache cache, IDataProtectionProvider protection) : ITicketStore
{
    private IDataProtector Protector => protection.CreateProtector("DriveAuthenticationTicket.v1");
    private const string Prefix = "AuthenticationTicket:";
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        await RenewAsync(key, ticket);
        return key;
    }
    public Task RenewAsync(string key, AuthenticationTicket ticket)
        => cache.SetAsync(Prefix + key, Protector.Protect(TicketSerializer.Default.Serialize(ticket)), new DistributedCacheEntryOptions { AbsoluteExpiration = ticket.Properties.ExpiresUtc ?? DateTimeOffset.UtcNow.AddHours(8) });
    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var bytes = await cache.GetAsync(Prefix + key);
        if (bytes == null) return null;
        try
        {
            var ticket = TicketSerializer.Default.Deserialize(Protector.Unprotect(bytes));
            if (ticket?.Properties.ExpiresUtc is { } expires && expires <= DateTimeOffset.UtcNow) { await RemoveAsync(key); return null; }
            return ticket;
        }
        catch (System.Security.Cryptography.CryptographicException) { await RemoveAsync(key); return null; }
    }
    public Task RemoveAsync(string key) => cache.RemoveAsync(Prefix + key);
}
