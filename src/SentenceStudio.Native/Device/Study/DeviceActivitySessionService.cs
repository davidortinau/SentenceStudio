using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Study;

/// <summary>
/// <see cref="IActivitySessionService"/> in plain SQL on the owner's device database, with the
/// rules of <c>ActivitySessionService</c> (run IDs, revived runs, abandoned duplicates). Every
/// change to a row that syncs is queued in the same transaction; the quiz's receipt rows are
/// device-only (<see cref="ActivitySessionTypes.IsDeviceOnly"/>) and are not.
/// </summary>
public sealed class DeviceActivitySessionService(DeviceDatabases databases, ILogger<DeviceActivitySessionService> logger)
    : IActivitySessionService
{
    private readonly DeviceStudyAccess _access = new(databases, logger);

    public async Task<ActivitySession?> GetResumableAsync(string userId, string activityType, string launchContextKey)
    {
        if (string.IsNullOrEmpty(userId))
        {
            logger.LogWarning("GetResumableAsync called with no userId for activity {ActivityType}; returning null to prevent cross-tenant data leak.", activityType);
            return null;
        }
        await using var connection = await _access.OpenAsync(userId, nameof(GetResumableAsync), default).ConfigureAwait(false);
        if (connection is null)
            return null;
        var rows = await InProgressAsync(connection, null, userId, activityType, launchContextKey).ConfigureAwait(false);
        return rows.FirstOrDefault();
    }

    public async Task<ActivitySession?> SaveSnapshotAsync(
        string userId, string activityType, string launchContextKey, string stateJson)
    {
        if (string.IsNullOrEmpty(userId))
        {
            logger.LogWarning("SaveSnapshotAsync called with no userId for activity {ActivityType}; snapshot was not saved to prevent cross-tenant data leak.", activityType);
            return null;
        }
        var database = await _access.DatabaseAsync(userId, nameof(SaveSnapshotAsync), default).ConfigureAwait(false);
        if (database is null)
            return null;

        var now = DateTime.UtcNow;
        var runId = SyncIds.ActivitySession(userId, activityType, launchContextKey);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var inProgress = await InProgressAsync(connection, transaction, userId, activityType, launchContextKey)
                .ConfigureAwait(false);
            var current = inProgress.FirstOrDefault();
            // An older in-progress duplicate is marked abandoned, never deleted.
            foreach (var older in inProgress.Skip(1))
            {
                older.Status = ActivitySessionStatus.Abandoned;
                older.UpdatedAt = now;
                await UpdateAsync(connection, transaction, older,
                    [("Status", older.Status.ToString()), ("UpdatedAt", now)]).ConfigureAwait(false);
            }

            if (current is not null)
            {
                current.StateJson = stateJson;
                current.UpdatedAt = now;
                current.CompletedAt = null;
                await UpdateAsync(connection, transaction, current,
                    [("StateJson", stateJson), ("UpdatedAt", now), ("CompletedAt", null)]).ConfigureAwait(false);
                return current;
            }

            var earlierRun = await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"ActivitySession\" WHERE \"Id\" = @id", Read, default, ("@id", runId))
                .ConfigureAwait(false);
            if (earlierRun is not null)
            {
                if (earlierRun.UserId != userId || earlierRun.ActivityType != activityType
                    || earlierRun.LaunchContextKey != launchContextKey)
                    throw new InvalidOperationException("An activity run ID belongs to a different run.");
                // The finished run's record is kept under its own ID before the shared row starts the
                // new run; the ID is the same on every client, so clients that keep it make one row.
                var recordId = SyncIds.ActivitySessionRecord(runId, earlierRun.StartedAt);
                var kept = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT \"StateJson\" FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @user",
                    reader => reader.Str("StateJson"), default, ("@id", recordId), ("@user", userId))
                    .ConfigureAwait(false);
                if (kept != earlierRun.StateJson)
                    await InsertAsync(connection, transaction, new ActivitySession
                    {
                        Id = kept is null ? recordId : Guid.NewGuid().ToString(),
                        UserId = earlierRun.UserId,
                        ActivityType = earlierRun.ActivityType,
                        LaunchContextKey = earlierRun.LaunchContextKey,
                        StateJson = earlierRun.StateJson,
                        Status = earlierRun.Status,
                        StartedAt = earlierRun.StartedAt,
                        UpdatedAt = earlierRun.UpdatedAt,
                        CompletedAt = earlierRun.CompletedAt,
                    }).ConfigureAwait(false);
                earlierRun.Status = ActivitySessionStatus.InProgress;
                earlierRun.StateJson = stateJson;
                earlierRun.StartedAt = now;
                earlierRun.UpdatedAt = now;
                earlierRun.CompletedAt = null;
                await UpdateAsync(connection, transaction, earlierRun,
                    [("Status", earlierRun.Status.ToString()), ("StateJson", stateJson), ("StartedAt", now),
                     ("UpdatedAt", now), ("CompletedAt", null)]).ConfigureAwait(false);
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
                UpdatedAt = now,
            };
            await InsertAsync(connection, transaction, created).ConfigureAwait(false);
            return created;
        }, default).ConfigureAwait(false);
    }

    public async Task CompleteAsync(string userId, string activityType, string launchContextKey)
    {
        if (string.IsNullOrEmpty(userId))
        {
            logger.LogWarning("CompleteAsync called with no userId for activity {ActivityType}; no activity sessions were completed.", activityType);
            return;
        }
        var database = await _access.DatabaseAsync(userId, nameof(CompleteAsync), default).ConfigureAwait(false);
        if (database is null)
            return;
        var completed = await database.WriteAsync(async (connection, transaction) =>
        {
            var sessions = await InProgressAsync(connection, transaction, userId, activityType, launchContextKey)
                .ConfigureAwait(false);
            var now = DateTime.UtcNow;
            foreach (var session in sessions)
            {
                session.Status = ActivitySessionStatus.Completed;
                session.CompletedAt = now;
                session.UpdatedAt = now;
                await UpdateAsync(connection, transaction, session,
                    [("Status", session.Status.ToString()), ("CompletedAt", now), ("UpdatedAt", now)])
                    .ConfigureAwait(false);
            }
            return sessions.Count;
        }, default).ConfigureAwait(false);
        if (completed == 0)
            logger.LogWarning("CompleteAsync found no in-progress activity session for user {UserId}, activity {ActivityType}, context {LaunchContextKey}.", userId, activityType, launchContextKey);
    }

    public async Task AbandonAsync(string userId, string sessionId)
    {
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(sessionId))
        {
            logger.LogWarning("AbandonAsync called with no userId or session for activity session {SessionId}; no activity sessions were abandoned.", sessionId);
            return;
        }
        var database = await _access.DatabaseAsync(userId, nameof(AbandonAsync), default).ConfigureAwait(false);
        if (database is null)
            return;
        var found = await database.WriteAsync(async (connection, transaction) =>
        {
            var session = await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @user", Read, default,
                ("@id", sessionId), ("@user", userId)).ConfigureAwait(false);
            if (session is null)
                return false;
            session.Status = ActivitySessionStatus.Abandoned;
            session.UpdatedAt = DateTime.UtcNow;
            await UpdateAsync(connection, transaction, session,
                [("Status", session.Status.ToString()), ("UpdatedAt", session.UpdatedAt)]).ConfigureAwait(false);
            return true;
        }, default).ConfigureAwait(false);
        if (!found)
            logger.LogWarning("AbandonAsync called for missing activity session {SessionId} scoped to user {UserId}.", sessionId, userId);
    }

    // Newest first, as the EF service orders: updated, then started, then ID (ordinal).
    private static async Task<List<ActivitySession>> InProgressAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string userId, string activityType, string launchContextKey)
    {
        var rows = await connection.QueryAsync(transaction,
            """
            SELECT * FROM "ActivitySession"
            WHERE "UserId" = @user AND "ActivityType" = @type AND "LaunchContextKey" = @key
              AND "Status" = 'InProgress'
            """, Read, default, ("@user", userId), ("@type", activityType), ("@key", launchContextKey))
            .ConfigureAwait(false);
        return rows.OrderByDescending(row => row.UpdatedAt)
            .ThenByDescending(row => row.StartedAt)
            .ThenByDescending(row => row.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static async Task InsertAsync(
        SqliteConnection connection, SqliteTransaction transaction, ActivitySession row)
    {
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "ActivitySession"
              ("Id", "UserId", "ActivityType", "LaunchContextKey", "StateJson", "Status", "StartedAt", "UpdatedAt", "CompletedAt")
            VALUES (@id, @user, @type, @key, @state, @status, @started, @updated, @completed)
            """, default,
            ("@id", row.Id), ("@user", row.UserId), ("@type", row.ActivityType), ("@key", row.LaunchContextKey),
            ("@state", row.StateJson), ("@status", row.Status.ToString()), ("@started", row.StartedAt),
            ("@updated", row.UpdatedAt), ("@completed", row.CompletedAt)).ConfigureAwait(false);
        if (!ActivitySessionTypes.IsDeviceOnly(row.ActivityType, row.Id))
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, row.UserId, "ActivitySession", row.Id,
                [("UserId", row.UserId), ("ActivityType", row.ActivityType),
                 ("LaunchContextKey", row.LaunchContextKey), ("StateJson", row.StateJson),
                 ("Status", row.Status.ToString()), ("StartedAt", row.StartedAt),
                 ("UpdatedAt", row.UpdatedAt), ("CompletedAt", row.CompletedAt)],
                row.UpdatedAt, default).ConfigureAwait(false);
    }

    // Writes the changed fields and queues them; the row is addressed by ID and owner.
    private static async Task UpdateAsync(SqliteConnection connection, SqliteTransaction transaction,
        ActivitySession row, (string Column, object? Value)[] fields)
    {
        // Column names come from this file, never from input.
        var set = string.Join(", ", fields.Select((field, index) => $"\"{field.Column}\" = @v{index}"));
        var args = fields.Select((field, index) => ($"@v{index}", field.Value))
            .Append(("@id", (object?)row.Id)).Append(("@user", row.UserId)).ToArray();
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"ActivitySession\" SET {set} WHERE \"Id\" = @id AND \"UserId\" = @user", default, args)
            .ConfigureAwait(false);
        if (!ActivitySessionTypes.IsDeviceOnly(row.ActivityType, row.Id))
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, row.UserId, "ActivitySession", row.Id,
                fields, row.UpdatedAt, default).ConfigureAwait(false);
    }

    private static ActivitySession Read(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        UserId = reader.Str("UserId"),
        ActivityType = reader.Str("ActivityType"),
        LaunchContextKey = reader.Str("LaunchContextKey"),
        StateJson = reader.Str("StateJson"),
        Status = Enum.Parse<ActivitySessionStatus>(reader.Str("Status")),
        StartedAt = reader.Time("StartedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        CompletedAt = reader.TimeOrNull("CompletedAt"),
    };
}
