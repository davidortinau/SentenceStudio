using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// <see cref="IVocabularyProgressStore"/> in plain SQL on the owner's device database. The Known
/// rule is the shared <see cref="VocabularyKnownRule"/>, applied to the rows read, not rewritten in SQL.
/// </summary>
/// <param name="planDate">A fresh plan date context per call (the due cutoff is the learner's local day).</param>
public sealed class DeviceVocabularyProgressStore(
    DeviceDatabases databases, IUserScopeProvider scope, Func<IPlanDateContext> planDate,
    ILogger<DeviceVocabularyProgressStore> logger)
    : IVocabularyProgressStore
{
    private const int BatchSize = 500;
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    // The learner's own word, in their target language (@owner and @key bound).
    private static string OwnedWordInLanguage(string progress) => $"""
        EXISTS (SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = {progress}."VocabularyWordId"
                AND w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")})
        """;

    // The word is linked by a resource of the learner (reachable), so orphan progress never counts.
    private static string Reachable(string progress) => $"""
        EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" rm
                JOIN "LearningResource" rr ON rr."Id" = rm."ResourceId"
                WHERE rm."VocabularyWordId" = {progress}."VocabularyWordId" AND rr."UserProfileId" = @owner)
        """;

    public async Task<(int New, int Learning, int Familiar, int Review, int Known)> GetVocabSummaryCountsAsync(
        string userId = "")
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetVocabSummaryCountsAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return (0, 0, 0, 0, 0);
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, default).ConfigureAwait(false));

        var totalVocabWords = await connection.CountAsync(
            $"""
            SELECT COUNT(DISTINCT m."VocabularyWordId") FROM "ResourceVocabularyMapping" m
            WHERE m."ResourceId" IN (SELECT "Id" FROM "LearningResource" WHERE "UserProfileId" = @owner)
              AND EXISTS (SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = m."VocabularyWordId"
                          AND w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")})
            """, default, ("@owner", owner), ("@key", key)).ConfigureAwait(false);

        var allProgress = await connection.QueryAsync(
            $"""
            SELECT p."TotalAttempts", p."MasteryScore", p."ProductionInStreak", p."NextReviewDate", p."VerificationState"
            FROM "VocabularyProgress" p
            WHERE p."UserId" = @owner AND {OwnedWordInLanguage("p")} AND {Reachable("p")}
            """,
            reader => (TotalAttempts: reader.Int("TotalAttempts"), MasteryScore: reader.Float("MasteryScore"),
                ProductionInStreak: reader.Int("ProductionInStreak"), NextReviewDate: reader.TimeOrNull("NextReviewDate"),
                VerificationState: (VerificationStatus)reader.Int("VerificationState")),
            default, ("@owner", owner), ("@key", key)).ConfigureAwait(false);

        var now = planDate().DueCutoffUtc();
        var mode = await ReadModeAsync(connection, owner, default).ConfigureAwait(false);
        var rows = allProgress.Select(p => new
        {
            p.TotalAttempts, p.NextReviewDate,
            Known = VocabularyKnownRule.IsKnown(mode, p.VerificationState, p.MasteryScore,
                p.ProductionInStreak, p.TotalAttempts)
        }).ToList();

        var learning = rows.Count(p => !p.Known && p.TotalAttempts > 0
            && (p.NextReviewDate == null || p.NextReviewDate > now));
        var review = rows.Count(p => !p.Known && p.NextReviewDate != null && p.NextReviewDate <= now);
        var known = rows.Count(p => p.Known);
        var newFromProgress = rows.Count(p => !p.Known && p.TotalAttempts == 0
            && !(p.NextReviewDate != null && p.NextReviewDate <= now));
        var wordsNeverSeen = (int)totalVocabWords - rows.Count;
        return (wordsNeverSeen + newFromProgress, learning, 0, review, known);
    }

    public async Task<double> GetSuccessRate7dAsync(string userId = "")
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetSuccessRate7dAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return 0;
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, default).ConfigureAwait(false));
        var sevenDaysAgo = planDate().UtcNow.AddDays(-7);
        var rows = await connection.QueryAsync(
            $"""
            SELECT p."LastPracticedAt", p."CorrectAttempts", p."TotalAttempts" FROM "VocabularyProgress" p
            WHERE p."UserId" = @owner AND {OwnedWordInLanguage("p")}
            """,
            reader => (At: reader.Time("LastPracticedAt"), Correct: reader.Int("CorrectAttempts"),
                Total: reader.Int("TotalAttempts")),
            default, ("@owner", owner), ("@key", key)).ConfigureAwait(false);
        var recent = rows.Where(row => row.At >= sevenDaysAgo).ToList();
        var totalAttempts = recent.Sum(row => (long)row.Total);
        if (recent.Count == 0 || totalAttempts == 0)
            return 0;
        return (double)recent.Sum(row => (long)row.Correct) / totalAttempts;
    }

    public async Task<List<VocabularyProgress>> GetDueVocabularyAsync(DateTime asOfDate, string userId = "")
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetDueVocabularyAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, default).ConfigureAwait(false));
        var mode = await ReadModeAsync(connection, owner, default).ConfigureAwait(false);
        // Stored times sort as text, and a stored time never has more fraction digits than the
        // parameter, so "<=" is exact here.
        var due = await connection.QueryAsync(
            $"""
            SELECT p.* FROM "VocabularyProgress" p
            WHERE p."UserId" = @owner AND p."NextReviewDate" <= @asOf
              AND {OwnedWordInLanguage("p")} AND {Reachable("p")}
            """,
            DeviceRows.ReadVocabularyProgress, default,
            ("@owner", owner), ("@key", key), ("@asOf", asOfDate)).ConfigureAwait(false);
        due = due.Where(progress => !VocabularyKnownRule.IsKnown(progress, mode)).ToList();
        await IncludeAsync(connection, owner, due, default).ConfigureAwait(false);
        return due;
    }

    public async Task<List<VocabularyProgress>> GetUnseenMappedVocabularyAsync(
        string userId = "", int limit = 15, CancellationToken ct = default)
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetUnseenMappedVocabularyAsync), ct)
            .ConfigureAwait(false);
        if (connection is null || limit <= 0)
            return [];
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, ct).ConfigureAwait(false));

        var candidates = await connection.QueryAsync(
            $"""
            SELECT m."VocabularyWordId" AS "WordId", MIN(m."ResourceId") AS "ResourceId"
            FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId" AND r."UserProfileId" = @owner
            WHERE EXISTS (SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = m."VocabularyWordId"
                          AND w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")})
              AND NOT EXISTS (SELECT 1 FROM "VocabularyProgress" p
                              WHERE p."UserId" = @owner AND p."VocabularyWordId" = m."VocabularyWordId")
            GROUP BY m."VocabularyWordId"
            ORDER BY m."VocabularyWordId"
            LIMIT @limit
            """,
            reader => (WordId: reader.Str("WordId"), ResourceId: reader.Str("ResourceId")),
            ct, ("@owner", owner), ("@key", key), ("@limit", limit)).ConfigureAwait(false);
        if (candidates.Count == 0)
            return [];

        var wordsById = new Dictionary<string, VocabularyWord>(StringComparer.Ordinal);
        foreach (var batch in candidates.Select(c => c.WordId).Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("id", batch);
            foreach (var word in await connection.QueryAsync(
                $"SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({placeholders})",
                DeviceRows.ReadVocabularyWord, ct, [("@owner", owner), .. args]).ConfigureAwait(false))
                wordsById[word.Id] = word;
        }

        var now = planDate().UtcNow;
        var unseen = new List<VocabularyProgress>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (!wordsById.TryGetValue(candidate.WordId, out var word))
                continue;
            var syntheticProgressId = $"unseen-{candidate.WordId}";
            unseen.Add(new VocabularyProgress
            {
                Id = syntheticProgressId,
                VocabularyWordId = candidate.WordId,
                UserId = owner,
                MasteryScore = 0f,
                TotalAttempts = 0,
                CorrectAttempts = 0,
                CurrentStreak = 0f,
                ProductionInStreak = 0,
                ReviewInterval = 1,
                EaseFactor = 2.5f,
                NextReviewDate = null,
                FirstSeenAt = now,
                LastPracticedAt = DateTime.MinValue,
                CreatedAt = now,
                UpdatedAt = now,
                VocabularyWord = word,
                LearningContexts =
                [
                    new()
                    {
                        Id = $"unseen-context-{candidate.WordId}",
                        VocabularyProgressId = syntheticProgressId,
                        LearningResourceId = candidate.ResourceId,
                        Activity = "VocabularyReview",
                        InputMode = "Bootstrap",
                        LearnedAt = now,
                        CreatedAt = now,
                        UpdatedAt = now
                    }
                ]
            });
        }
        return unseen;
    }

    public async Task<IReadOnlyDictionary<string, ResourceWordStats>> GetResourceWordStatsAsync(
        string userProfileId, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken = default)
    {
        var none = new Dictionary<string, ResourceWordStats>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(userProfileId) || resourceIds.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(userProfileId))
                logger.LogWarning("{Method} called without an owner: nothing was read.", nameof(GetResourceWordStatsAsync));
            return none;
        }
        await using var connection = await _access.OpenAsync(userProfileId, nameof(GetResourceWordStatsAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return none;

        var ids = resourceIds.Distinct(StringComparer.Ordinal).ToArray();
        var owned = new List<string>();
        foreach (var batch in ids.Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("res", batch);
            owned.AddRange(await connection.QueryAsync(
                $"SELECT \"Id\" FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({placeholders})",
                reader => reader.Str("Id"), cancellationToken, [("@owner", userProfileId), .. args])
                .ConfigureAwait(false));
        }
        if (owned.Count == 0)
            return none;

        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, userProfileId, cancellationToken).ConfigureAwait(false));
        var words = new List<(string ResourceId, string WordId)>();
        foreach (var batch in owned.Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("res", batch);
            words.AddRange(await connection.QueryAsync(
                $"""
                SELECT m."ResourceId", m."VocabularyWordId" FROM "ResourceVocabularyMapping" m
                WHERE m."ResourceId" IN ({placeholders})
                  AND EXISTS (SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = m."VocabularyWordId"
                              AND w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")})
                """,
                reader => (ResourceId: reader.Str("ResourceId"), WordId: reader.Str("VocabularyWordId")),
                cancellationToken, [("@owner", userProfileId), ("@key", key), .. args]).ConfigureAwait(false));
        }

        var wordIds = words.Select(row => row.WordId).Distinct(StringComparer.Ordinal).ToArray();
        var progress = new List<(string WordId, VerificationStatus Mark, float Mastery, int Streak, int Attempts)>();
        foreach (var batch in wordIds.Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("word", batch);
            progress.AddRange(await connection.QueryAsync(
                $"""
                SELECT "VocabularyWordId", "VerificationState", "MasteryScore", "ProductionInStreak", "TotalAttempts"
                FROM "VocabularyProgress" WHERE "UserId" = @owner AND "VocabularyWordId" IN ({placeholders})
                """,
                reader => (WordId: reader.Str("VocabularyWordId"), Mark: (VerificationStatus)reader.Int("VerificationState"),
                    Mastery: reader.Float("MasteryScore"), Streak: reader.Int("ProductionInStreak"),
                    Attempts: reader.Int("TotalAttempts")),
                cancellationToken, [("@owner", userProfileId), .. args]).ConfigureAwait(false));
        }
        var mode = await ReadModeAsync(connection, userProfileId, cancellationToken).ConfigureAwait(false);
        var known = progress
            .Where(row => VocabularyKnownRule.IsKnown(mode, row.Mark, row.Mastery, row.Streak, row.Attempts))
            .Select(row => row.WordId)
            .ToHashSet(StringComparer.Ordinal);

        var stats = owned.ToDictionary(id => id, _ => new ResourceWordStats(0, 0), StringComparer.Ordinal);
        foreach (var group in words.GroupBy(row => row.ResourceId, StringComparer.Ordinal))
        {
            var distinct = group.Select(row => row.WordId).Distinct(StringComparer.Ordinal).ToArray();
            stats[group.Key] = new(distinct.Length, distinct.Count(known.Contains));
        }
        return stats;
    }

    public async Task<List<VocabularyProgress>> GetByWordIdsForUserAsync(
        List<string> vocabularyWordIds, string? userId = null)
    {
        var owner = userId ?? _access.ActiveOwner;
        if (string.IsNullOrEmpty(owner))
        {
            logger.LogWarning("{Method} called without an active user: nothing was read.", nameof(GetByWordIdsForUserAsync));
            return [];
        }
        if (vocabularyWordIds.Count == 0)
            return [];
        await using var connection = await _access.OpenAsync(owner, nameof(GetByWordIdsForUserAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return [];

        var results = new List<VocabularyProgress>();
        foreach (var batch in vocabularyWordIds.Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("word", batch);
            results.AddRange(await connection.QueryAsync(
                $"""
                SELECT p.* FROM "VocabularyProgress" p
                WHERE p."UserId" = @owner
                  AND EXISTS (SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = p."VocabularyWordId" AND w."UserProfileId" = @owner)
                  AND p."VocabularyWordId" IN ({placeholders})
                """,
                DeviceRows.ReadVocabularyProgress, default, [("@owner", owner), .. args]).ConfigureAwait(false));
        }
        await IncludeAsync(connection, owner, results, default).ConfigureAwait(false);
        return results;
    }

    public async Task<LearningMode> GetLearningModeAsync(string userId = "", CancellationToken ct = default)
    {
        var owner = _access.Resolve(userId);
        if (string.IsNullOrWhiteSpace(owner))
            return LearningMode.LearnerLed;
        await using var connection = await _access.OpenAsync(owner, nameof(GetLearningModeAsync), ct)
            .ConfigureAwait(false);
        return connection is null
            ? LearningMode.LearnerLed
            : await ReadModeAsync(connection, owner, ct).ConfigureAwait(false);
    }

    // The mode on the learner's own profile; learner-led when it has not arrived yet.
    private static async Task<LearningMode> ReadModeAsync(
        SqliteConnection connection, string owner, CancellationToken cancellationToken)
    {
        var stored = await connection.FirstOrDefaultAsync(
            "SELECT \"LearningMode\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            reader => reader.StrOrNull("LearningMode"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return DeviceRows.ReadLearningMode(stored);
    }

    /// <summary>
    /// Fills what the EF queries Include: each row's word, and its learning contexts with their
    /// resources. The words are the learner's own; contexts and resources are reached through
    /// the learner's own progress rows.
    /// </summary>
    private static async Task IncludeAsync(
        SqliteConnection connection, string owner, List<VocabularyProgress> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
            return;
        var words = new Dictionary<string, VocabularyWord>(StringComparer.Ordinal);
        foreach (var batch in rows.Select(row => row.VocabularyWordId).Distinct(StringComparer.Ordinal).Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("word", batch);
            foreach (var word in await connection.QueryAsync(
                $"SELECT * FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({placeholders})",
                DeviceRows.ReadVocabularyWord, cancellationToken, [("@owner", owner), .. args]).ConfigureAwait(false))
                words[word.Id] = word;
        }

        var byProgress = rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var contexts = new List<VocabularyLearningContext>();
        foreach (var batch in rows.Select(row => row.Id).Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("progress", batch);
            contexts.AddRange(await connection.QueryAsync(
                $"SELECT * FROM \"VocabularyLearningContext\" WHERE \"VocabularyProgressId\" IN ({placeholders})",
                DeviceRows.ReadVocabularyLearningContext, cancellationToken, args).ConfigureAwait(false));
        }

        var resources = new Dictionary<string, LearningResource>(StringComparer.Ordinal);
        foreach (var batch in contexts.Select(c => c.LearningResourceId).OfType<string>()
                     .Distinct(StringComparer.Ordinal).Chunk(BatchSize))
        {
            var (placeholders, args) = Sql.InList("res", batch);
            foreach (var resource in await connection.QueryAsync(
                $"SELECT * FROM \"LearningResource\" WHERE \"Id\" IN ({placeholders})",
                DeviceRows.ReadLearningResource, cancellationToken, args).ConfigureAwait(false))
                resources[resource.Id] = resource;
        }

        foreach (var context in contexts)
        {
            if (!byProgress.TryGetValue(context.VocabularyProgressId, out var progress))
                continue;
            context.VocabularyProgress = progress;
            if (context.LearningResourceId is { } resourceId && resources.TryGetValue(resourceId, out var resource))
                context.LearningResource = resource;
            progress.LearningContexts.Add(context);
        }
        foreach (var progress in rows)
            if (words.TryGetValue(progress.VocabularyWordId, out var word))
                progress.VocabularyWord = word;
    }
}
