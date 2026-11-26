// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using VehicleVision.Internal.vFileCenter.Data;

namespace VehicleVision.Internal.vFileCenter.Services;

public sealed record DriveInfrastructureSettings
{
    public string DatabaseProvider { get; init; } = "SQLite";
    public string DatabaseConnectionString { get; init; } = "";
    public string SessionProvider { get; init; } = "Inproc";
    public string RedisConfiguration { get; init; } = "localhost:6379";
    public string RedisInstanceName { get; init; } = "VehicleVision.FileCenter:";
    public string FileStorageProvider { get; init; } = "Local";
    public string BlobServiceUri { get; init; } = "";
    public string BlobContainerName { get; init; } = "filecenter";
    public string BlobPrefix { get; init; } = "";
    public string BlobConnectionString { get; init; } = "";
    public string BlobManagedIdentityClientId { get; init; } = "";
    public string FileStoragePath { get; init; } = "";
    public string DataProtectionCertificateThumbprint { get; init; } = "";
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
            FileStorageProvider = Env("FILE_STORAGE_PROVIDER", value.FileStorageProvider),
            BlobServiceUri = Env("BLOB_SERVICE_URI", value.BlobServiceUri),
            BlobContainerName = Env("BLOB_CONTAINER_NAME", value.BlobContainerName),
            BlobPrefix = Env("BLOB_PREFIX", value.BlobPrefix),
            BlobConnectionString = Env("BLOB_CONNECTION_STRING", value.BlobConnectionString),
            BlobManagedIdentityClientId = Env("BLOB_MANAGED_IDENTITY_CLIENT_ID", value.BlobManagedIdentityClientId),
            FileStoragePath = Env("FILE_STORAGE_PATH", value.FileStoragePath),
            DataProtectionCertificateThumbprint = Env("DATA_PROTECTION_CERTIFICATE_THUMBPRINT", value.DataProtectionCertificateThumbprint),
            DataProtectionCertificatePath = Env("DATA_PROTECTION_CERTIFICATE_PATH", value.DataProtectionCertificatePath),
            DataProtectionCertificatePassword = Env("DATA_PROTECTION_CERTIFICATE_PASSWORD", value.DataProtectionCertificatePassword)
        };
    }

    public void ValidateForHosting(bool appService)
    {
        bool file = !string.IsNullOrWhiteSpace(DataProtectionCertificatePath);
        bool store = !string.IsNullOrWhiteSpace(DataProtectionCertificateThumbprint);
        if (file && store) throw new ArgumentException("Choose a Data Protection certificate path or thumbprint, not both.");
        if (appService && !file && !store) throw new InvalidOperationException("App Service requires a Data Protection certificate. Configure FILECENTER_DATA_PROTECTION_CERTIFICATE_THUMBPRINT or a PFX path before startup.");
        if (store)
        {
            string value = DataProtectionCertificateThumbprint.Replace(" ", "");
            if (value.Length != 40 || !System.Linq.Enumerable.All(value, char.IsAsciiHexDigit)) throw new ArgumentException("Invalid Data Protection certificate thumbprint.");
        }
    }

    internal X509Certificate2 LoadDataProtectionCertificateFromStore()
    {
        string thumbprint = DataProtectionCertificateThumbprint.Replace(" ", "");
        var now = DateTime.Now;
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            using var store = new X509Store(StoreName.My, location);
            try
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            }
            catch (CryptographicException)
            {
                continue;
            }

            // An explicitly pinned encryption certificate does not need a public trust chain.
            foreach (var certificate in store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false))
            {
                if (certificate.NotBefore <= now && certificate.NotAfter > now && certificate.HasPrivateKey)
                {
                    using var rsa = certificate.GetRSAPrivateKey();
                    if (rsa != null) return certificate;
                }
                certificate.Dispose();
            }
        }
        throw new InvalidOperationException("The configured Data Protection certificate must be installed, currently valid and have an RSA private key.");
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

