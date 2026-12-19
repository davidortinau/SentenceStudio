using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>The quiz presenter's reads (<see cref="INativeQuizQueries"/>) on the owner's device database.</summary>
public sealed class DeviceQuizQueries(DeviceDatabases databases, ILogger<DeviceQuizQueries> logger) : INativeQuizQueries
{
    private const string ActivityType = "VocabularyReview";
    private const int MaxQuizHintWordIds = 20;
    private const int MaxQuizHintsPerWord = 3;

    public async Task<string?> FindActivePlanRowIdAsync(
        string userId, DateOnly planDate, string planItemId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(userId, cancellationToken).ConfigureAwait(false);
        return await DeviceQuizRows.SingleOrDefaultAsync(connection, null,
            """
            SELECT "Id" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
              AND "IsArchived" = 0
            """, r => r.Str("Id"), cancellationToken,
            ("@owner", userId), ("@date", DeviceValues.Date(planDate)), ("@item", planItemId)).ConfigureAwait(false);
    }

    public async Task<(string Id, string PlanItemId)?> FindAdHocRowAsync(
        string userId, DateOnly planDate, string rowId, string adHocPlanItemId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(userId, cancellationToken).ConfigureAwait(false);
        return await DeviceQuizRows.SingleOrDefaultAsync(connection, null,
            """
            SELECT "Id", "PlanItemId" FROM "DailyPlanCompletion"
            WHERE "Id" = @id AND "UserProfileId" = @owner AND substr("Date", 1, 10) = @date
              AND "PlanItemId" = @item AND substr("PlanItemId", 1, 6) = 'adhoc-'
              AND "ActivityType" = @type AND "IsArchived" = 0
            """, r => ((string Id, string PlanItemId)?)(r.Str("Id"), r.Str("PlanItemId")), cancellationToken,
            ("@id", rowId), ("@owner", userId), ("@date", DeviceValues.Date(planDate)),
            ("@item", adHocPlanItemId), ("@type", ActivityType)).ConfigureAwait(false);
    }

    public async Task<string?> FindAdHocRowIdAsync(
        string userId, DateOnly planDate, string adHocPlanItemId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(userId, cancellationToken).ConfigureAwait(false);
        return await DeviceQuizRows.SingleOrDefaultAsync(connection, null,
            """
            SELECT "Id" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
              AND "ActivityType" = @type AND "IsArchived" = 0
            """, r => r.Str("Id"), cancellationToken,
            ("@owner", userId), ("@date", DeviceValues.Date(planDate)), ("@item", adHocPlanItemId),
            ("@type", ActivityType)).ConfigureAwait(false);
    }

    /// <summary>
    /// ExampleSentenceRepository.GetQuizHintsForWordsAsync: the owner's own unflagged,
    /// non-blank sentences on their own words, ranked per word as there.
    /// </summary>
    public async Task<IReadOnlyList<VocabQuizSentenceHint>> GetQuizHintsForWordsAsync(
        string userId, IEnumerable<string> vocabularyWordIds, string? targetCefrLevel,
        int maxHintsPerWord, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(userId))
        {
            logger.LogWarning("Quiz hints asked with no owner; none returned.");
            return [];
        }
        var requested = vocabularyWordIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? [];
        if (requested.Count == 0 || requested.Count > MaxQuizHintWordIds
            || maxHintsPerWord is < 1 or > MaxQuizHintsPerWord)
        {
            logger.LogWarning("Quiz hints asked for {Count} words, {Max} per word; none returned.",
                requested.Count, maxHintsPerWord);
            return [];
        }
        var owner = userId.Trim();
        await using var connection = await OpenAsync(owner, cancellationToken).ConfigureAwait(false);
        if (!await connection.ExistsAsync("SELECT 1 FROM \"UserProfile\" WHERE \"Id\" = @owner",
                cancellationToken, ("@owner", owner)).ConfigureAwait(false))
        {
            logger.LogWarning("Quiz hints asked for an unknown owner; none returned.");
            return [];
        }
        var words = Sql.InList("w", requested);
        var candidates = await connection.QueryAsync(
            $"""
            SELECT s."Id", s."VocabularyWordId", s."TargetSentence", s."DifficultyLevel", s."IsCore", s."Status",
                   s."CreatedAt"
            FROM "ExampleSentence" s
            WHERE s."VocabularyWordId" IN ({words.Placeholders})
              AND s."UserProfileId" = @owner
              AND EXISTS (SELECT 1 FROM "VocabularyWord" v WHERE v."Id" = s."VocabularyWordId" AND v."UserProfileId" = @owner)
              AND trim(s."TargetSentence") <> ''
              AND s."IsFlagged" = 0
            """, r => new Candidate(r.Str("Id"), r.Str("VocabularyWordId"), r.Str("TargetSentence"),
                r.IntOrNull("DifficultyLevel"), r.Bool("IsCore"), (ExampleSentenceStatus)r.Int("Status"),
                r.Time("CreatedAt")),
            cancellationToken, [("@owner", owner), .. words.Args]).ConfigureAwait(false);

        var targetDifficulty = MapCefrToDifficulty(targetCefrLevel);
        var wordOrder = requested.Select((id, index) => (id, index))
            .ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
        return candidates
            .DistinctBy(candidate => candidate.ExampleSentenceId)
            .GroupBy(candidate => candidate.VocabularyWordId, StringComparer.Ordinal)
            .OrderBy(group => wordOrder[group.Key])
            .SelectMany(group => Rank(group, targetDifficulty)
                .Take(maxHintsPerWord)
                .Select(candidate => new VocabQuizSentenceHint(
                    candidate.ExampleSentenceId, candidate.VocabularyWordId, candidate.TargetSentence.Trim())))
            .ToList();
    }

    // ExampleSentenceRepository's private ranking, kept identical (see the report's needs: share it).
    private static int? MapCefrToDifficulty(string? level) =>
        string.IsNullOrWhiteSpace(level) ? null : level.Trim().ToUpperInvariant() switch
        {
            "A1" => 1,
            "A2" => 2,
            "B1" => 3,
            "B2" => 4,
            "C1" or "C2" => 5,
            _ => null
        };

    private static IOrderedEnumerable<Candidate> Rank(IEnumerable<Candidate> candidates, int? targetDifficulty)
    {
        var ranked = candidates.OrderBy(c => c.Status == ExampleSentenceStatus.Suggested ? 1 : 0);
        if (targetDifficulty.HasValue)
            ranked = ranked
                .ThenBy(c => IsKnownDifficulty(c.DifficultyLevel) ? 0 : 1)
                .ThenBy(c => IsKnownDifficulty(c.DifficultyLevel)
                    ? Math.Abs(c.DifficultyLevel!.Value - targetDifficulty.Value)
                    : int.MaxValue);
        return ranked
            .ThenByDescending(c => c.IsCore)
            .ThenByDescending(c => c.Status == ExampleSentenceStatus.Verified)
            .ThenBy(c => c.CreatedAt)
            .ThenBy(c => c.ExampleSentenceId, StringComparer.Ordinal);
    }

    private static bool IsKnownDifficulty(int? level) => level is >= 1 and <= 5;

    private async Task<Microsoft.Data.Sqlite.SqliteConnection> OpenAsync(string owner, CancellationToken cancellationToken)
    {
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        return await database.OpenAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record Candidate(string ExampleSentenceId, string VocabularyWordId, string TargetSentence,
        int? DifficultyLevel, bool IsCore, ExampleSentenceStatus Status, DateTime CreatedAt);
}
