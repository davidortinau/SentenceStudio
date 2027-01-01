using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.DailyReview;

/// <summary>
/// <see cref="IDailyReviewStore"/> on the owner's device database, reading what the web's EF version
/// reads. The session and the word's visit are queued as row changes, an answer as history
/// (docs/sync-contract.md).
/// </summary>
public sealed class DeviceDailyReviewStore(DeviceDatabases databases, IUserScopeProvider scope,
    ILogger<DeviceDailyReviewStore> logger) : IDailyReviewStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<DailyReviewDay?> ReadDayAsync(string owner, IPlanDateContext date, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(owner, "Daily Review", cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return null;
        Task<List<T>> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] args) =>
            connection.QueryAsync(sql, map, cancellationToken, [("@owner", owner), .. args]);
        var profile = (await Query("SELECT \"TargetLanguage\", \"NativeLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            r => (Target: r.StrOrNull("TargetLanguage"), Native: r.StrOrNull("NativeLanguage"))).ConfigureAwait(false)).FirstOrDefault();
        if (PlanLanguageRules.Normalize(profile.Target) is not { } language)
            return null;
        var languageKey = DeviceStoreAccess.LanguageKey(language);

        var today = date.UserLocalDate;
        // Stored days differ in width (some end in a fraction), so only the day part is compared.
        const string steps = "FROM \"DailyPlanCompletion\" WHERE \"UserProfileId\" = @owner AND \"Language\" = @language AND substr(\"PlanItemId\", 1, 6) <> 'adhoc-'";
        var source = (await Query($"SELECT MAX(\"Date\") AS \"Date\" {steps} AND \"IsCompleted\" = 1 AND substr(\"Date\", 1, 10) < @today",
            r => r.StrOrNull("Date"), ("@language", language), ("@today", DailyReviewRules.DayKey(today))).ConfigureAwait(false)).FirstOrDefault();
        var sourceDay = source is null ? (DateOnly?)null : DateOnly.FromDateTime(DeviceValues.ParseTime(source));
        var todaysSteps = (await Query($"SELECT \"ActivityType\", \"IsCompleted\" {steps} AND substr(\"Date\", 1, 10) = @today AND \"IsArchived\" = 0 AND \"Priority\" < {PlanStepTypes.FirstExtraPriority}",
                r => (Type: r.Str("ActivityType"), Done: r.Bool("IsCompleted")), ("@language", language), ("@today", DailyReviewRules.DayKey(today)))
            .ConfigureAwait(false)).Where(step => PlanStepTypes.IsKnown(step.Type)).ToList();

        async Task<List<(string WordId, DateTime At)>> MissesAsync(DateOnly day)
        {
            var from = date.ToUtcMidnight(day);
            var until = date.ToUtcMidnight(day.AddDays(1));
            // Stored times differ in width, so the text comparison only narrows; the cut is on the parsed time.
            var rows = await Query(
                """
                SELECT p."VocabularyWordId", a."LearnedAt" FROM "VocabularyLearningContext" a
                JOIN "VocabularyProgress" p ON p."Id" = a."VocabularyProgressId"
                WHERE p."UserId" = @owner AND a."WasCorrect" = 0 AND a."LearnedAt" >= @from AND a."LearnedAt" < @until
                """, r => (WordId: r.Str("VocabularyWordId"), At: r.Time("LearnedAt")),
                ("@from", from.AddDays(-1)), ("@until", until.AddDays(1))).ConfigureAwait(false);
            return [.. rows.Where(row => row.At >= from && row.At < until)];
        }
        var misses = sourceDay is { } day ? await MissesAsync(day).ConfigureAwait(false) : [];
        var todays = await MissesAsync(today).ConfigureAwait(false);
        var began = date.ToUtcMidnight(today);
        var reviews = (await Query("SELECT * FROM \"DailyReviewWord\" WHERE \"UserProfileId\" = @owner AND \"Language\" = @language",
            ReadWord, ("@language", language)).ConfigureAwait(false)).Where(row => row.CompletedAt is null || row.UpdatedAt >= began).ToList();
        var changes = (await Query(
                "SELECT \"VocabularyWordId\", \"FromStage\", \"ChangedAt\" FROM \"VocabularyStageChange\" WHERE \"UserProfileId\" = @owner AND \"ChangedAt\" >= @from ORDER BY \"ChangedAt\", \"Id\"",
                r => (WordId: r.Str("VocabularyWordId"), From: Enum.Parse<VocabularyStage>(r.Str("FromStage")), At: r.Time("ChangedAt")),
                ("@from", began.AddDays(-1))).ConfigureAwait(false)).Where(change => change.At >= began).ToList();
        var key = DailyReviewRules.DayKey(today);
        async Task<string?> SessionAsync(bool quickPass) => (await Query(
            "SELECT \"StateJson\" FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @owner", r => r.Str("StateJson"),
            ("@id", SyncIds.ActivitySession(owner, ActivitySessionTypes.DailyReview, DailyReviewSessionRows.LaunchKey(language, key, quickPass))))
            .ConfigureAwait(false)).FirstOrDefault();
        var session = await SessionAsync(false).ConfigureAwait(false);
        var quick = await SessionAsync(true).ConfigureAwait(false);

        var ids = Sql.InList("w", DailyReviewFacts.WordIds(reviews, misses, todays,
            DailyReviewState.Read(session, owner, key), DailyReviewState.Read(quick, owner, key)));
        var mode = await DeviceQuizRows.LearningModeAsync(connection, null, owner, cancellationToken).ConfigureAwait(false);
        var known = (await Query(
                $"SELECT \"VocabularyWordId\", \"VerificationState\", \"MasteryScore\", \"ProductionInStreak\", \"TotalAttempts\" FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner AND \"VocabularyWordId\" IN ({ids.Placeholders})",
                r => (WordId: r.Str("VocabularyWordId"), Stage: VocabularyKnownRule.StageOf(mode, (VerificationStatus)r.Int("VerificationState"),
                    r.Float("MasteryScore"), r.Int("ProductionInStreak"), r.Int("TotalAttempts"))), ids.Args).ConfigureAwait(false))
            .Where(row => row.Stage == VocabularyStage.Known).Select(row => row.WordId).ToHashSet(StringComparer.Ordinal);
        DailyReviewWordFacts Facts(SqliteDataReader r) => new(r.Str("Id"), r.Str("TargetLanguageTerm"), r.Str("NativeLanguageTerm"),
            r.StrOrNull("PartOfSpeech"), r.StrOrNull("Lemma"), (LexicalUnitType)r.Int("LexicalUnitType"), known.Contains(r.Str("Id")));
        var usable = $"""
            SELECT w."Id", w."TargetLanguageTerm", w."NativeLanguageTerm", w."PartOfSpeech", w."Lemma", w."LexicalUnitType"
            FROM "VocabularyWord" w WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")}
              AND w."TargetLanguageTerm" <> '' AND w."NativeLanguageTerm" <> ''
            """;
        var words = await Query($"{usable} AND w.\"Id\" IN ({ids.Placeholders})", Facts, [("@key", languageKey), .. ids.Args]).ConfigureAwait(false);
        var pool = await Query($"{usable} ORDER BY w.\"Id\" LIMIT {DailyReviewSessionRows.PoolSize}", Facts, ("@key", languageKey)).ConfigureAwait(false);
        var examples = await Query(
            $"SELECT \"Id\", \"VocabularyWordId\", \"TargetSentence\", \"NativeSentence\", \"IsCore\" FROM \"ExampleSentence\" WHERE \"UserProfileId\" = @owner AND \"Status\" <> {(int)ExampleSentenceStatus.Suggested} AND \"TargetSentence\" <> '' AND \"VocabularyWordId\" IN ({ids.Placeholders})",
            r => (Id: r.Str("Id"), WordId: r.Str("VocabularyWordId"), Text: r.Str("TargetSentence"), Meaning: r.StrOrNull("NativeSentence"), Core: r.Bool("IsCore")),
            ids.Args).ConfigureAwait(false);
        var answers = await Query(
            $"SELECT \"VocabularyWordId\", \"SessionDay\", \"Step\", \"WasCorrect\", \"ResponseTimeMs\" FROM \"DailyReviewAnswer\" WHERE \"UserProfileId\" = @owner AND \"SessionDay\" <> @day AND \"Kind\" <> 'quick' AND \"Step\" <> '{DailyReviewAgainRules.LaterStep}' AND \"VocabularyWordId\" IN ({ids.Placeholders})",
            r => (WordId: r.Str("VocabularyWordId"), Day: r.Str("SessionDay"), Step: r.Str("Step"), Right: r.BoolOrNull("WasCorrect"), Ms: r.Int("ResponseTimeMs")),
            [("@day", key), .. ids.Args]).ConfigureAwait(false);
        var loggedSteps = (await Query(
            $"SELECT \"Date\", \"MinutesSpent\" {steps} AND \"ActivityType\" = @type AND \"IsCompleted\" = 1 AND \"MinutesSpent\" > 0 AND substr(\"Date\", 1, 10) < @today ORDER BY \"Date\" DESC LIMIT 10",
            r => (Day: DailyReviewRules.DayKey(DateOnly.FromDateTime(r.Time("Date"))), Spent: r.Int("MinutesSpent")),
            ("@type", ActivitySessionTypes.DailyReview), ("@language", language), ("@today", DailyReviewRules.DayKey(today))).ConfigureAwait(false)).ToList();
        var loggedSessions = new List<string>();
        foreach (var loggedDay in loggedSteps.Select(step => step.Day).Distinct(StringComparer.Ordinal))
            loggedSessions.AddRange(await Query("SELECT \"StateJson\" FROM \"ActivitySession\" WHERE \"UserId\" = @owner AND \"Id\" = @id", r => r.Str("StateJson"),
                ("@id", SyncIds.ActivitySession(owner, ActivitySessionTypes.DailyReview, DailyReviewSessionRows.LaunchKey(language, loggedDay, false)))).ConfigureAwait(false));

        return new DailyReviewFacts
        {
            UserId = owner,
            Language = language,
            NativeLanguage = profile.Native ?? string.Empty,
            Day = today,
            SourceDay = sourceDay,
            Misses = misses,
            TodaysMisses = todays,
            Rows = reviews,
            StageChanges = changes,
            Words = words.ToDictionary(word => word.WordId, StringComparer.Ordinal),
            MissedForms = answers.GroupBy(row => row.WordId, StringComparer.Ordinal)
                .Where(word => word.Where(row => row.Day == word.Max(other => other.Day)).Any(row => row.Right == false && row.Step
                    is nameof(DailyReviewStepKind.MeaningForm) or nameof(DailyReviewStepKind.SpotForms) or nameof(DailyReviewStepKind.TypeForm)))
                .Select(word => word.Key).ToHashSet(StringComparer.Ordinal),
            Earlier = DailyReviewFacts.EarlierOf(answers),
            Examples = examples.GroupBy(row => row.WordId, StringComparer.Ordinal)
                .Select(word => word.OrderByDescending(row => row.Core).ThenBy(row => row.Text.Length).ThenBy(row => row.Id, StringComparer.Ordinal).First())
                .ToDictionary(row => row.WordId, row => (row.Text, row.Meaning), StringComparer.Ordinal),
            Pool = pool,
            SessionJson = session,
            QuickPassJson = quick,
            PlanFinished = todaysSteps.Count > 0 && todaysSteps.TrueForAll(step => step.Done),
            Logged = DailyReviewSessionRows.Logged(owner, loggedSessions, loggedSteps),
        }.Compose();
    }

    public async Task<IReadOnlyList<DailyReviewWordFacts>> ReadKnownVerbsAsync(string owner, string language, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(owner, "Daily Review", cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return [];
        var mode = await DeviceQuizRows.LearningModeAsync(connection, null, owner, cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync(
            $"""
            SELECT w."Id", w."TargetLanguageTerm", w."NativeLanguageTerm", w."PartOfSpeech", w."Lemma", w."LexicalUnitType",
                   p."VerificationState", p."MasteryScore", p."ProductionInStreak", p."TotalAttempts"
            FROM "VocabularyWord" w JOIN "VocabularyProgress" p ON p."VocabularyWordId" = w."Id" AND p."UserId" = @owner
            WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")} AND w."TargetLanguageTerm" LIKE '%다' ORDER BY w."Id"
            """, r => (Word: new DailyReviewWordFacts(r.Str("Id"), r.Str("TargetLanguageTerm"), r.StrOrNull("NativeLanguageTerm") ?? string.Empty,
                    r.StrOrNull("PartOfSpeech"), r.StrOrNull("Lemma"), (LexicalUnitType)r.Int("LexicalUnitType"), true),
                Stage: VocabularyKnownRule.StageOf(mode, (VerificationStatus)r.Int("VerificationState"), r.Float("MasteryScore"),
                    r.Int("ProductionInStreak"), r.Int("TotalAttempts"))),
            cancellationToken, ("@owner", owner), ("@key", DeviceStoreAccess.LanguageKey(language))).ConfigureAwait(false);
        return [.. rows.Where(row => row.Stage == VocabularyStage.Known).Select(row => row.Word)];
    }

    public async Task<DailyReviewAgain?> ReadAgainAsync(string owner, string language, DateOnly day, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(owner, "You again", cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return null;
        (string, object?)[] args = [("@owner", owner), ("@key", DeviceStoreAccess.LanguageKey(language))];
        var links = await connection.QueryAsync(
            """
            SELECT m."VocabularyWordId", r."Id", r."Title", r."SourceKind", r."MediaType"
            FROM "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
            WHERE r."UserProfileId" = @owner AND r."IsSmartResource" = 0 AND r."Transcript" <> '' AND lower(trim(r."Language")) = @key
            ORDER BY r."CreatedAt" DESC, r."Id"
            """, r => new DailyReviewLink(r.Str("VocabularyWordId"), r.Str("Id"), r.StrOrNull("Title"),
                WordSources.OfResource(r.StrOrNull("SourceKind"), r.StrOrNull("MediaType"))), cancellationToken, args).ConfigureAwait(false);
        links.RemoveAll(link => !WordSources.Counts(link.ResourceId, isSmart: false));
        if (links.GroupBy(link => link.WordId, StringComparer.Ordinal).All(word => word.Count() < 2))
            return null;
        var words = await connection.QueryAsync(
            $"""
            SELECT w."Id", w."TargetLanguageTerm", w."NativeLanguageTerm", w."PartOfSpeech", w."Lemma", w."LexicalUnitType"
            FROM "VocabularyWord" w WHERE w."UserProfileId" = @owner AND {DeviceStoreAccess.WordInLanguage("w")} AND w."TargetLanguageTerm" <> ''
            """, r => new VocabularyWord
            {
                Id = r.Str("Id"), TargetLanguageTerm = r.Str("TargetLanguageTerm"), NativeLanguageTerm = r.StrOrNull("NativeLanguageTerm"), Lemma = r.StrOrNull("Lemma"),
                PartOfSpeech = VocabularyPartOfSpeechTokens.FromToken(r.StrOrNull("PartOfSpeech")), LexicalUnitType = (LexicalUnitType)r.Int("LexicalUnitType"),
            }, cancellationToken, args).ConfigureAwait(false);
        var mode = await DeviceQuizRows.LearningModeAsync(connection, null, owner, cancellationToken).ConfigureAwait(false);
        var progress = await connection.QueryAsync(
            "SELECT \"VocabularyWordId\", \"VerificationState\", \"MasteryScore\", \"ProductionInStreak\", \"TotalAttempts\" FROM \"VocabularyProgress\" WHERE \"UserId\" = @owner",
            r => (WordId: r.Str("VocabularyWordId"), Stage: VocabularyKnownRule.StageOf(mode, (VerificationStatus)r.Int("VerificationState"),
                r.Float("MasteryScore"), r.Int("ProductionInStreak"), r.Int("TotalAttempts"))), cancellationToken, args).ConfigureAwait(false);
        var answers = await connection.QueryAsync(
            $"SELECT \"VocabularyWordId\", \"SessionDay\", \"Step\", \"WasCorrect\" FROM \"DailyReviewAnswer\" WHERE \"UserProfileId\" = @owner AND \"Step\" IN ('{nameof(DailyReviewStepKind.Sentence)}', '{DailyReviewAgainRules.LaterStep}')",
            r => (WordId: r.Str("VocabularyWordId"), Day: r.Str("SessionDay"), Step: r.Str("Step"), Right: r.BoolOrNull("WasCorrect")), cancellationToken, args).ConfigureAwait(false);
        var others = await connection.QueryAsync(
            """
            SELECT "VocabularyWordId" FROM "DailyReviewWord" WHERE "UserProfileId" = @owner AND "CompletedAt" IS NULL
            UNION SELECT p."VocabularyWordId" FROM "VocabularyLearningContext" a JOIN "VocabularyProgress" p ON p."Id" = a."VocabularyProgressId"
            WHERE p."UserId" = @owner AND a."WasCorrect" = 1
              AND (a."ContextType" = 'Application' OR a."ContextType" = 'Sentence' AND a."Activity" = 'VocabularyQuiz')
            """, r => r.Str("VocabularyWordId"), cancellationToken, args).ConfigureAwait(false);
        return await DailyReviewAgainRules.ChooseAsync(new()
        {
            Language = language, Day = day, Words = words, Links = links,
            LeftOut = progress.Where(row => row.Stage == VocabularyStage.Known).Select(row => row.WordId).Concat(others)
                .Concat(answers.Where(row => DailyReviewAgainRules.LeavesOut(row.Step, row.Right, row.Day, day)).Select(row => row.WordId))
                .ToHashSet(StringComparer.Ordinal),
        }, async ids =>
        {
            var list = Sql.InList("r", ids);
            return (await connection.QueryAsync($"SELECT \"Id\", \"Transcript\" FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({list.Placeholders})",
                    r => (Id: r.Str("Id"), Text: r.StrOrNull("Transcript") ?? string.Empty), cancellationToken, [("@owner", owner), .. list.Args]).ConfigureAwait(false))
                .ToDictionary(row => row.Id, row => row.Text, StringComparer.Ordinal);
        }).ConfigureAwait(false);
    }

    public async Task<bool> SaveAsync(string owner, DailyReviewSave save, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(save);
        var state = save.State;
        if (state.UserId != owner || save.Answer is { } given && given.UserProfileId != owner
            || save.Word is { } worked && worked.UserProfileId != owner)
        {
            logger.LogWarning("A Daily Review session was not saved: it is not the signed-in learner's.");
            return false;
        }
        var database = await _access.DatabaseAsync(owner, "Save Daily Review", cancellationToken).ConfigureAwait(false);
        if (database is null)
            return false;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var stored = await connection.FirstOrDefaultAsync(transaction,
                $"SELECT {DeviceQuizRows.SessionColumns} FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
                DeviceQuizRows.ReadSession, cancellationToken, ("@id", DailyReviewSessionRows.Id(state)), ("@owner", owner)).ConfigureAwait(false);
            var row = DailyReviewSessionRows.Row(state, stored?.StartedAt, nowUtc);
            if (!DailyReviewSessionRows.IsFurther(stored?.StateJson, state))
                await UpsertAsync(connection, transaction, owner, "ActivitySession", row.Id, DeviceQuizRows.SessionFields(row), nowUtc,
                    cancellationToken).ConfigureAwait(false);

            if (save.Answer is { } answer && !await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"DailyReviewAnswer\" WHERE \"Id\" = @id", cancellationToken, ("@id", answer.Id)).ConfigureAwait(false))
            {
                (string Column, object? Value)[] fields =
                [
                    ("VocabularyWordId", answer.VocabularyWordId), ("DailyReviewWordId", answer.DailyReviewWordId),
                    ("SessionDay", answer.SessionDay), ("Kind", answer.Kind), ("Step", answer.Step), ("Prompt", answer.Prompt),
                    ("ExpectedAnswer", answer.ExpectedAnswer), ("UserInput", answer.UserInput), ("WasCorrect", answer.WasCorrect),
                    ("ResponseTimeMs", answer.ResponseTimeMs), ("AnsweredAt", answer.AnsweredAt),
                ];
                await WriteRowAsync(connection, transaction, "DailyReviewAnswer", answer.Id, [("UserProfileId", owner), .. fields],
                    cancellationToken).ConfigureAwait(false);
                await DeviceOutbox.EnqueueHistoryAsync(connection, transaction, owner, "DailyReviewAnswer", answer.Id, fields,
                    answer.AnsweredAt, cancellationToken).ConfigureAwait(false);
            }

            if (save.Word is { } word)
            {
                await UpsertAsync(connection, transaction, owner, "DailyReviewWord", word.Id, Fields(word), nowUtc, cancellationToken)
                    .ConfigureAwait(false);
                // A merge can leave a word two rows; they were visited as one.
                foreach (var other in await connection.QueryAsync(transaction,
                             "SELECT * FROM \"DailyReviewWord\" WHERE \"UserProfileId\" = @owner AND \"VocabularyWordId\" = @word AND \"Id\" <> @id AND \"CompletedAt\" IS NULL",
                             ReadWord, cancellationToken, ("@owner", owner), ("@word", word.VocabularyWordId), ("@id", word.Id)).ConfigureAwait(false))
                {
                    other.CompletedAt = other.UpdatedAt = nowUtc;
                    await UpsertAsync(connection, transaction, owner, "DailyReviewWord", other.Id, Fields(other), nowUtc, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            // The step ends when the words are done, however long that took and wherever it was opened from.
            if (state is { Finished: true, IsQuickPass: false })
                foreach (var step in await connection.QueryAsync(transaction,
                             """
                             SELECT "Id", "Date", "PlanItemId", "MinutesSpent" FROM "DailyPlanCompletion"
                             WHERE "UserProfileId" = @owner AND "Language" = @language AND substr("Date", 1, 10) = @day
                               AND "ActivityType" = 'DailyReview' AND "IsArchived" = 0 AND "IsCompleted" = 0
                               AND substr("PlanItemId", 1, 6) <> 'adhoc-'
                             """, r => new DailyPlanCompletion
                             {
                                 Id = r.Str("Id"), UserProfileId = owner, Date = r.Time("Date"), PlanItemId = r.Str("PlanItemId"), MinutesSpent = r.Int("MinutesSpent"),
                             }, cancellationToken, ("@owner", owner), ("@language", state.Language), ("@day", state.Day)).ConfigureAwait(false))
                    await DevicePlanRows.RecordProgressAsync(connection, transaction, owner, step, new DailyPlanCompletion
                    {
                        Id = step.Id, UserProfileId = owner, Date = step.Date, PlanItemId = step.PlanItemId, MinutesSpent = step.MinutesSpent,
                        IsCompleted = true, CompletedAt = nowUtc, UpdatedAt = nowUtc,
                    }, nowUtc, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpsertAsync(SqliteConnection connection, SqliteTransaction transaction, string owner, string table,
        string id, (string Column, object? Value)[] fields, DateTime at, CancellationToken cancellationToken)
    {
        await WriteRowAsync(connection, transaction, table, id, fields, cancellationToken).ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, table, id, fields, at, cancellationToken).ConfigureAwait(false);
    }

    private static Task<int> WriteRowAsync(SqliteConnection connection, SqliteTransaction transaction, string table, string id,
        (string Column, object? Value)[] fields, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            $"INSERT OR REPLACE INTO \"{table}\" (\"Id\", {string.Join(", ", fields.Select(field => $"\"{field.Column}\""))}) "
            + $"VALUES (@id, {string.Join(", ", fields.Select((_, i) => $"@f{i}"))})",
            cancellationToken, [("@id", id), .. fields.Select((field, i) => ($"@f{i}", field.Value))]);

    private static (string Column, object? Value)[] Fields(DailyReviewWord row) =>
    [
        ("UserProfileId", row.UserProfileId), ("VocabularyWordId", row.VocabularyWordId), ("Language", row.Language),
        ("SourceDay", row.SourceDay), ("PickedOn", row.PickedOn), ("VisitsDone", row.VisitsDone), ("NextVisitOn", row.NextVisitOn),
        ("MissedStep", row.MissedStep), ("CompletedAt", row.CompletedAt), ("CreatedAt", row.CreatedAt), ("UpdatedAt", row.UpdatedAt),
    ];

    private static DailyReviewWord ReadWord(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), VocabularyWordId = r.Str("VocabularyWordId"), Language = r.Str("Language"),
        SourceDay = r.Str("SourceDay"), PickedOn = r.Str("PickedOn"), VisitsDone = r.Int("VisitsDone"), NextVisitOn = r.Str("NextVisitOn"),
        MissedStep = r.StrOrNull("MissedStep"), CompletedAt = r.TimeOrNull("CompletedAt"), CreatedAt = r.Time("CreatedAt"), UpdatedAt = r.Time("UpdatedAt"),
    };
}
