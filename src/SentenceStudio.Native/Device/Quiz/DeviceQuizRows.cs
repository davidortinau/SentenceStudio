using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>
/// The quiz's rows on the device database: reading and writing progress, learning contexts,
/// stage changes and activity sessions in plain SQL, with the columns of the EF model.
/// </summary>
internal static class DeviceQuizRows
{
    internal const string InProgress = nameof(ActivitySessionStatus.InProgress);

    private const string ProgressColumns =
        "\"Id\", \"ApplicationAttempts\", \"ApplicationCorrect\", \"CorrectAttempts\", \"CreatedAt\", "
        + "\"CurrentPhase\", \"CurrentStreak\", \"EaseFactor\", \"ExposureCount\", \"FirstSeenAt\", "
        + "\"IsCompleted\", \"IsPromoted\", \"IsUserDeclared\", \"LastExposedAt\", \"LastPracticedAt\", "
        + "\"MasteredAt\", \"MasteryScore\", \"MultipleChoiceCorrect\", \"NextReviewDate\", "
        + "\"ProductionAttempts\", \"ProductionCorrect\", \"ProductionInStreak\", \"RecognitionAttempts\", "
        + "\"RecognitionCorrect\", \"ReviewInterval\", \"TextEntryCorrect\", \"TotalAttempts\", \"UpdatedAt\", "
        + "\"UserDeclaredAt\", \"UserId\", \"VerificationState\", \"VocabularyWordId\", "
        + "\"QuizProductionDemonstrations\", \"QuizRecognitionDemonstrations\"";

    internal static string SelectProgress => $"SELECT {ProgressColumns} FROM \"VocabularyProgress\"";

#pragma warning disable CS0618 // obsolete progress columns are still stored and synced: the row carries them all
    internal static VocabularyProgress ReadProgress(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"),
        ApplicationAttempts = r.Int("ApplicationAttempts"),
        ApplicationCorrect = r.Int("ApplicationCorrect"),
        CorrectAttempts = r.Int("CorrectAttempts"),
        CreatedAt = r.Time("CreatedAt"),
        CurrentPhase = (LearningPhase)r.Int("CurrentPhase"),
        CurrentStreak = r.Float("CurrentStreak"),
        EaseFactor = r.Float("EaseFactor"),
        ExposureCount = r.Int("ExposureCount"),
        FirstSeenAt = r.Time("FirstSeenAt"),
        IsCompleted = r.Bool("IsCompleted"),
        IsPromoted = r.Bool("IsPromoted"),
        IsUserDeclared = r.Bool("IsUserDeclared"),
        LastExposedAt = r.TimeOrNull("LastExposedAt"),
        LastPracticedAt = r.Time("LastPracticedAt"),
        MasteredAt = r.TimeOrNull("MasteredAt"),
        MasteryScore = r.Float("MasteryScore"),
        MultipleChoiceCorrect = r.Int("MultipleChoiceCorrect"),
        NextReviewDate = r.TimeOrNull("NextReviewDate"),
        ProductionAttempts = r.Int("ProductionAttempts"),
        ProductionCorrect = r.Int("ProductionCorrect"),
        ProductionInStreak = r.Int("ProductionInStreak"),
        RecognitionAttempts = r.Int("RecognitionAttempts"),
        RecognitionCorrect = r.Int("RecognitionCorrect"),
        ReviewInterval = r.Int("ReviewInterval"),
        TextEntryCorrect = r.Int("TextEntryCorrect"),
        TotalAttempts = r.Int("TotalAttempts"),
        UpdatedAt = r.Time("UpdatedAt"),
        UserDeclaredAt = r.TimeOrNull("UserDeclaredAt"),
        UserId = r.Str("UserId"),
        VerificationState = (VerificationStatus)r.Int("VerificationState"),
        VocabularyWordId = r.Str("VocabularyWordId"),
        QuizProductionDemonstrations = r.Int("QuizProductionDemonstrations"),
        QuizRecognitionDemonstrations = r.Int("QuizRecognitionDemonstrations"),
    };

