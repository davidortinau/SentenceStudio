using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// <see cref="INativeMinimalPairStore"/> in plain SQL on the owner's device database, with the
/// rules of <see cref="NativeMinimalPairStore"/>: A/B ordered by ordinal order, a duplicate pair
/// refused, pair words must be the owner's own (and in their target language to be listed),
/// attempt sequence numbers per session. A pair and a session go out as <c>row.upsert</c>, a
/// deleted pair as <c>row.delete</c> (the server hides it and keeps its answers, so the device
/// keeps them too), an answer as <c>history.add</c> through <see cref="DeviceHistoryWriter"/>.
/// </summary>
public sealed class DeviceMinimalPairStore(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    DeviceHistoryWriter history,
    ILogger<DeviceMinimalPairStore> logger) : INativeMinimalPairStore, IMinimalPairStore, IMinimalPairSessionStore
{
    private readonly ActivityTableAccess _access = new(databases, scope, logger);

    public async Task<List<VocabularyWord>> ListWordsAsync(string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.ReadAsync(owner, nameof(ListWordsAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var key = await ActivityTableAccess.LanguageKeyAsync(connection, owner, cancellationToken).ConfigureAwait(false);
        return await connection.QueryAsync(
            $"""
            SELECT w.* FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")}
            ORDER BY w."TargetLanguageTerm"
            """, DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner), ("@key", key))
            .ConfigureAwait(false);
    }

    public async Task<List<MinimalPair>> ListPairsAsync(string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.ReadAsync(owner, nameof(ListPairsAsync), cancellationToken)
            .ConfigureAwait(false);
        return connection is null ? [] : await PairsAsync(connection, owner, null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<List<MinimalPair>> GetPairsAsync(string owner, IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return [];
        await using var connection = await _access.ReadAsync(owner, nameof(GetPairsAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var rows = await PairsAsync(connection, owner, ids, cancellationToken).ConfigureAwait(false);
        // Keep the requested order.
        return [.. ids.Distinct().Select(id => rows.FirstOrDefault(pair => pair.Id == id)).OfType<MinimalPair>()];
    }

    public async Task<MinimalPair?> CreatePairAsync(string owner, string wordAId, string wordBId,
        string? contrastLabel, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(wordAId) || string.IsNullOrWhiteSpace(wordBId)
            || string.Equals(wordAId, wordBId, StringComparison.Ordinal))
            return null;
        var (a, b) = string.CompareOrdinal(wordAId, wordBId) < 0 ? (wordAId, wordBId) : (wordBId, wordAId);
        if (await _access.WriteAsync(owner, nameof(CreatePairAsync), cancellationToken).ConfigureAwait(false)
            is not { } database)
            return null;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var owned = await connection.CountAsync(transaction,
                "SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN (@a, @b)",
                cancellationToken, ("@owner", owner), ("@a", a), ("@b", b)).ConfigureAwait(false);
            if (owned != 2)
            {
                logger.LogWarning("Minimal Pairs: {Owned} of the pair's two words are the owner's.", owned);
                return null;
            }
            if (await connection.ExistsAsync(transaction,
                    """
                    SELECT 1 FROM "MinimalPair"
                    WHERE "UserId" = @owner AND "VocabularyWordAId" = @a AND "VocabularyWordBId" = @b
                    """, cancellationToken, ("@owner", owner), ("@a", a), ("@b", b)).ConfigureAwait(false))
            {
                logger.LogInformation("Minimal Pairs: the owner already has this pair.");
                return null;
            }
            var now = DateTime.UtcNow;
            var row = new MinimalPair
            {
                // One pair per learner and word pair on every device and the web.
                Id = SyncIds.MinimalPair(owner, a, b),
                UserId = owner,
                VocabularyWordAId = a,
                VocabularyWordBId = b,
                ContrastLabel = string.IsNullOrWhiteSpace(contrastLabel) ? null : contrastLabel.Trim(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            (string, object?)[] fields =
            [
                ("VocabularyWordAId", a), ("VocabularyWordBId", b), ("ContrastLabel", row.ContrastLabel),
                ("CreatedAt", now), ("UpdatedAt", now),
            ];
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "MinimalPair" ("Id", "UserId", "VocabularyWordAId", "VocabularyWordBId", "ContrastLabel",
                    "CreatedAt", "UpdatedAt")
                VALUES (@id, @owner, @a, @b, @label, @now, @now)
                """, cancellationToken, ("@id", row.Id), ("@owner", owner), ("@a", a), ("@b", b),
                ("@label", row.ContrastLabel), ("@now", now)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "MinimalPair", row.Id, fields, now,
                cancellationToken).ConfigureAwait(false);
            return row;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> DeletePairAsync(string owner, string pairId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pairId)
            || await _access.WriteAsync(owner, nameof(DeletePairAsync), cancellationToken).ConfigureAwait(false)
                is not { } database)
            return false;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            // The server hides a deleted pair and keeps its answers (docs/sync-contract.md), so the
            // answers stay here too.
            if (await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"MinimalPair\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
                    cancellationToken, ("@id", pairId), ("@owner", owner)).ConfigureAwait(false) == 0)
                return false;
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, "MinimalPair", pairId,
                DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<MinimalPairSession> StartSessionAsync(string owner, string mode, int? plannedTrials,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var database = await _access.WriteAsync(owner, nameof(StartSessionAsync), cancellationToken)
            .ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("Minimal Pairs sessions start only for the signed-in learner.");
        var now = DateTime.UtcNow;
        var session = new MinimalPairSession
        {
            UserId = owner, Mode = mode, PlannedTrialCount = plannedTrials,
            StartedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        await database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "MinimalPairSession" ("Id", "UserId", "Mode", "PlannedTrialCount", "StartedAt", "CreatedAt", "UpdatedAt")
                VALUES (@id, @owner, @mode, @planned, @now, @now, @now)
                """, cancellationToken, ("@id", session.Id), ("@owner", owner), ("@mode", mode),
                ("@planned", plannedTrials), ("@now", now)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "MinimalPairSession", session.Id,
                [("Mode", mode), ("PlannedTrialCount", plannedTrials), ("StartedAt", now), ("CreatedAt", now),
                    ("UpdatedAt", now)], now, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return session;
    }

    public async Task<MinimalPairAttempt?> RecordAttemptAsync(string owner, string sessionId, string pairId,
        string promptWordId, string selectedWordId, bool isCorrect, CancellationToken cancellationToken)
    {
        int sequence;
        var connection = await _access.ReadAsync(owner, nameof(RecordAttemptAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        await using (connection.ConfigureAwait(false))
        {
            if (!await connection.ExistsAsync(
                    "SELECT 1 FROM \"MinimalPairSession\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
                    cancellationToken, ("@id", sessionId), ("@owner", owner)).ConfigureAwait(false))
                return null;
            var pair = (await PairsAsync(connection, owner, [pairId], cancellationToken, anyLanguage: true)
                .ConfigureAwait(false)).FirstOrDefault();
            if (pair is null || !InPair(pair, promptWordId) || !InPair(pair, selectedWordId))
                return null;
            sequence = (int)await connection.CountAsync(
                "SELECT COALESCE(MAX(\"SequenceNumber\"), 0) FROM \"MinimalPairAttempt\" WHERE \"SessionId\" = @id",
                cancellationToken, ("@id", sessionId)).ConfigureAwait(false);
        }
        var row = new MinimalPairAttempt
        {
            UserId = owner, SessionId = sessionId, PairId = pairId, PromptWordId = promptWordId,
            SelectedWordId = selectedWordId, IsCorrect = isCorrect, SequenceNumber = sequence + 1,
            CreatedAt = DateTime.UtcNow,
        };
        await history.AddMinimalPairAttemptAsync(row, cancellationToken).ConfigureAwait(false);
        return row;
    }

    public async Task<bool> EndSessionAsync(string owner, string sessionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sessionId)
            || await _access.WriteAsync(owner, nameof(EndSessionAsync), cancellationToken).ConfigureAwait(false)
                is not { } database)
            return false;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var now = DateTime.UtcNow;
            if (await connection.ExecuteAsync(transaction,
                    """
                    UPDATE "MinimalPairSession" SET "EndedAt" = @now, "UpdatedAt" = @now
                    WHERE "Id" = @id AND "UserId" = @owner
                    """, cancellationToken, ("@now", now), ("@id", sessionId), ("@owner", owner))
                    .ConfigureAwait(false) == 0)
                return false;
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "MinimalPairSession", sessionId,
                [("EndedAt", now), ("UpdatedAt", now)], now, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    // The shared pages' calls (IMinimalPairStore, IMinimalPairSessionStore): they pass the owner.
    Task<MinimalPair?> IMinimalPairStore.CreatePairAsync(string userId, string wordAId, string wordBId,
        string? contrastLabel) => CreatePairAsync(userId, wordAId, wordBId, contrastLabel, CancellationToken.None);

    Task<List<MinimalPair>> IMinimalPairStore.GetUserPairsAsync(string userId) =>
        ListPairsAsync(userId, CancellationToken.None);

    async Task<MinimalPair?> IMinimalPairStore.GetPairByIdAsync(string userId, string pairId) =>
        string.IsNullOrWhiteSpace(pairId)
            ? null
            : (await GetPairsAsync(userId, [pairId], CancellationToken.None).ConfigureAwait(false)).FirstOrDefault();

    Task<bool> IMinimalPairStore.DeletePairAsync(string userId, string pairId) =>
        DeletePairAsync(userId, pairId, CancellationToken.None);

    async Task<MinimalPairSession?> IMinimalPairSessionStore.StartSessionAsync(string userId, string mode,
        int? plannedTrialCount) =>
        string.IsNullOrWhiteSpace(userId)
            ? null
            : await StartSessionAsync(userId, mode, plannedTrialCount, CancellationToken.None).ConfigureAwait(false);

    Task<MinimalPairAttempt?> IMinimalPairSessionStore.RecordAttemptAsync(string userId, string sessionId,
        string pairId, string promptWordId, string selectedWordId, bool isCorrect) =>
        RecordAttemptAsync(userId, sessionId, pairId, promptWordId, selectedWordId, isCorrect, CancellationToken.None);

    Task<bool> IMinimalPairSessionStore.EndSessionAsync(string userId, string sessionId) =>
        EndSessionAsync(userId, sessionId, CancellationToken.None);

    private static bool InPair(MinimalPair pair, string wordId) =>
        pair.VocabularyWordAId == wordId || pair.VocabularyWordBId == wordId;

    /// <summary>
    /// The owner's pairs whose two words are the owner's own and, unless <paramref name="anyLanguage"/>,
    /// in their target language, oldest first, with both words; optionally only <paramref name="ids"/>.
    /// </summary>
    private static async Task<List<MinimalPair>> PairsAsync(SqliteConnection connection, string owner,
        IReadOnlyCollection<string>? ids, CancellationToken cancellationToken, bool anyLanguage = false)
    {
        var key = anyLanguage ? null : await ActivityTableAccess.LanguageKeyAsync(connection, owner, cancellationToken)
            .ConfigureAwait(false);
        var list = Sql.InList("p", ids ?? []);
        var pairs = await connection.QueryAsync(
            $"""
            SELECT p.* FROM "MinimalPair" p
            WHERE p."UserId" = @owner
              {(ids is null ? "" : $"AND p.\"Id\" IN ({list.Placeholders})")}
              AND p."VocabularyWordAId" IN (SELECT w."Id" FROM "VocabularyWord" w
                   WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")})
              AND p."VocabularyWordBId" IN (SELECT w."Id" FROM "VocabularyWord" w
                   WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")})
            ORDER BY p."CreatedAt", p."Id"
            """, ReadPair, cancellationToken, [("@owner", owner), ("@key", key), .. ids is null ? [] : list.Args])
            .ConfigureAwait(false);
        if (pairs.Count == 0)
            return pairs;
        var wordIds = Sql.InList("w", pairs.SelectMany(p => new[] { p.VocabularyWordAId, p.VocabularyWordBId }).Distinct());
        var words = (await connection.QueryAsync(
            $"SELECT w.* FROM \"VocabularyWord\" w WHERE w.\"UserProfileId\" = @owner AND w.\"Id\" IN ({wordIds.Placeholders})",
            DeviceRows.ReadVocabularyWord, cancellationToken, [("@owner", owner), .. wordIds.Args])
            .ConfigureAwait(false)).ToDictionary(word => word.Id, StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            pair.VocabularyWordA = words.GetValueOrDefault(pair.VocabularyWordAId);
            pair.VocabularyWordB = words.GetValueOrDefault(pair.VocabularyWordBId);
        }
        return pairs;
    }

    private static MinimalPair ReadPair(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        UserId = reader.Str("UserId"),
        VocabularyWordAId = reader.Str("VocabularyWordAId"),
        VocabularyWordBId = reader.Str("VocabularyWordBId"),
        ContrastLabel = reader.StrOrNull("ContrastLabel"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
    };
}
