using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>
/// <see cref="ActivitySessionService"/> on the owner's device database. An activity session is
/// an editable row: each write queues the fields it set, in the same transaction.
/// </summary>
public sealed class DeviceActivitySessionService(
    DeviceDatabases databases, ILogger<DeviceActivitySessionService> logger) : IActivitySessionService
{
    private const string Table = "ActivitySession";

    public async Task<ActivitySession?> GetResumableAsync(string userId, string activityType, string launchContextKey)
    {
        if (string.IsNullOrEmpty(userId))
        {
            logger.LogWarning("GetResumableAsync called with no userId for activity {ActivityType}; none returned.",
                activityType);
            return null;
        }
        var database = await databases.ForOwnerAsync(userId, CancellationToken.None).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(CancellationToken.None).ConfigureAwait(false);
        var rows = await InProgressAsync(connection, null, userId, activityType, launchContextKey).ConfigureAwait(false);
        return rows.FirstOrDefault();
    }

    public async Task<ActivitySession?> SaveSnapshotAsync(
        string userId, string activityType, string launchContextKey, string stateJson)
    {
        if (string.IsNullOrEmpty(userId))
        {
            logger.LogWarning("SaveSnapshotAsync called with no userId for activity {ActivityType}; not saved.",
                activityType);
            return null;
        }
        var now = DateTime.UtcNow;
        var runId = SyncIds.ActivitySession(userId, activityType, launchContextKey);
        var database = await databases.ForOwnerAsync(userId, CancellationToken.None).ConfigureAwait(false);
        // One writer at a time, so the insert-or-revive race the EF service retries cannot happen.
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var inProgress = await InProgressAsync(connection, transaction, userId, activityType, launchContextKey)
                .ConfigureAwait(false);
            var current = inProgress.FirstOrDefault();
            foreach (var older in inProgress.Skip(1))
                await UpdateAsync(connection, transaction, userId, older.Id, now,
                    [("Status", nameof(ActivitySessionStatus.Abandoned)), ("UpdatedAt", now)]).ConfigureAwait(false);
            if (current is not null)
            {
                current.StateJson = stateJson;
                current.UpdatedAt = now;
                current.CompletedAt = null;
                await UpdateAsync(connection, transaction, userId, current.Id, now,
                    [("StateJson", stateJson), ("UpdatedAt", now), ("CompletedAt", null)]).ConfigureAwait(false);
                return current;
            }

            var earlierRun = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                $"SELECT {DeviceQuizRows.SessionColumns} FROM \"ActivitySession\" WHERE \"Id\" = @id",
                DeviceQuizRows.ReadSession, CancellationToken.None, ("@id", runId)).ConfigureAwait(false);
            if (earlierRun is not null)
            {
                if (earlierRun.UserId != userId || earlierRun.ActivityType != activityType
                    || earlierRun.LaunchContextKey != launchContextKey)
                    throw new InvalidOperationException("An activity run ID belongs to a different run.");
                // The finished run's record is kept under its own ID before the shared row restarts.
                var recordId = SyncIds.ActivitySessionRecord(runId, earlierRun.StartedAt);
                var kept = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                    "SELECT \"StateJson\" FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
                    r => r.Str("StateJson"), CancellationToken.None, ("@id", recordId), ("@owner", userId))
                    .ConfigureAwait(false);
                if (kept != earlierRun.StateJson)
                {
                    var record = new ActivitySession
                    {
                        Id = kept is null ? recordId : Guid.NewGuid().ToString(),
                        UserId = earlierRun.UserId,
                        ActivityType = earlierRun.ActivityType,
                        LaunchContextKey = earlierRun.LaunchContextKey,
                        StateJson = earlierRun.StateJson,
                        Status = earlierRun.Status,
                        StartedAt = earlierRun.StartedAt,
                        UpdatedAt = earlierRun.UpdatedAt,
                        CompletedAt = earlierRun.CompletedAt
                    };
                    await InsertAsync(connection, transaction, record, now).ConfigureAwait(false);
                }
                earlierRun.Status = ActivitySessionStatus.InProgress;
                earlierRun.StateJson = stateJson;
                earlierRun.StartedAt = now;
                earlierRun.UpdatedAt = now;
                earlierRun.CompletedAt = null;
                await UpdateAsync(connection, transaction, userId, earlierRun.Id, now,
                [
                    ("Status", nameof(ActivitySessionStatus.InProgress)), ("StateJson", stateJson),
                    ("StartedAt", now), ("UpdatedAt", now), ("CompletedAt", null),
                ]).ConfigureAwait(false);
                return earlierRun;
            }

            var created = new ActivitySession
            {
                Id = runId,
                UserId = userId,
                ActivityType = activityType,
                LaunchContextKey = launchContextKey,
                StateJson = stateJson,
                Status = ActivitySessionStatus.InProgress,
                StartedAt = now,
                UpdatedAt = now
            };
            await InsertAsync(connection, transaction, created, now).ConfigureAwait(false);
            return created;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task CompleteAsync(string userId, string activityType, string launchContextKey)
    {
        if (string.IsNullOrEmpty(userId))
        {
            logger.LogWarning("CompleteAsync called with no userId for activity {ActivityType}; nothing completed.",
                activityType);
            return;
        }
        var database = await databases.ForOwnerAsync(userId, CancellationToken.None).ConfigureAwait(false);
        await database.WriteAsync(async (connection, transaction) =>
        {
            var sessions = await InProgressAsync(connection, transaction, userId, activityType, launchContextKey)
                .ConfigureAwait(false);
            if (sessions.Count == 0)
            {
                logger.LogWarning("CompleteAsync found no in-progress activity session for activity {ActivityType}.",
                    activityType);
                return;
            }
            var now = DateTime.UtcNow;
            foreach (var session in sessions)
                await UpdateAsync(connection, transaction, userId, session.Id, now,
                [
                    ("Status", nameof(ActivitySessionStatus.Completed)), ("CompletedAt", now), ("UpdatedAt", now),
                ]).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task AbandonAsync(string userId, string sessionId)
    {
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(sessionId))
        {
            logger.LogWarning("AbandonAsync called with no userId or session; nothing abandoned.");
            return;
        }
        var database = await databases.ForOwnerAsync(userId, CancellationToken.None).ConfigureAwait(false);
        await database.WriteAsync(async (connection, transaction) =>
        {
            var exists = await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
                CancellationToken.None, ("@id", sessionId), ("@owner", userId)).ConfigureAwait(false);
            if (!exists)
            {
                logger.LogWarning("AbandonAsync called for a missing activity session {SessionId}.", sessionId);
                return;
            }
            var now = DateTime.UtcNow;
            await UpdateAsync(connection, transaction, userId, sessionId, now,
                [("Status", nameof(ActivitySessionStatus.Abandoned)), ("UpdatedAt", now)]).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    // EF orders by UpdatedAt, StartedAt, Id descending; text times can differ in form (EF's and the
    // device's), so the order is taken in memory on parsed values.
    private static async Task<List<ActivitySession>> InProgressAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string userId, string activityType, string launchContextKey)
    {
        var rows = await connection.QueryAsync(transaction,
            $"""
            SELECT {DeviceQuizRows.SessionColumns} FROM "ActivitySession"
            WHERE "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key AND "Status" = @status
            """, DeviceQuizRows.ReadSession, CancellationToken.None,
            ("@owner", userId), ("@type", activityType), ("@key", launchContextKey),
            ("@status", DeviceQuizRows.InProgress)).ConfigureAwait(false);
        return rows.OrderByDescending(row => row.UpdatedAt).ThenByDescending(row => row.StartedAt)
            .ThenByDescending(row => row.Id, StringComparer.Ordinal).ToList();
    }

    private static async Task InsertAsync(SqliteConnection connection, SqliteTransaction transaction,
        ActivitySession session, DateTime now)
    {
        await DeviceQuizRows.InsertSessionAsync(connection, transaction, session, CancellationToken.None)
            .ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, session.UserId, Table, session.Id,
            DeviceQuizRows.SessionFields(session), now, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task UpdateAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string id, DateTime now, IReadOnlyList<(string Column, object? Value)> fields)
    {
        var set = string.Join(", ", fields.Select((field, index) => $"\"{field.Column}\" = @v{index}"));
        var changed = await connection.ExecuteAsync(transaction,
            $"UPDATE \"ActivitySession\" SET {set} WHERE \"Id\" = @id AND \"UserId\" = @owner", CancellationToken.None,
            [.. fields.Select((field, index) => ($"@v{index}", field.Value)), ("@id", id), ("@owner", owner)])
            .ConfigureAwait(false);
        if (changed != 1)
            throw new InvalidOperationException("An activity session row was not updated.");
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, Table, id, fields, now,
            CancellationToken.None).ConfigureAwait(false);
    }
}
