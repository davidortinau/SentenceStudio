using SentenceStudio.Services.Plans;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.PlanGeneration;

namespace SentenceStudio.Native.Device.Plans;

/// <summary>
/// <see cref="IPlanBuildQueries"/> in SQL on the owner's device database: the same rows, filters
/// and order as <see cref="EfPlanBuildQueries"/>.
/// </summary>
public sealed class DevicePlanBuildQueries(DeviceDatabases databases, ILogger<DevicePlanBuildQueries> logger)
    : IPlanBuildQueries
{
    // IN lists are cut well below SQLite's parameter limit.
    private const int Chunk = 500;

    public async Task<List<PlanResourceUse>> GetResourceUsesAsync(string userId, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetResourceUsesAsync)))
            return [];
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        return await connection.QueryAsync(
            """
            SELECT "ResourceId", "Date" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "ResourceId" IS NOT NULL AND "ResourceId" <> ''
            ORDER BY "Date" DESC
            """,
            reader => new PlanResourceUse(reader.Str("ResourceId"), reader.Time("Date")), ct,
            ("@owner", userId)).ConfigureAwait(false);
    }

    public async Task<Dictionary<string, int>> GetResourceVocabularyCountsAsync(
        string userId, string? language, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetResourceVocabularyCountsAsync)))
            return [];
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        var rows = await connection.QueryAsync(
            $"""
            SELECT m."ResourceId", COUNT(*) AS "Count" FROM "ResourceVocabularyMapping" m
            WHERE EXISTS (SELECT 1 FROM "VocabularyWord" w
                WHERE w."Id" = m."VocabularyWordId" AND w."UserProfileId" = @owner{WordInLanguage("w", language)})
            GROUP BY m."ResourceId"
            """,
            reader => (Resource: reader.Str("ResourceId"), Count: reader.Int("Count")), ct,
            ("@owner", userId), ("@language", LanguageKey(language))).ConfigureAwait(false);
        return rows.ToDictionary(row => row.Resource, row => row.Count);
    }

    public async Task<string?> GetLatestSkillIdAsync(string userId, string? resourceId, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetLatestSkillIdAsync)))
            return null;
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        var forResource = resourceId is null ? string.Empty : " AND \"ResourceId\" = @resource";
        return await connection.FirstOrDefaultAsync(
            $"""
            SELECT "SkillId" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "SkillId" IS NOT NULL AND "SkillId" <> ''{forResource}
            ORDER BY "Date" DESC LIMIT 1
            """,
            reader => reader.Str("SkillId"), ct,
            ("@owner", userId), ("@resource", resourceId)).ConfigureAwait(false);
    }

    public async Task<List<string>> GetActivityTypesAsync(
        string userId, DateTime from, DateTime until, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetActivityTypesAsync)))
            return [];
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        return await connection.QueryAsync(
            """
            SELECT "ActivityType" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "Date" >= @from AND "Date" < @until
            """,
            reader => reader.Str("ActivityType"), ct,
            ("@owner", userId), ("@from", from), ("@until", until)).ConfigureAwait(false);
    }

    public async Task<List<string>> GetActivityTypesOnAsync(string userId, DateTime date, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetActivityTypesOnAsync)))
            return [];
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        return await connection.QueryAsync(
            """
            SELECT "ActivityType" FROM "DailyPlanCompletion"
            WHERE "UserProfileId" = @owner AND "Date" = @date
            """,
            reader => reader.Str("ActivityType"), ct,
            ("@owner", userId), ("@date", date)).ConfigureAwait(false);
    }

    public async Task<List<string>> GetLastPlanActivityTypesAsync(string userId, string? language, DateTime before, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetLastPlanActivityTypesAsync)))
            return [];
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        // Stored days differ in width, so only the day part is compared.
        return await connection.QueryAsync(
            """
            WITH steps AS (
                SELECT "ActivityType", substr("Date", 1, 10) AS "Day" FROM "DailyPlanCompletion"
                WHERE "UserProfileId" = @owner AND "Language" IS @language AND substr("Date", 1, 10) < @before AND "IsArchived" = 0
                    AND "Priority" < @extra AND substr("PlanItemId", 1, 6) <> 'adhoc-')
            SELECT "ActivityType" FROM steps WHERE "Day" = (SELECT MAX("Day") FROM steps)
            """,
            reader => reader.Str("ActivityType"), ct, ("@owner", userId), ("@language", language),
            ("@before", DeviceValues.Date(DateOnly.FromDateTime(before))), ("@extra", PlanStepTypes.FirstExtraPriority)).ConfigureAwait(false);
    }

    public async Task<List<string>> GetOwnedWordIdsAsync(
        string userId, string? language, IReadOnlyCollection<string> wordIds, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(GetOwnedWordIdsAsync)) || wordIds.Count == 0)
            return [];
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        var owned = new List<string>();
        foreach (var chunk in wordIds.Chunk(Chunk))
        {
            var (placeholders, args) = Sql.InList("id", chunk);
            owned.AddRange(await connection.QueryAsync(
                $"""
                SELECT w."Id" FROM "VocabularyWord" w
                WHERE w."UserProfileId" = @owner AND w."Id" IN ({placeholders}){WordInLanguage("w", language)}
                """,
                reader => reader.Str("Id"), ct,
                [("@owner", userId), ("@language", LanguageKey(language)), .. args]).ConfigureAwait(false));
        }
        return owned;
    }

    public async Task<bool> AnyNumbersDueAsync(string userId, DateTime dueBy, CancellationToken ct)
    {
        if (!HasOwner(userId, nameof(AnyNumbersDueAsync)))
            return false;
        await using var connection = await OpenAsync(userId, ct).ConfigureAwait(false);
        return await connection.ExistsAsync(
            """
            SELECT 1 FROM "NumberMasteryProgress" WHERE "UserProfileId" = @owner AND "DueDate" <= @due
            """,
            ct, ("@owner", userId), ("@due", dueBy)).ConfigureAwait(false);
    }

    /// <summary>
    /// <see cref="TargetLanguageScope"/>'s word rule in SQL, as an <c>AND</c> clause over the word
    /// alias (nothing when the language is null): the word's own language, or, when it has none,
    /// that of one of the owner's resources other than the smart lists that it belongs to.
    /// </summary>
    internal static string WordInLanguage(string word, string? language) =>
        LanguageKey(language) is null
            ? string.Empty
            : $" AND (lower(trim({word}.\"Language\")) = @language"
              + $" OR (({word}.\"Language\" IS NULL OR trim({word}.\"Language\") = '')"
              + " AND EXISTS (SELECT 1 FROM \"ResourceVocabularyMapping\" wm"
              + " JOIN \"LearningResource\" wr ON wr.\"Id\" = wm.\"ResourceId\""
              + $" WHERE wm.\"VocabularyWordId\" = {word}.\"Id\" AND wr.\"IsSmartResource\" = 0"
              + $" AND wr.\"UserProfileId\" = {word}.\"UserProfileId\""
              + " AND lower(trim(wr.\"Language\")) = @language)))";

    internal static string? LanguageKey(string? language) =>
        TargetLanguageScope.Normalize(language)?.ToLowerInvariant();

    private async Task<SqliteConnection> OpenAsync(string owner, CancellationToken ct)
    {
        var database = await databases.ForOwnerAsync(owner, ct).ConfigureAwait(false);
        return await database.OpenAsync(ct).ConfigureAwait(false);
    }

    private bool HasOwner(string userId, string query)
    {
        if (!string.IsNullOrWhiteSpace(userId))
            return true;
        logger.LogWarning("Plan query {Query} ran without an owner; no rows returned.", query);
        return false;
    }
}
