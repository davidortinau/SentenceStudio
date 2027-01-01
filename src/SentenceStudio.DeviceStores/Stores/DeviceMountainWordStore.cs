using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// The mountain's words in plain SQL on the learner's device database: for the Library, for today on Study, and
/// with their past. A few reads however many words there are; what they mean is shared
/// (<see cref="MountainWords"/>, <see cref="TodaysWords"/>, <see cref="MountainHistory"/>).
/// </summary>
public sealed class DeviceMountainWordStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceMountainWordStore> logger)
    : IMountainWordStore, ITodaysMountainStore, IMountainHistoryStore
{
    // SQLite takes 32,766 parameters; the IDs named are today's few.
    private const int MostIds = 30000;

    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(
        string userProfileId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(userProfileId, nameof(GetMountainWordsAsync), cancellationToken)
            .ConfigureAwait(false);
        return connection is null ? []
            : (await ReadAsync(connection, userProfileId, null, [], false, cancellationToken).ConfigureAwait(false)).Words;
    }

    public async Task<TodaysWords> GetTodaysWordsAsync(string userProfileId, TodaysSet set, IPlanDateContext date,
        CancellationToken cancellationToken = default)
    {
        if (set.IsEmpty)
            return TodaysWords.None;
        await using var connection = await _access.OpenAsync(userProfileId, nameof(GetTodaysWordsAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return TodaysWords.None;
        var (ids, idArgs) = Sql.InList("id", (set.WordIds.Count > 0 ? set.WordIds : set.ResourceIds).Take(MostIds));
        var only = set.WordIds.Count > 0 ? $"w.\"Id\" IN ({ids})"
            : $"""
              EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" sm JOIN "LearningResource" sr ON sr."Id" = sm."ResourceId"
                      WHERE sm."VocabularyWordId" = w."Id" AND sr."UserProfileId" = @owner AND sr."Id" IN ({ids}))
              """;
        var words = (await ReadAsync(connection, userProfileId, only, idArgs, false, cancellationToken).ConfigureAwait(false)).Words;
        var start = DateTime.SpecifyKind(date.ToUtcMidnight(date.UserLocalDate), DateTimeKind.Utc);
        // Stored times can differ in width, so the text narrows to a day before or after and the time read decides.
        var answers = await connection.QueryAsync(
            """
            SELECT p."VocabularyWordId", c."LearnedAt" FROM "VocabularyProgress" p
            JOIN "VocabularyLearningContext" c ON c."VocabularyProgressId" = p."Id"
            WHERE p."UserId" = @owner AND p."TotalAttempts" > 0 AND p."LastPracticedAt" >= @early AND c."LearnedAt" < @late
              AND lower(c."InputMode") <> 'passive' AND lower(coalesce(c."ContextType", '')) <> 'exposure'
            """,
            reader => (reader.GetString(0), reader.Time("LearnedAt")), cancellationToken,
            ("@owner", userProfileId), ("@early", start.AddDays(-1)), ("@late", start.AddDays(2))).ConfigureAwait(false);
        var reviewed = await connection.QueryAsync(
            """
            SELECT DISTINCT "VocabularyWordId" FROM "DailyReviewAnswer"
            WHERE "UserProfileId" = @owner AND "SessionDay" = @day AND "WasCorrect" IS NOT NULL
            """, reader => reader.GetString(0), cancellationToken,
            ("@owner", userProfileId), ("@day", DailyReviewRules.DayKey(date.UserLocalDate))).ConfigureAwait(false);
        var known = await connection.QueryAsync(
            """
            SELECT "VocabularyWordId", "ChangedAt" FROM "VocabularyStageChange"
            WHERE "UserProfileId" = @owner AND "ToStage" = 'Known' AND "ChangedAt" >= @early
            """,
            reader => (reader.GetString(0), reader.Time("ChangedAt")), cancellationToken,
            ("@owner", userProfileId), ("@early", start.AddDays(-1))).ConfigureAwait(false);
        return TodaysWords.From(words, answers, known, start, reviewed);
    }

    public async Task<MountainHistory> GetMountainHistoryAsync(string userProfileId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(userProfileId, nameof(GetMountainHistoryAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return MountainHistory.None;
        var (words, practice) = await ReadAsync(connection, userProfileId, null, [], true, cancellationToken).ConfigureAwait(false);
        var changes = await connection.QueryAsync(
            """
            SELECT "VocabularyWordId", "FromStage", "ToStage", "ChangedAt" FROM "VocabularyStageChange"
            WHERE "UserProfileId" = @owner ORDER BY "ChangedAt", "Id"
            """,
            reader => (WordId: reader.GetString(0), new MountainChange(Enum.Parse<VocabularyStage>(reader.GetString(1)),
                Enum.Parse<VocabularyStage>(reader.GetString(2)), reader.Time("ChangedAt"))),
            cancellationToken, ("@owner", userProfileId)).ConfigureAwait(false);
        return MountainHistory.From(words, practice, changes, changes.Count == 0 ? null : changes.Min(change => change.Item2.At));
    }

    /// <param name="only">Which of the met words, as a condition on <c>w</c>; null for all.</param>
    private static async Task<(IReadOnlyList<MountainWord> Words, List<MountainWords.Practice> Practice)> ReadAsync(
        SqliteConnection connection, string owner, string? only, (string, object?)[] onlyArgs, bool past, CancellationToken cancellationToken)
    {
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
        var mode = DeviceRows.ReadLearningMode(await connection.FirstOrDefaultAsync(
            """SELECT "LearningMode" FROM "UserProfile" WHERE "Id" = @owner""", reader => reader.StrOrNull("LearningMode"),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false));
        var words = await connection.QueryAsync(
            $"""
            SELECT w."Id", w."TargetLanguageTerm", w."NativeLanguageTerm", w."CreatedAt" FROM "VocabularyWord" w
            WHERE {DeviceStoreAccess.MetWord("w")} AND {only ?? "1 = 1"}
            """,
            reader => new MountainWords.Word(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), DeviceValues.ParseTime(reader.GetString(3))),
            cancellationToken, [("@owner", owner), ("@key", key), .. onlyArgs]).ConfigureAwait(false);
        if (words.Count == 0)
            return ([], []);
        // All of the learner's rows, or those of the words asked for.
        string Of(string column) => only is null ? "1 = 1"
            : $"{column} IN (SELECT w.\"Id\" FROM \"VocabularyWord\" w WHERE w.\"UserProfileId\" = @owner AND {only})";
        var practice = await connection.QueryAsync(
            $"""
            SELECT "VocabularyWordId", "VerificationState", "MasteryScore", "ProductionInStreak", "TotalAttempts", "LastPracticedAt",
                "FirstSeenAt", "MasteredAt", "UserDeclaredAt"
            FROM "VocabularyProgress" WHERE "UserId" = @owner AND {Of("\"VocabularyWordId\"")}
            """,
            reader =>
            {
                var row = new MountainWords.Practice(reader.GetString(0), (VerificationStatus)reader.GetInt32(1), (float)reader.GetDouble(2),
                    reader.GetInt32(3), reader.GetInt32(4), reader.TimeOrNull("LastPracticedAt"));
                return !past ? row : row with { FirstSeenAt = reader.TimeOrNull("FirstSeenAt"), MasteredAt = reader.TimeOrNull("MasteredAt"),
                    DeclaredAt = reader.TimeOrNull("UserDeclaredAt") };
            },
            cancellationToken, [("@owner", owner), .. onlyArgs]).ConfigureAwait(false);
        var resources = await connection.QueryAsync(
            """
            SELECT "Id", "SourceKind", "MediaType", "CreatedAt" FROM "LearningResource"
            WHERE "UserProfileId" = @owner AND "IsSmartResource" = 0
            """,
            reader => new WordSources.Resource(reader.Str("Id"), reader.StrOrNull("SourceKind"), reader.StrOrNull("MediaType"),
                false, reader.Time("CreatedAt")),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var links = await connection.QueryAsync(
            $"""
            SELECT m."VocabularyWordId", m."ResourceId" FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId"
            WHERE r."UserProfileId" = @owner AND r."IsSmartResource" = 0 AND {Of("m.\"VocabularyWordId\"")}
            """,
            reader => (reader.GetString(0), reader.GetString(1)), cancellationToken, [("@owner", owner), .. onlyArgs]).ConfigureAwait(false);
        return (MountainWords.From(words, practice, resources, links, mode), practice);
    }
}
