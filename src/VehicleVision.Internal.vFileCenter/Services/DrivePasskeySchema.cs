// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
namespace VehicleVision.Internal.vFileCenter.Services;

public static class DrivePasskeySchema
{
    // Read-only preflight. Existing databases are upgraded only by reviewed operator SQL.
    public static async Task AssertReadyAsync(DriveDbContext db)
    {
        var connection = db.Database.GetDbConnection(); var close = connection.State != ConnectionState.Open;
        try
        {
            if (close) await connection.OpenAsync();
            await using (var columns = connection.CreateCommand())
            {
                columns.CommandText = "SELECT Id, RevokedUtc FROM TicketRevocations WHERE 1=0; SELECT CredentialId, UserId, Data FROM AspNetUserPasskeys WHERE 1=0; SELECT Id, Purpose, UserId, SessionHash, BrowserHash, StampHash, CredentialHash, ProtectedState, CreatedUtc, ExpiresUtc FROM PasskeyCeremonies WHERE 1=0;";
                await using var reader = await columns.ExecuteReaderAsync();
                while (await reader.NextResultAsync()) { }
            }
            bool globalKey;
            await using var key = connection.CreateCommand();
            if (db.Database.IsSqlite())
            {
                key.CommandText = "PRAGMA table_info('AspNetUserPasskeys')";
                await using var reader = await key.ExecuteReaderAsync(); var primary = 0; var credentialPrimary = false;
                while (await reader.ReadAsync()) if (reader.GetInt32(5) > 0) { primary++; credentialPrimary |= reader.GetString(1) == "CredentialId"; }
                globalKey = primary == 1 && credentialPrimary;
            }
            else if (db.Database.IsSqlServer())
            {
                key.CommandText = "SELECT COUNT(*) FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'AspNetUserPasskeys') AND k.type='PK' AND (SELECT COUNT(*) FROM sys.index_columns i WHERE i.object_id=k.parent_object_id AND i.index_id=k.unique_index_id AND i.key_ordinal>0)=1 AND EXISTS(SELECT 1 FROM sys.index_columns i JOIN sys.columns c ON c.object_id=i.object_id AND c.column_id=i.column_id WHERE i.object_id=k.parent_object_id AND i.index_id=k.unique_index_id AND i.key_ordinal=1 AND c.name=N'CredentialId')";
                globalKey = Convert.ToInt32(await key.ExecuteScalarAsync()) == 1;
            }
            else throw new InvalidOperationException("Passkeys support only SQLite or SQL Server.");
            if (!globalKey) throw new InvalidOperationException("Passkey credential IDs must have an application-global primary key.");
        }
        catch (DbException) { throw new InvalidOperationException("Passkey schema is missing or incompatible. Review docs/passkeys.md and the additive migration before enabling."); }
        finally { if (close) await connection.CloseAsync(); }
    }
}
