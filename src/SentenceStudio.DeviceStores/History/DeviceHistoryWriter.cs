using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Device.History;

/// <summary>
/// The device's history rows that are not word answers: an activity's answer record, a Number
/// Drill answer, a Word Association round and a Minimal Pairs answer. Each is written once by its
/// ID and queued as <see cref="SyncChangeKinds.HistoryAdd"/>; the server never changes it. Writing
/// the same row again (a retried save) changes nothing. The row's learner must be the active one.
/// </summary>
public sealed class DeviceHistoryWriter(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    ILogger<DeviceHistoryWriter> logger)
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public Task<bool> AddUserActivityAsync(UserActivity row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (string.IsNullOrWhiteSpace(row.Id))
            row.Id = Guid.NewGuid().ToString();
        var now = DateTime.UtcNow;
        if (row.CreatedAt == default)
            row.CreatedAt = now;
        if (row.UpdatedAt == default)
            row.UpdatedAt = row.CreatedAt;
        return AddAsync("UserActivity", "UserProfileId", row.UserProfileId, row.Id, row.CreatedAt,
        [
            ("Activity", row.Activity), ("Input", row.Input), ("Fluency", row.Fluency),
            ("Accuracy", row.Accuracy), ("CreatedAt", row.CreatedAt), ("UpdatedAt", row.UpdatedAt),
        ], null, cancellationToken);
    }

    public Task<bool> AddWordAssociationScoreAsync(WordAssociationScore row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return AddAsync("WordAssociationScore", "UserProfileId", row.UserProfileId, row.Id, row.CreatedAt,
        [
            ("RoundScore", row.RoundScore), ("TotalClues", row.TotalClues), ("WordCount", row.WordCount),
            ("WordIds", row.WordIds), ("CreatedAt", row.CreatedAt), ("UpdatedAt", row.UpdatedAt),
        ], null, cancellationToken);
    }

    public Task<bool> AddMinimalPairAttemptAsync(MinimalPairAttempt row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.CreatedAt == default)
            row.CreatedAt = DateTime.UtcNow;
        return AddAsync("MinimalPairAttempt", "UserId", row.UserId, row.Id, row.CreatedAt,
        [
            ("SessionId", row.SessionId), ("PairId", row.PairId), ("PromptWordId", row.PromptWordId),
            ("SelectedWordId", row.SelectedWordId), ("IsCorrect", row.IsCorrect),
            ("SequenceNumber", row.SequenceNumber), ("CreatedAt", row.CreatedAt),
        ], null, cancellationToken);
    }

    /// <summary>
    /// A Number Drill answer. The device also moves its own copy of the bucket's mastery with the
    /// shared rule (<see cref="NumberMasteryFold"/>), provisional until the server's fold arrives.
    /// </summary>
    public Task<bool> AddNumberAttemptAsync(NumberAttempt row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return AddAsync("NumberAttempt", "UserProfileId", row.UserProfileId, row.Id, row.AttemptedAt,
        [
            ("LanguageCode", row.LanguageCode), ("ContextCode", row.ContextCode), ("SubModeCode", row.SubModeCode),
            ("CounterId", row.CounterId), ("System", row.System.ToString()), ("Bucket", row.Bucket),
            ("PromptValue", row.PromptValue), ("ExpectedAnswer", row.ExpectedAnswer),
            ("UserAnswer", row.UserAnswer), ("IsCorrect", row.IsCorrect), ("ErrorClass", row.ErrorClass),
            ("LatencyMs", row.LatencyMs), ("AttemptedAt", row.AttemptedAt),
        ], (connection, transaction) => FoldNumberMasteryAsync(connection, transaction, row, cancellationToken),
        cancellationToken);
    }

    /// <returns>True when the row was written, false when it was already there.</returns>
    private async Task<bool> AddAsync(string table, string ownerColumn, string rowOwner, string id, DateTime at,
        IReadOnlyList<(string Column, object? Value)> fields,
        Func<SqliteConnection, SqliteTransaction, Task>? alongside, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var owner = _access.ActiveOwner;
        if (string.IsNullOrWhiteSpace(rowOwner) || rowOwner != owner)
            throw new UnauthorizedAccessException($"A {table} row is written only for the signed-in learner.");
        var database = await _access.DatabaseAsync(owner, $"Add {table}", cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No signed-in learner: nothing was saved.");
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var stored = await connection.FirstOrDefaultAsync(transaction,
                $"SELECT \"{ownerColumn}\" AS \"Owner\" FROM \"{table}\" WHERE \"Id\" = @id",
                r => r.Str("Owner"), cancellationToken, ("@id", id)).ConfigureAwait(false);
            if (stored is not null)
            {
                if (stored != owner)
                    throw new UnauthorizedAccessException($"The {table} row is another learner's.");
                return false;
            }
            var columns = new List<(string Column, object? Value)> { ("Id", id), (ownerColumn, owner) };
            columns.AddRange(fields);
            await connection.ExecuteAsync(transaction,
                $"INSERT INTO \"{table}\" ({string.Join(", ", columns.Select(c => $"\"{c.Column}\""))}) "
                + $"VALUES ({string.Join(", ", columns.Select((_, i) => $"@p{i}"))})",
                cancellationToken, columns.Select((c, i) => ($"@p{i}", c.Value)).ToArray()).ConfigureAwait(false);
            if (alongside is not null)
                await alongside(connection, transaction).ConfigureAwait(false);
            await DeviceOutbox.EnqueueHistoryAsync(connection, transaction, owner, table, id, fields, at,
                cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task FoldNumberMasteryAsync(SqliteConnection connection, SqliteTransaction transaction,
        NumberAttempt attempt, CancellationToken cancellationToken)
    {
        var id = NumberSyncIdentity.MasteryId(attempt.UserProfileId, attempt.LanguageCode, attempt.ContextCode,
            attempt.CounterId, attempt.System, attempt.Bucket);
        var progress = await connection.FirstOrDefaultAsync(transaction,
            "SELECT * FROM \"NumberMasteryProgress\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            r => new NumberMasteryProgress
            {
                Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), LanguageCode = r.Str("LanguageCode"),
                ContextCode = r.Str("ContextCode"), CounterId = r.StrOrNull("CounterId"),
                System = Enum.Parse<NumberSystem>(r.Str("System")), Bucket = r.Str("Bucket"),
                CorrectCount = r.Int("CorrectCount"), TotalCount = r.Int("TotalCount"),
                MedianLatencyMs = r.Int("MedianLatencyMs"), EaseFactor = r.Double("EaseFactor"),
                Interval = r.Int("Interval"), Repetitions = r.Int("Repetitions"), DueDate = r.Time("DueDate"),
                LastReviewed = r.TimeOrNull("LastReviewed"),
            }, cancellationToken, ("@id", id), ("@owner", attempt.UserProfileId)).ConfigureAwait(false);
        progress ??= NumberMasteryFold.NewProgress(attempt.UserProfileId, attempt.LanguageCode, attempt.ContextCode,
            attempt.CounterId, attempt.System, attempt.Bucket, attempt.AttemptedAt);
        NumberMasteryFold.Apply(progress, attempt.IsCorrect, attempt.LatencyMs, attempt.AttemptedAt);
        await connection.ExecuteAsync(transaction,
            """
            INSERT OR REPLACE INTO "NumberMasteryProgress" ("Id", "UserProfileId", "LanguageCode", "ContextCode",
                "CounterId", "System", "Bucket", "CorrectCount", "TotalCount", "MedianLatencyMs", "EaseFactor",
                "Interval", "Repetitions", "DueDate", "LastReviewed")
            VALUES (@Id, @Owner, @Language, @Context, @Counter, @System, @Bucket, @Correct, @Total, @Latency,
                @Ease, @Interval, @Repetitions, @Due, @Reviewed)
            """, cancellationToken,
            ("@Id", progress.Id), ("@Owner", progress.UserProfileId), ("@Language", progress.LanguageCode),
            ("@Context", progress.ContextCode), ("@Counter", progress.CounterId),
            ("@System", progress.System.ToString()), ("@Bucket", progress.Bucket),
            ("@Correct", progress.CorrectCount), ("@Total", progress.TotalCount),
            ("@Latency", progress.MedianLatencyMs), ("@Ease", progress.EaseFactor),
            ("@Interval", progress.Interval), ("@Repetitions", progress.Repetitions),
            ("@Due", progress.DueDate), ("@Reviewed", progress.LastReviewed)).ConfigureAwait(false);
        await DeviceQuizRows.MarkProvisionalAsync(connection, transaction, "NumberMasteryProgress", progress.Id,
            cancellationToken).ConfigureAwait(false);
    }
}
