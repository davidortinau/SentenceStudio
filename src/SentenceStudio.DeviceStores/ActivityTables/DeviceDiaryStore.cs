using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// <see cref="INativeDiaryStore"/> in plain SQL on the owner's device database, with the rules of
/// <see cref="NativeDiaryStore"/>: the UTC-midnight entry date, the whitespace word count, UTC
/// times, an empty owner or another learner's row refused. A learner has one entry per day and
/// language, under the ID every device makes for it (<see cref="SyncIds.DiaryEntry"/>); a save
/// goes out as <c>row.upsert</c> and the later edit of a field wins on the server. An entry the
/// device already holds for that day under another ID (the web's) is edited under its own ID.
/// </summary>
public sealed class DeviceDiaryStore(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    IDevicePendingWrites pendingWrites,
    ILogger<DeviceDiaryStore> logger) : INativeDiaryStore, IDiaryEntryStore
{
    private readonly ActivityTableAccess _access = new(databases, scope, logger);

    public async Task<List<DiaryEntry>> ListAsync(string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.ReadAsync(owner, nameof(ListAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            """
            SELECT * FROM "DiaryEntry" WHERE "UserProfileId" = @owner
            ORDER BY "EntryDate" DESC, "UpdatedAt" DESC
            """, Read, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<DiaryEntry?> GetByDateAsync(string owner, DateTime date, string language,
        CancellationToken cancellationToken)
    {
        await using var connection = await _access.ReadAsync(owner, nameof(GetByDateAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        return await ByDayAsync(connection, null, owner, DiaryEntryRepository.NormalizeEntryDate(date), language,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<DiaryEntry?> GetByIdAsync(string owner, string id, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        await using var connection = await _access.ReadAsync(owner, nameof(GetByIdAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"DiaryEntry\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", Read, cancellationToken,
            ("@id", id), ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<DiaryEntry> UpsertAsync(string owner, DiaryEntry entry, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentNullException.ThrowIfNull(entry);
        if (!string.IsNullOrEmpty(entry.UserProfileId) && entry.UserProfileId != owner)
            throw new UnauthorizedAccessException("A diary entry cannot change owners.");
        var database = await _access.WriteAsync(owner, nameof(UpsertAsync), cancellationToken).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("A diary entry is saved only for the signed-in learner.");
        var saved = await database.WriteAsync(async (connection, transaction) =>
        {
            var now = DateTime.UtcNow;
            var day = DiaryEntryRepository.NormalizeEntryDate(entry.EntryDate);
            DiaryEntry? existing = null;
            if (!string.IsNullOrEmpty(entry.Id))
            {
                var stored = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT * FROM \"DiaryEntry\" WHERE \"Id\" = @id", Read, cancellationToken, ("@id", entry.Id))
                    .ConfigureAwait(false);
                if (stored is not null && stored.UserProfileId != owner)
                    throw new UnauthorizedAccessException("The diary entry belongs to another owner.");
                existing = stored;
            }
            // The day's one entry, whichever ID it has: a second row would break the key the
            // server enforces.
            existing ??= await ByDayAsync(connection, transaction, owner, day, entry.Language, cancellationToken)
                .ConfigureAwait(false);

            var content = entry.Content ?? string.Empty;
            var row = new DiaryEntry
            {
                Id = existing?.Id ?? SyncIds.DiaryEntry(owner, day, entry.Language),
                UserProfileId = owner,
                EntryDate = day,
                Language = entry.Language,
                PromptText = entry.PromptText,
                PromptHint = entry.PromptHint,
                Content = content,
                WordCount = DiaryEntryRepository.CountWords(content, entry.Language),
                WordGoal = entry.WordGoal,
                FeedbackRecommended = existing?.FeedbackRecommended,
                FeedbackNotes = existing?.FeedbackNotes,
                FeedbackStrengths = existing?.FeedbackStrengths,
                FeedbackAt = existing?.FeedbackAt,
                CreatedAt = existing?.CreatedAt ?? (entry.CreatedAt == default ? now : entry.CreatedAt),
                UpdatedAt = now,
            };
            List<(string Column, object? Value)> fields =
            [
                ("EntryDate", day), ("Language", row.Language), ("PromptText", row.PromptText),
                ("PromptHint", row.PromptHint), ("Content", content), ("WordCount", row.WordCount),
                ("WordGoal", row.WordGoal), ("UpdatedAt", now),
            ];
            if (existing is null)
            {
                fields.Add(("CreatedAt", row.CreatedAt));
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "DiaryEntry" ("Id", "UserProfileId", "EntryDate", "Language", "PromptText", "PromptHint",
                        "Content", "WordCount", "WordGoal", "CreatedAt", "UpdatedAt")
                    VALUES (@id, @owner, @day, @language, @promptText, @promptHint, @content, @words, @goal, @created, @now)
                    """, cancellationToken, ("@id", row.Id), ("@owner", owner), ("@day", day),
                    ("@language", row.Language), ("@promptText", row.PromptText), ("@promptHint", row.PromptHint),
                    ("@content", content), ("@words", row.WordCount), ("@goal", row.WordGoal),
                    ("@created", row.CreatedAt), ("@now", now)).ConfigureAwait(false);
            }
            else
            {
                await connection.ExecuteAsync(transaction,
                    """
                    UPDATE "DiaryEntry" SET "EntryDate" = @day, "Language" = @language, "PromptText" = @promptText,
                        "PromptHint" = @promptHint, "Content" = @content, "WordCount" = @words, "WordGoal" = @goal,
                        "UpdatedAt" = @now
                    WHERE "Id" = @id AND "UserProfileId" = @owner
                    """, cancellationToken, ("@id", row.Id), ("@owner", owner), ("@day", day),
                    ("@language", row.Language), ("@promptText", row.PromptText), ("@promptHint", row.PromptHint),
                    ("@content", content), ("@words", row.WordCount), ("@goal", row.WordGoal), ("@now", now))
                    .ConfigureAwait(false);
            }
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "DiaryEntry", row.Id, fields, now,
                cancellationToken).ConfigureAwait(false);
            return row;
        }, cancellationToken).ConfigureAwait(false);
        pendingWrites.MarkPending(owner);
        return saved;
    }

    public async Task<DiaryEntry?> SaveFeedbackAsync(string owner, string id, string? recommended,
        string? notes, string? strengths, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id)
            || await _access.WriteAsync(owner, nameof(SaveFeedbackAsync), cancellationToken).ConfigureAwait(false)
                is not { } database)
            return null;
        var saved = await database.WriteAsync(async (connection, transaction) =>
        {
            var now = DateTime.UtcNow;
            if (await connection.ExecuteAsync(transaction,
                    """
                    UPDATE "DiaryEntry" SET "FeedbackRecommended" = @recommended, "FeedbackNotes" = @notes,
                        "FeedbackStrengths" = @strengths, "FeedbackAt" = @now, "UpdatedAt" = @now
                    WHERE "Id" = @id AND "UserProfileId" = @owner
                    """, cancellationToken, ("@recommended", recommended), ("@notes", notes),
                    ("@strengths", strengths), ("@now", now), ("@id", id), ("@owner", owner))
                    .ConfigureAwait(false) == 0)
                return null;
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "DiaryEntry", id,
                [("FeedbackRecommended", recommended), ("FeedbackNotes", notes), ("FeedbackStrengths", strengths),
                    ("FeedbackAt", now), ("UpdatedAt", now)], now, cancellationToken).ConfigureAwait(false);
            return await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"DiaryEntry\" WHERE \"Id\" = @id", Read, cancellationToken, ("@id", id))
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        if (saved is not null)
            pendingWrites.MarkPending(owner);
        return saved;
    }

    // The shared pages' calls (IDiaryEntryStore): the signed-in learner is the owner.
    Task<List<DiaryEntry>> IDiaryEntryStore.ListAsync() =>
        ListAsync(_access.ActiveOwner, CancellationToken.None);

    Task<DiaryEntry?> IDiaryEntryStore.GetByDateAsync(DateTime date, string language) =>
        GetByDateAsync(_access.ActiveOwner, date, language, CancellationToken.None);

    Task<DiaryEntry?> IDiaryEntryStore.GetByIdAsync(string id) =>
        GetByIdAsync(_access.ActiveOwner, id, CancellationToken.None);

    Task<DiaryEntry> IDiaryEntryStore.UpsertAsync(DiaryEntry entry) =>
        UpsertAsync(_access.ActiveOwner, entry, CancellationToken.None);

    Task<DiaryEntry?> IDiaryEntryStore.SaveFeedbackAsync(string id, string? recommended, string? notes,
        string? strengths) =>
        SaveFeedbackAsync(_access.ActiveOwner, id, recommended, notes, strengths, CancellationToken.None);

    private static Task<DiaryEntry?> ByDayAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string owner, DateTime day, string? language, CancellationToken cancellationToken) =>
        connection.FirstOrDefaultAsync(transaction,
            """
            SELECT * FROM "DiaryEntry"
            WHERE "UserProfileId" = @owner AND "EntryDate" = @day AND "Language" IS @language
            """, Read, cancellationToken, ("@owner", owner), ("@day", day), ("@language", language));

    private static DiaryEntry Read(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        UserProfileId = reader.Str("UserProfileId"),
        EntryDate = reader.Time("EntryDate"),
        Language = reader.StrOrNull("Language") ?? string.Empty,
        PromptText = reader.StrOrNull("PromptText"),
        PromptHint = reader.StrOrNull("PromptHint"),
        Content = reader.Str("Content"),
        WordCount = reader.Int("WordCount"),
        WordGoal = reader.Int("WordGoal"),
        FeedbackRecommended = reader.StrOrNull("FeedbackRecommended"),
        FeedbackNotes = reader.StrOrNull("FeedbackNotes"),
        FeedbackStrengths = reader.StrOrNull("FeedbackStrengths"),
        FeedbackAt = reader.TimeOrNull("FeedbackAt"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
    };
}
