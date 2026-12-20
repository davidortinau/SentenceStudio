using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Shared.Migrations;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Migrations;

/// <summary>
/// DropCoreSyncTracking on a database provisioned as CoreSync's PostgreSQL provider did it: every
/// CoreSync table, trigger and function goes, every learner row stays, and the device sync
/// protocol's change log keeps recording. Skips without a scratch server
/// (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class DropCoreSyncTrackingPostgresTests
{
    private const string PreviousMigration = "20261220150000_AddSyncChangeTimeTriggers";

    [ApplicationOperationPostgresFact]
    public async Task The_migration_removes_every_coresync_object_and_keeps_the_learners_rows()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("drop_coresync", migrate: false);
        var learner = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        await using (var connection = new NpgsqlConnection(harness.ConnectionString))
        {
            await connection.OpenAsync();
            await ProvisionLikeCoreSyncAsync(connection);
            (await CoreSyncTriggersAsync(connection)).Should().HaveCount(DropCoreSyncTracking.TrackedTables.Length * 3);
        }

        await using (var db = harness.NewContext())
        {
            db.UserProfiles.Add(new UserProfile { Id = learner, Name = "A", TargetLanguage = "Korean", NativeLanguage = "English" });
            await db.SaveChangesAsync();
        }

        await using (var connection = new NpgsqlConnection(harness.ConnectionString))
        {
            await connection.OpenAsync();
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM __core_sync_ct")).Should().Be(1L);
        }

        await using (var db = harness.NewContext())
        {
            await db.Database.MigrateAsync();
        }

        await using (var connection = new NpgsqlConnection(harness.ConnectionString))
        {
            await connection.OpenAsync();
            (await CoreSyncTriggersAsync(connection)).Should().BeEmpty();
            (await ScalarAsync(connection, """
                SELECT COUNT(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                WHERE n.nspname = current_schema() AND p.proname LIKE '\_\_%\_ct\_%\_\_'
                """)).Should().Be(0L);
            (await ScalarAsync(connection, """
                SELECT COUNT(*) FROM information_schema.tables
                WHERE table_schema = current_schema() AND table_name LIKE '\_\_core\_sync%'
                """)).Should().Be(0L);
            (await ScalarAsync(connection, """SELECT COUNT(*) FROM "UserProfile" WHERE "Id" = @id""", learner))
                .Should().Be(1L);
            (await ScalarAsync(connection, """
                SELECT COUNT(*) FROM pg_trigger WHERE tgname = 'sync_change_log' AND tgrelid = '"UserProfile"'::regclass
                """)).Should().Be(1L);
        }

        // With a trigger left behind and its function gone, this write would fail.
        await using (var db = harness.NewContext())
        {
            var profile = await db.UserProfiles.SingleAsync(p => p.Id == learner);
            profile.Name = "B";
            await db.SaveChangesAsync();
        }

        await using (var connection = new NpgsqlConnection(harness.ConnectionString))
        {
            await connection.OpenAsync();
            (await ScalarAsync(connection, """SELECT COUNT(*) FROM "SyncChange" WHERE "RowId" = @id""", learner))
                .Should().BeGreaterThan(0L);
        }
    }

    // The objects PostgreSQLSyncProvider (CoreSync.PostgreSQL 0.1.129-local3) created:
    // InitializeStoreAsync's three tables and indexes, and SetupTableForFullChangeDetection's
    // unquoted trigger and function per operation. The trigger bodies are reduced to the insert
    // into the change table; their names and owners are the provider's.
    private static async Task ProvisionLikeCoreSyncAsync(NpgsqlConnection connection)
    {
        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS __core_sync_ct
            (id BIGSERIAL PRIMARY KEY, tbl TEXT NOT NULL, op CHAR(1) NOT NULL, pk_integer BIGINT NULL, pk_text TEXT NULL, pk_bytea BYTEA NULL, src TEXT NULL);
            CREATE INDEX IF NOT EXISTS __core_sync_ct_pk_integer_index ON __core_sync_ct(pk_integer);
            CREATE INDEX IF NOT EXISTS __core_sync_ct_pk_text_index ON __core_sync_ct(pk_text);
            CREATE INDEX IF NOT EXISTS __core_sync_ct_pk_bytea_index ON __core_sync_ct(pk_bytea);
            CREATE TABLE IF NOT EXISTS __core_sync_remote_anchor (id TEXT NOT NULL PRIMARY KEY, local_version BIGINT NULL, remote_version BIGINT NULL);
            CREATE TABLE IF NOT EXISTS __core_sync_local_id (id TEXT NOT NULL PRIMARY KEY);
            INSERT INTO __core_sync_local_id (id) VALUES ('00000000-0000-0000-0000-000000000001');
            """);

        foreach (var table in DropCoreSyncTracking.TrackedTables)
        {
            foreach (var op in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                var lower = op.ToLowerInvariant();
                var row = op == "DELETE" ? "OLD" : "NEW";
                await ExecuteAsync(connection, $"""
                    DROP TRIGGER IF EXISTS __{table}_ct_{lower}__ ON "{table}";
                    CREATE OR REPLACE FUNCTION __{table}_ct_{lower}__()
                    RETURNS TRIGGER AS $$
                    BEGIN
                        INSERT INTO __core_sync_ct (tbl, op, pk_text) VALUES ('{table}', '{op[0]}', {row}."Id"::text);
                        RETURN {row};
                    END;
                    $$ LANGUAGE plpgsql;
                    CREATE TRIGGER __{table}_ct_{lower}__
                        AFTER {op} ON "{table}"
                        FOR EACH ROW
                        EXECUTE FUNCTION __{table}_ct_{lower}__();
                    """);
            }
        }
    }

    private static async Task<List<string>> CoreSyncTriggersAsync(NpgsqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT tgname FROM pg_trigger WHERE NOT tgisinternal AND tgname LIKE '\_\_%\_ct\_%\_\_'
            """;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return names;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static Task<long> ScalarAsync(NpgsqlConnection connection, string sql) =>
        ScalarAsync(connection, sql, []);

    private static Task<long> ScalarAsync(NpgsqlConnection connection, string sql, string id) =>
        ScalarAsync(connection, sql, [new NpgsqlParameter("id", id)]);

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql, NpgsqlParameter[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddRange(parameters);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