public sealed class DriveTicketStore(IDistributedCache cache, IDataProtectionProvider protection, IDbContextFactory<DriveDbContext>? factory = null, DrivePasskeySettings? passkeys = null) : ITicketStore
{
    private IDataProtector Protector => protection.CreateProtector("DriveAuthenticationTicket.v1");
    private const string Prefix = "AuthenticationTicket:";
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        await RenewAsync(key, ticket);
        return key;
    }
    // The cache is not authoritative for revocation. A delayed sliding renewal may race logout,
    // including on another instance. Permanent DB tombstones make those bytes unusable.
    // Once installed, the journal remains authoritative even when the passkey UI is disabled.
    // Legacy databases without the additive table retain their old cache path until reviewed migration.
    private int journalPresent;
    private async Task<bool> JournalActive()
    {
        if (passkeys?.Enabled == true || System.Threading.Volatile.Read(ref journalPresent) == 1) return true;
        // Cache presence only. Absence/outages must not become a permanent legacy fallback
        // when another instance installs the reviewed additive schema.
        if (!await DetectJournal(factory, passkeys)) return false;
        System.Threading.Volatile.Write(ref journalPresent, 1);
        return true;
    }
    private static async Task<bool> DetectJournal(IDbContextFactory<DriveDbContext>? factory, DrivePasskeySettings? passkeys)
    {
        if (passkeys?.Enabled == true) return true;
        if (factory is null) return false;
        await using var db = await factory.CreateDbContextAsync();
        var connection = db.Database.GetDbConnection(); await connection.OpenAsync();
        try
        {
            await using var command = connection.CreateCommand();
            if (db.Database.IsSqlite())
            {
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='TicketRevocations' COLLATE NOCASE";
                return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
            }
            if (!db.Database.IsSqlServer()) throw new InvalidOperationException("Unsupported authentication journal provider.");
            // Metadata visibility can make OBJECT_ID return NULL on denied access. Probe directly:
            // only a genuine invalid-object error is legacy; permission/outage errors propagate.
            command.CommandText = "SELECT TOP(0) Id, RevokedUtc FROM TicketRevocations";
            try { await using var reader = await command.ExecuteReaderAsync(); return true; }
            catch (Microsoft.Data.SqlClient.SqlException error) when (error.Number == 208) { return false; }
        }
        finally { await connection.CloseAsync(); }
    }
    private async Task<bool> Revoked(string key)
    {
        if (!await JournalActive()) return false;
        await using var db = await (factory ?? throw new InvalidOperationException("Passkey session journal requires the database factory.")).CreateDbContextAsync();
        var id = DrivePasskeyCeremonies.Hash(Prefix + key);
        return await db.TicketRevocations.AsNoTracking().AnyAsync(x => x.Id == id);
    }
    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (await Revoked(key)) { await cache.RemoveAsync(Prefix + key); return; }
        await cache.SetAsync(Prefix + key, Protector.Protect(TicketSerializer.Default.Serialize(ticket)), new DistributedCacheEntryOptions { AbsoluteExpiration = ticket.Properties.ExpiresUtc ?? DateTimeOffset.UtcNow.AddHours(8) });
        if (await Revoked(key)) await cache.RemoveAsync(Prefix + key);
    }
    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var bytes = await cache.GetAsync(Prefix + key);
        if (bytes == null || await Revoked(key)) return null;
        try
        {
            var ticket = TicketSerializer.Default.Deserialize(Protector.Unprotect(bytes));
            if (ticket?.Properties.ExpiresUtc is { } expires && expires <= DateTimeOffset.UtcNow) { await RemoveAsync(key); return null; }
            return ticket;
        }
        catch (System.Security.Cryptography.CryptographicException) { await RemoveAsync(key); return null; }
    }
    public async Task RemoveAsync(string key)
    {
        if (await JournalActive())
        {
            await using var db = await (factory ?? throw new InvalidOperationException("Passkey session journal requires the database factory.")).CreateDbContextAsync();
            var id = DrivePasskeyCeremonies.Hash(Prefix + key);
            db.TicketRevocations.Add(new DriveTicketRevocation { Id = id, RevokedUtc = DateTime.UtcNow });
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { if (!await db.TicketRevocations.AsNoTracking().AnyAsync(x => x.Id == id)) throw; }
        }
        // Commit the tombstone BEFORE removing the payload. A later Renew cannot restore authorization.
        await cache.RemoveAsync(Prefix + key);
    }
}