    private static (string, object?)[] ProgressArgs(VocabularyProgress p) =>
    [
        ("@Id", p.Id), ("@ApplicationAttempts", p.ApplicationAttempts), ("@ApplicationCorrect", p.ApplicationCorrect),
        ("@CorrectAttempts", p.CorrectAttempts), ("@CreatedAt", p.CreatedAt), ("@CurrentPhase", p.CurrentPhase),
        ("@CurrentStreak", p.CurrentStreak), ("@EaseFactor", p.EaseFactor), ("@ExposureCount", p.ExposureCount),
        ("@FirstSeenAt", p.FirstSeenAt), ("@IsCompleted", p.IsCompleted), ("@IsPromoted", p.IsPromoted),
        ("@IsUserDeclared", p.IsUserDeclared), ("@LastExposedAt", p.LastExposedAt),
        ("@LastPracticedAt", p.LastPracticedAt), ("@MasteredAt", p.MasteredAt), ("@MasteryScore", p.MasteryScore),
        ("@MultipleChoiceCorrect", p.MultipleChoiceCorrect), ("@NextReviewDate", p.NextReviewDate),
        ("@ProductionAttempts", p.ProductionAttempts), ("@ProductionCorrect", p.ProductionCorrect),
        ("@ProductionInStreak", p.ProductionInStreak), ("@RecognitionAttempts", p.RecognitionAttempts),
        ("@RecognitionCorrect", p.RecognitionCorrect), ("@ReviewInterval", p.ReviewInterval),
        ("@TextEntryCorrect", p.TextEntryCorrect), ("@TotalAttempts", p.TotalAttempts), ("@UpdatedAt", p.UpdatedAt),
        ("@UserDeclaredAt", p.UserDeclaredAt), ("@UserId", p.UserId), ("@VerificationState", p.VerificationState),
        ("@VocabularyWordId", p.VocabularyWordId),
        ("@QuizProductionDemonstrations", p.QuizProductionDemonstrations),
        ("@QuizRecognitionDemonstrations", p.QuizRecognitionDemonstrations),
    ];
#pragma warning restore CS0618

