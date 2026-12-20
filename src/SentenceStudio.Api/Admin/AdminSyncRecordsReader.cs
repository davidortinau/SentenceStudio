using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Admin;

/// <summary>
/// What the device sync protocol records (docs/sync-contract.md, "Server side"), for the admin sync
/// pages: the applied changes each device pushed ("SyncAppliedChange"), the learner's change counter
/// ("SyncOwnerVersion") and change log ("SyncChange"). Ids, kinds, numbers and times only; every
/// per-learner query filters by the learner id it is given. The tables exist only on PostgreSQL
/// (raw-SQL migrations, no model), so another provider reads nothing.
/// </summary>
internal static class AdminSyncRecordsReader
{
    internal const int RecentLimit = 50;

    internal sealed record LearnerRecords(
        IReadOnlyList<AdminSyncDevice> Devices,
        long? ChangeCounter,
        IReadOnlyList<AdminSyncRecentChange> RecentChanges,
        IReadOnlyList<AdminSyncRecentPush> RecentPushes);

    internal sealed record AppRecords(long DevicesSeen, long LearnersSyncing, DateTime? LastPushUtc);

    public static async Task<LearnerRecords> ReadLearnerAsync(ApplicationDbContext db, string learnerId,
        CancellationToken cancellationToken)
    {
        if (!db.Database.IsNpgsql())
            return new LearnerRecords([], null, [], []);

        var connection = db.Database.GetDbConnection();
        var opened = await OpenAsync(connection, cancellationToken);
        try
        {
            var devices = await QueryAsync(connection, """
                SELECT "DeviceId", min("AppliedAt"), max("AppliedAt"), count(*)
                FROM "SyncAppliedChange" WHERE "OwnerId" = @owner
                GROUP BY "DeviceId" ORDER BY max("AppliedAt") DESC LIMIT @limit
                """, r => new AdminSyncDevice(r.GetString(0), Utc(r.GetDateTime(1)), Utc(r.GetDateTime(2)),
                    r.GetInt64(3)), cancellationToken, ("owner", learnerId), ("limit", RecentLimit));
            var counter = (await QueryAsync(connection,
                """SELECT "Version" FROM "SyncOwnerVersion" WHERE "OwnerId" = @owner""",
                r => (long?)r.GetInt64(0), cancellationToken, ("owner", learnerId))).SingleOrDefault();
            var changes = await QueryAsync(connection, """
                SELECT "TableName", "RowId", "Version", "Deleted"
                FROM "SyncChange" WHERE "OwnerId" = @owner ORDER BY "Version" DESC LIMIT @limit
                """, r => new AdminSyncRecentChange(r.GetString(0), r.GetString(1), r.GetInt64(2),
                    r.GetBoolean(3)), cancellationToken, ("owner", learnerId), ("limit", RecentLimit));
            var pushes = await QueryAsync(connection, """
                SELECT "DeviceId", "Kind", "AppliedAt"
                FROM "SyncAppliedChange" WHERE "OwnerId" = @owner ORDER BY "AppliedAt" DESC LIMIT @limit
                """, r => new AdminSyncRecentPush(r.GetString(0), r.GetString(1), Utc(r.GetDateTime(2))),
                cancellationToken, ("owner", learnerId), ("limit", RecentLimit));
            return new LearnerRecords(devices, counter, changes, pushes);
        }
        finally
        {
            if (opened)
                await connection.CloseAsync();
        }
    }

    public static async Task<AppRecords> ReadAppAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        if (!db.Database.IsNpgsql())
            return new AppRecords(0, 0, null);

        var connection = db.Database.GetDbConnection();
        var opened = await OpenAsync(connection, cancellationToken);
        try
        {
            return (await QueryAsync(connection, """
                SELECT count(DISTINCT "DeviceId"), count(DISTINCT "OwnerId"), max("AppliedAt")
                FROM "SyncAppliedChange"
                """, r => new AppRecords(r.GetInt64(0), r.GetInt64(1),
                    r.GetValue(2) is DateTime last ? Utc(last) : null), cancellationToken)).Single();
        }
        finally
        {
            if (opened)
                await connection.CloseAsync();
        }
    }

    private static async Task<bool> OpenAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State == ConnectionState.Open)
            return false;
        await connection.OpenAsync(cancellationToken);
        return true;
    }

    private static async Task<List<T>> QueryAsync<T>(DbConnection connection, string sql,
        Func<DbDataReader, T> map, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            rows.Add(map(reader));
        return rows;
    }

    // timestamptz reads back as UTC, or as local time under the legacy Npgsql switch.
    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