    internal static Task<VocabularyProgress?> FindProgressAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, string wordId, CancellationToken cancellationToken) =>
        SingleOrDefaultAsync(connection, transaction,
            SelectProgress + " WHERE \"UserId\" = @owner AND \"VocabularyWordId\" = @word",
            ReadProgress, cancellationToken, ("@owner", owner), ("@word", wordId));

    /// <summary>
    /// Writes a word's progress as the device's own calculated copy: recorded in
    /// <c>_sync_provisional</c>, never queued (the server calculates its own from the history).
    /// </summary>
    internal static async Task SaveProgressAsync(SqliteConnection connection, SqliteTransaction transaction,
        VocabularyProgress progress, bool exists, CancellationToken cancellationToken)
    {
        var args = ProgressArgs(progress);
        var sql = exists
            ? "UPDATE \"VocabularyProgress\" SET "
                + string.Join(", ", args.Skip(1).Select(arg => $"\"{arg.Item1[1..]}\" = {arg.Item1}"))
                + " WHERE \"Id\" = @Id AND \"UserId\" = @UserId"
            : $"INSERT INTO \"VocabularyProgress\" ({ProgressColumns}) VALUES ("
                + string.Join(", ", args.Select(arg => arg.Item1)) + ")";
        if (await connection.ExecuteAsync(transaction, sql, cancellationToken, args).ConfigureAwait(false) != 1)
            throw new InvalidOperationException("A word's progress row was not written.");
        await MarkProvisionalAsync(connection, transaction, "VocabularyProgress", progress.Id, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static Task<int> InsertContextAsync(SqliteConnection connection, SqliteTransaction transaction,
        VocabularyLearningContext c, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            """
            INSERT INTO "VocabularyLearningContext" ("Id", "VocabularyProgressId", "LearningResourceId",
                "Activity", "InputMode", "WasCorrect", "DifficultyScore", "ResponseTimeMs", "UserConfidence",
                "ContextType", "UserInput", "ExpectedAnswer", "LearnedAt", "CorrectAnswersInContext",
                "CreatedAt", "UpdatedAt")
            VALUES (@Id, @ProgressId, @ResourceId, @Activity, @InputMode, @WasCorrect, @Difficulty,
                @ResponseTimeMs, @Confidence, @ContextType, @UserInput, @ExpectedAnswer, @LearnedAt,
                @CorrectInContext, @CreatedAt, @UpdatedAt)
            """, cancellationToken,
            ("@Id", c.Id), ("@ProgressId", c.VocabularyProgressId), ("@ResourceId", c.LearningResourceId),
            ("@Activity", c.Activity), ("@InputMode", c.InputMode), ("@WasCorrect", c.WasCorrect),
            ("@Difficulty", c.DifficultyScore), ("@ResponseTimeMs", c.ResponseTimeMs),
            ("@Confidence", c.UserConfidence), ("@ContextType", c.ContextType), ("@UserInput", c.UserInput),
            ("@ExpectedAnswer", c.ExpectedAnswer), ("@LearnedAt", c.LearnedAt),
            ("@CorrectInContext", c.CorrectAnswersInContext), ("@CreatedAt", c.CreatedAt),
            ("@UpdatedAt", c.UpdatedAt));

    internal static VocabularyLearningContext ReadContext(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"),
        VocabularyProgressId = r.Str("VocabularyProgressId"),
        LearningResourceId = r.StrOrNull("LearningResourceId"),
        Activity = r.Str("Activity"),
        InputMode = r.Str("InputMode"),
        WasCorrect = r.Bool("WasCorrect"),
        DifficultyScore = r.Float("DifficultyScore"),
        ResponseTimeMs = r.Int("ResponseTimeMs"),
        UserConfidence = r.FloatOrNull("UserConfidence"),
        ContextType = r.StrOrNull("ContextType"),
        UserInput = r.StrOrNull("UserInput"),
        ExpectedAnswer = r.StrOrNull("ExpectedAnswer"),
        LearnedAt = r.Time("LearnedAt"),
        CorrectAnswersInContext = r.Int("CorrectAnswersInContext"),
        CreatedAt = r.Time("CreatedAt"),
        UpdatedAt = r.Time("UpdatedAt"),
    };

    /// <summary>
    /// The stage change EF records on every progress save that moves a word's stage
    /// (ApplicationDbContext.StageChanges.cs): a calculated row, so provisional and not queued.
    /// </summary>
    internal static async Task RecordStageChangeAsync(SqliteConnection connection, SqliteTransaction transaction,
        VocabularyStage from, VocabularyProgress after, LearningMode mode, DateTime now,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(after.UserId) || string.IsNullOrEmpty(after.VocabularyWordId))
            return;
        var to = StageOf(mode, after);
        if (from == to)
            return;
        var id = Guid.NewGuid().ToString("N");
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "VocabularyStageChange" ("Id", "UserProfileId", "VocabularyWordId", "FromStage", "ToStage", "ChangedAt")
            VALUES (@id, @owner, @word, @from, @to, @at)
            """, cancellationToken,
            ("@id", id), ("@owner", after.UserId), ("@word", after.VocabularyWordId),
            ("@from", from.ToString()), ("@to", to.ToString()), ("@at", now)).ConfigureAwait(false);
        await MarkProvisionalAsync(connection, transaction, "VocabularyStageChange", id, cancellationToken)
            .ConfigureAwait(false);
    }

    // ApplicationDbContext.StageOf, which lives on the EF context. A new row is New before.
    internal static VocabularyStage StageOf(LearningMode mode, VocabularyProgress? p) => p is null
        ? VocabularyStage.New :
        VocabularyKnownRule.IsKnown(mode, p.VerificationState, p.MasteryScore, p.ProductionInStreak, p.TotalAttempts)
            ? VocabularyStage.Known
            : p.TotalAttempts > 0 ? VocabularyStage.Learning : VocabularyStage.New;

    internal static Task<int> MarkProvisionalAsync(SqliteConnection connection, SqliteTransaction transaction,
        string table, string id, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            "INSERT OR IGNORE INTO \"_sync_provisional\" (\"TableName\", \"Id\") VALUES (@table, @id)",
            cancellationToken, ("@table", table), ("@id", id));

    /// <summary>As EF's LearningModeQueries.GetLearningModeAsync: LearnerLed when absent.</summary>
    internal static async Task<LearningMode> LearningModeAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return LearningMode.LearnerLed;
        var stored = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"LearningMode\" FROM \"UserProfile\" WHERE \"Id\" = @owner LIMIT 1",
            r => r.StrOrNull("LearningMode"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return Enum.TryParse<LearningMode>(stored, out var mode) ? mode : LearningMode.LearnerLed;
    }

    // Activity sessions.

    internal const string SessionColumns =
        "\"Id\", \"UserId\", \"ActivityType\", \"LaunchContextKey\", \"StateJson\", \"Status\", "
        + "\"StartedAt\", \"UpdatedAt\", \"CompletedAt\"";

    internal static ActivitySession ReadSession(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"),
        UserId = r.Str("UserId"),
        ActivityType = r.Str("ActivityType"),
        LaunchContextKey = r.Str("LaunchContextKey"),
        StateJson = r.Str("StateJson"),
        Status = Enum.Parse<ActivitySessionStatus>(r.Str("Status")),
        StartedAt = r.Time("StartedAt"),
        UpdatedAt = r.Time("UpdatedAt"),
        CompletedAt = r.TimeOrNull("CompletedAt"),
    };

    internal static (string Column, object? Value)[] SessionFields(ActivitySession s) =>
    [
        ("UserId", s.UserId), ("ActivityType", s.ActivityType), ("LaunchContextKey", s.LaunchContextKey),
        ("StateJson", s.StateJson), ("Status", s.Status.ToString()), ("StartedAt", s.StartedAt),
        ("UpdatedAt", s.UpdatedAt), ("CompletedAt", s.CompletedAt),
    ];

    internal static Task<int> InsertSessionAsync(SqliteConnection connection, SqliteTransaction transaction,
        ActivitySession s, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            $"INSERT INTO \"ActivitySession\" ({SessionColumns}) VALUES (@Id, @UserId, @ActivityType, "
            + "@LaunchContextKey, @StateJson, @Status, @StartedAt, @UpdatedAt, @CompletedAt)",
            cancellationToken,
            ("@Id", s.Id), ("@UserId", s.UserId), ("@ActivityType", s.ActivityType),
            ("@LaunchContextKey", s.LaunchContextKey), ("@StateJson", s.StateJson),
            ("@Status", s.Status.ToString()), ("@StartedAt", s.StartedAt), ("@UpdatedAt", s.UpdatedAt),
            ("@CompletedAt", s.CompletedAt));

    /// <summary>EF's SingleOrDefault: null for no row, an error for more than one.</summary>
    internal static async Task<T?> SingleOrDefaultAsync<T>(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, Func<SqliteDataReader, T> map, CancellationToken cancellationToken,
        params (string Name, object? Value)[] args)
    {
        var rows = await connection.QueryAsync(transaction, sql + " LIMIT 2", map, cancellationToken, args)
            .ConfigureAwait(false);
        return rows.Count switch
        {
            0 => default,
            1 => rows[0],
            _ => throw new InvalidOperationException("Sequence contains more than one element."),
        };
    }
}
