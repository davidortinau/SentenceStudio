using SentenceStudio.Native.Device.Plans;
using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.Progress;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;
using Journal = SentenceStudio.Native.Adapters.NativeQuizSentenceAttemptCommitter.SentenceReceiptJournal;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// <see cref="NativeQuizSentenceAttemptCommitter"/> on the device database: the sentences of one
/// approved quiz turn scored in one write transaction (each verified use is an answer, queued as a
/// <c>vocabulary.attempt</c>; the progress it moves is the device's provisional copy), with a
/// device-only receipt session that makes a replay return the same result.
/// </summary>
public sealed class DeviceQuizSentenceCommitter(
    DeviceDatabases databases,
    IServiceScopeFactory scopes,
    IUserScopeProvider userScope,
    IPreferencesService preferences) : INativeQuizSentenceCommitter
{
    private const string ReceiptActivityType = ActivitySessionTypes.NativeSentenceReceipt;
    private const string QuizActivityType = ActivitySessionTypes.VocabularyReview;
    private static readonly JsonSerializerOptions JsonOptions = NativeJson.Web;

    public async Task<NativeQuizSentenceCommitReceipt?> FindAsync(
        string userId, string launchContextKey, string turnId, string submissionId,
        CancellationToken cancellationToken)
    {
        RequireRequest(userId, launchContextKey, turnId, submissionId, cancellationToken);
        var database = await databases.ForOwnerAsync(userId, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: true);
        var found = await ReadReceiptAsync(connection, transaction, userId, launchContextKey, turnId, submissionId,
            cancellationToken).ConfigureAwait(false);
        RequireOwner(userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return found;
    }

    public async Task<NativeQuizSentenceCommitReceipt> CommitAsync(
        string userId, string launchContextKey, string turnId, string submissionId,
        IReadOnlyList<VocabQuizSentenceGrade> results, CancellationToken cancellationToken)
    {
        RequireRequest(userId, launchContextKey, turnId, submissionId, cancellationToken);
        ArgumentNullException.ThrowIfNull(results);
        var frozen = NativeJson.Deserialize<VocabQuizSentenceGrade[]>(
            NativeJson.Serialize(results, JsonOptions), JsonOptions)
            ?? throw new InvalidOperationException("Sentence results could not be captured.");

        var localDate = LocalDate();
        var database = await databases.ForOwnerAsync(userId, cancellationToken).ConfigureAwait(false);
        var replayed = await database.WriteAsync(async (connection, transaction) =>
        {
            RequireOwner(userId, cancellationToken);
            var existing = await ReadReceiptAsync(connection, transaction, userId, launchContextKey, turnId,
                submissionId, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                if (!SameResults(existing.Results, frozen))
                    throw new InvalidOperationException(
                        "A sentence submission cannot be replayed with changed results.");
                return existing;
            }

            var source = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                $"""
                SELECT {DeviceQuizRows.SessionColumns} FROM "ActivitySession"
                WHERE "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key
                  AND "Status" = @status
                """, DeviceQuizRows.ReadSession, cancellationToken,
                ("@owner", userId), ("@type", QuizActivityType), ("@key", launchContextKey),
                ("@status", DeviceQuizRows.InProgress)).ConfigureAwait(false)
                ?? throw new InvalidOperationException(
                    "Sentence scoring needs an in-progress owner-bound quiz session.");
            var stored = NativeQuizReceiptRules.ReadStoredState(source.StateJson);
            var word = await ValidatePendingAsync(connection, transaction, localDate, userId, launchContextKey,
                turnId, submissionId, stored, frozen, cancellationToken).ConfigureAwait(false);

            VocabularyProgress? progress = null;
            var contextIds = new List<string>();
            foreach (var result in frozen.Where(result => result.UsageCorrect && !result.GradeUnavailable))
            {
                var attempt = new VocabularyAttempt
                {
                    VocabularyWordId = word.Id,
                    UserId = userId,
                    Activity = "VocabularyQuiz",
                    InputMode = "Text",
                    WasCorrect = true,
                    DifficultyWeight = 2.5f,
                    ContextType = "Sentence",
                    UserInput = result.Sentence,
                    ExpectedAnswer = word.TargetLanguageTerm,
                    ResponseTimeMs = 0,
                };
                RequireOwner(userId, cancellationToken);
                var scored = await DeviceAnswerScoring.RecordAsync(connection, transaction, userId, attempt,
                    word.LexicalUnitType, cancellationToken).ConfigureAwait(false);
                progress = scored.Progress;
                contextIds.Add(scored.Context.Id);
            }

            var nowUtc = DateTime.UtcNow;
            // Device-only: never queued.
            await DeviceQuizRows.InsertSessionAsync(connection, transaction, new ActivitySession
            {
                Id = ActivitySessionTypes.NewReceiptId(),
                UserId = userId,
                ActivityType = ReceiptActivityType,
                LaunchContextKey = ReceiptKey(launchContextKey, turnId, submissionId),
                StateJson = NativeJson.Serialize(new Journal(
                    userId, launchContextKey, turnId, submissionId, source.Id, source.StateJson, word.Id, frozen,
                    progress?.Id, contextIds), JsonOptions),
                Status = ActivitySessionStatus.InProgress,
                StartedAt = nowUtc,
                UpdatedAt = nowUtc,
            }, cancellationToken).ConfigureAwait(false);
            RequireOwner(userId, cancellationToken);
            return (NativeQuizSentenceCommitReceipt?)null;
        }, cancellationToken).ConfigureAwait(false);
        if (replayed is not null)
        {
            RequireOwner(userId, cancellationToken);
            return replayed;
        }

        // A commit result is not success-shaped until it reads back with its contexts and progress.
        await using var readBack = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var verified = await ReadReceiptAsync(readBack, null, userId, launchContextKey, turnId, submissionId,
            cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Committed sentence results have no verifiable receipt.");
        RequireOwner(userId, cancellationToken);
        return verified;
    }

    private static async Task<QuizWord> ValidatePendingAsync(
        SqliteConnection connection, SqliteTransaction transaction, DateOnly localDate, string owner,
        string launchContextKey, string turnId, string submissionId, VocabQuizSavedState stored,
        IReadOnlyList<VocabQuizSentenceGrade> results, CancellationToken cancellationToken)
    {
        var snapshot = stored.Snapshot;
        var entries = VocabQuizSentenceUsagePolicy.SplitEntries(stored.SentenceSourceInput ?? string.Empty);
        if (stored.UserId != owner || stored.LaunchContextKey != launchContextKey
            || stored.TurnId != turnId
            || stored.SentenceSubmissionId != submissionId
            || stored.SentenceCreditApplied || stored.PendingAttempt is not null
            || stored.SummaryVisible || results.Count == 0
            || snapshot.BatchPool is null || snapshot.RoundWordOrder is null
            || snapshot.CurrentTurnInRound < 0
            || snapshot.CurrentTurnInRound >= snapshot.RoundWordOrder.Count
            || stored.SentenceResults is null
            || !SameResults(stored.SentenceResults, results)
            || !entries.SequenceEqual(results.Select(result => result.Sentence), StringComparer.Ordinal)
            || VocabQuizSessionSnapshot.BuildLaunchContextKey(
                snapshot.PlanItemId, snapshot.FocusVocabularyIds, snapshot.ResourceIds, snapshot.DueOnly,
                snapshot.SkillId) != launchContextKey
            || stored.PlanDate != localDate)
            throw new InvalidOperationException(
                "Sentence results do not match an approved durable quiz submission.");

        var wordId = snapshot.RoundWordOrder[snapshot.CurrentTurnInRound];
        if (!snapshot.BatchPool.Any(item => item.WordId == wordId)
            || snapshot.ResourceIds.Any(string.IsNullOrWhiteSpace)
            || snapshot.ResourceIds.Distinct(StringComparer.Ordinal).Count() != snapshot.ResourceIds.Count)
            throw new InvalidOperationException("Sentence word or resources are outside the approved quiz batch.");

        var date = DeviceValues.Date(stored.PlanDate);
        if (!string.IsNullOrWhiteSpace(snapshot.PlanItemId))
        {
            var plan = await DevicePlanRows.PlanOfItemAsync(connection, transaction, owner, date,
                snapshot.PlanItemId, cancellationToken).ConfigureAwait(false);
            var card = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                CardSelect + """
                 WHERE "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
                   AND "IsArchived" = 0
                """, ReadCard, cancellationToken,
                ("@owner", owner), ("@date", date), ("@item", snapshot.PlanItemId)).ConfigureAwait(false);
            var focus = VocabQuizLaunchValidator.GetPlanFocusVocabularyIds(
                plan?.FocusVocabularyFacts, plan?.NarrativeFacts);
            if (plan is null || card is null || snapshot.ResourceIds.Count > 1
                || card.Id != stored.PlanItemRowId
                || card.ActivityType != QuizActivityType
                || card.IsCompleted != stored.IsRepractice
                || card.IsCompleted != (card.CompletedAt is not null)
                || card.ResourceId != snapshot.ResourceIds.SingleOrDefault()
                || card.SkillId != snapshot.SkillId
                || !focus.ToHashSet(StringComparer.Ordinal).SetEquals(snapshot.FocusVocabularyIds))
                throw new InvalidOperationException("Sentence scoring needs its current, owned plan context.");
        }
        else
        {
            var adHoc = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                CardSelect + """
                 WHERE "Id" = @id AND "UserProfileId" = @owner AND substr("Date", 1, 10) = @date
                   AND "PlanItemId" = @item AND substr("PlanItemId", 1, 6) = 'adhoc-'
                   AND "ActivityType" = @type AND "IsArchived" = 0
                """, ReadCard, cancellationToken,
                ("@id", stored.PlanItemRowId), ("@owner", owner), ("@date", date),
                ("@item", stored.AdHocPlanItemId), ("@type", QuizActivityType)).ConfigureAwait(false);
            if (adHoc is null
                || adHoc.ResourceId != (snapshot.DueOnly || snapshot.ResourceIds.Count != 1
                    ? null : snapshot.ResourceIds[0])
                || adHoc.SkillId != snapshot.SkillId)
                throw new InvalidOperationException("Sentence scoring needs its owned direct activity row.");
        }

        if (snapshot.SkillId is not null
            && !await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"SkillProfile\" WHERE \"Id\" = @skill AND \"UserProfileId\" = @owner",
                cancellationToken, ("@skill", snapshot.SkillId), ("@owner", owner)).ConfigureAwait(false))
            throw new InvalidOperationException("Sentence skill is not owned.");
        var resourceIds = snapshot.ResourceIds.ToHashSet(StringComparer.Ordinal);
        var resources = Sql.InList("r", resourceIds);
        if (await connection.CountAsync(transaction,
                $"SELECT COUNT(*) FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({resources.Placeholders})",
                cancellationToken, [("@owner", owner), .. resources.Args]).ConfigureAwait(false) != resourceIds.Count)
            throw new InvalidOperationException("Sentence resource is not owned.");

        var anyOwnedResource = snapshot.ResourceIds.Count == 0
            || string.IsNullOrWhiteSpace(snapshot.PlanItemId)
                && (snapshot.DueOnly || snapshot.FocusVocabularyIds.Count > 0);
        // Only the owner's words (the one ownership rule): with no resource scope every word
        // recorded to them, linked or not (the quiz's pool); otherwise their words the selected
        // resources link.
        var reachable = anyOwnedResource
            ? await connection.QueryAsync(transaction,
                "SELECT \"Id\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner",
                r => r.Str("Id"), cancellationToken, ("@owner", owner)).ConfigureAwait(false)
            : await connection.QueryAsync(transaction,
                $"""
                SELECT DISTINCT m."VocabularyWordId" AS "Id"
                FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE r."UserProfileId" = @owner AND r."Id" IN ({resources.Placeholders})
                  AND m."VocabularyWordId" IN (SELECT "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner)
                """, r => r.Str("Id"), cancellationToken, [("@owner", owner), .. resources.Args])
                .ConfigureAwait(false);
        if (VocabQuizLaunchValidator.CountRejectedSnapshotReferences(
                snapshot, snapshot.PlanItemId, snapshot.FocusVocabularyIds, snapshot.ResourceIds,
                snapshot.DueOnly, snapshot.SkillId, reachable) != 0)
            throw new InvalidOperationException("Sentence batch contains unowned vocabulary.");

        var word = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            "SELECT w.* FROM \"VocabularyWord\" w WHERE w.\"UserProfileId\" = @owner AND w.\"Id\" = @id",
            Stores.DeviceRows.ReadVocabularyWord, cancellationToken, ("@owner", owner), ("@id", wordId))
            .ConfigureAwait(false);
        if (word is null || !FocusVocabularySelection.IsUsableVocabularyWord(word))
            throw new InvalidOperationException("Sentence target word is unavailable.");
        var targetLanguage = await connection.FirstOrDefaultAsync(transaction,
            "SELECT \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            r => r.StrOrNull("TargetLanguage"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(targetLanguage)
            || results.Any(result => result.UsageCorrect
                && (result.GradeUnavailable
                    || !VocabQuizSentenceUsagePolicy.HasVerifiedTargetUse(
                        result.Sentence, word, targetLanguage, result.TargetUsedForm))))
            throw new InvalidOperationException(
                "Sentence credit requires target-language use present in the submitted sentence.");
        return new QuizWord(word.Id, word.TargetLanguageTerm, word.LexicalUnitType);
    }

    private static async Task<NativeQuizSentenceCommitReceipt?> ReadReceiptAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string userId, string contextKey,
        string turnId, string submissionId, CancellationToken cancellationToken)
    {
        var row = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            $"""
            SELECT {DeviceQuizRows.SessionColumns} FROM "ActivitySession"
            WHERE "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key
            """, DeviceQuizRows.ReadSession, cancellationToken,
            ("@owner", userId), ("@type", ReceiptActivityType),
            ("@key", ReceiptKey(contextKey, turnId, submissionId))).ConfigureAwait(false);
        if (row is null)
            return null;
        if (row.Status != ActivitySessionStatus.InProgress)
            throw new InvalidOperationException("Sentence receipt lost its permanent uniqueness reservation.");
        var journal = NativeJson.Deserialize<Journal>(row.StateJson, JsonOptions)
            ?? throw new InvalidOperationException("Sentence receipt is empty.");
        if (journal.Version != 1 || journal.UserId != userId
            || journal.ContextKey != contextKey || journal.TurnId != turnId
            || journal.SubmissionId != submissionId
            || string.IsNullOrWhiteSpace(journal.SourceSessionId)
            || journal.Results is null || journal.Results.Length == 0
            || journal.ContextIds is null
            || journal.ContextIds.Count != journal.Results.Count(result => result.UsageCorrect && !result.GradeUnavailable)
            || (journal.ContextIds.Count > 0) != (journal.ProgressId is not null))
            throw new InvalidOperationException("Sentence receipt identity is invalid.");
        var source = await connection.ExistsAsync(transaction,
            """
            SELECT 1 FROM "ActivitySession"
            WHERE "Id" = @id AND "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key
            """, cancellationToken, ("@id", journal.SourceSessionId), ("@owner", userId),
            ("@type", QuizActivityType), ("@key", contextKey)).ConfigureAwait(false);
        var captured = NativeQuizReceiptRules.ReadStoredState(journal.SourceStateJson);
        if (!source || captured.UserId != userId
            || captured.SentenceSubmissionId != submissionId
            || !SameResults(captured.SentenceResults, journal.Results)
            || captured.Snapshot.RoundWordOrder[captured.Snapshot.CurrentTurnInRound] != journal.WordId)
            throw new InvalidOperationException("Sentence receipt has no matching owned quiz submission.");

        var ids = Sql.InList("c", journal.ContextIds);
        var savedContexts = await connection.QueryAsync(transaction,
            $"""
            SELECT "UserInput" FROM "VocabularyLearningContext"
            WHERE "Id" IN ({ids.Placeholders}) AND "VocabularyProgressId" IS @progress
              AND "Activity" = 'VocabularyQuiz' AND "InputMode" = 'Text'
              AND "ContextType" = 'Sentence' AND "WasCorrect" = 1
            """, r => r.StrOrNull("UserInput"), cancellationToken, [("@progress", journal.ProgressId), .. ids.Args])
            .ConfigureAwait(false);
        if (savedContexts.Count != journal.ContextIds.Count
            || !savedContexts.ToHashSet(StringComparer.Ordinal).SetEquals(
                journal.Results.Where(result => result.UsageCorrect && !result.GradeUnavailable)
                    .Select(result => result.Sentence)))
            throw new InvalidOperationException("Sentence receipt lost its scored learning contexts.");
        VocabularyProgress? progress = null;
        if (journal.ProgressId is not null)
        {
            progress = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                DeviceQuizRows.SelectProgress
                + " WHERE \"Id\" = @id AND \"UserId\" = @owner AND \"VocabularyWordId\" = @word",
                DeviceQuizRows.ReadProgress, cancellationToken,
                ("@id", journal.ProgressId), ("@owner", userId), ("@word", journal.WordId)).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Sentence receipt lost its owned progress row.");
        }
        return new NativeQuizSentenceCommitReceipt(
            submissionId, journal.ContextIds.Count, journal.Results.ToImmutableArray(), progress);
    }

    private DateOnly LocalDate()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPlanDateContext>().UserLocalDate;
    }

    private void RequireOwner(string userId, CancellationToken cancellationToken) =>
        NativeQuizOwnerGuard.RequireActiveOwner(userId, userScope, preferences, cancellationToken);

    private void RequireRequest(string userId, string contextKey, string turnId, string submissionId,
        CancellationToken cancellationToken)
    {
        RequireOwner(userId, cancellationToken);
        if (string.IsNullOrWhiteSpace(contextKey) || contextKey.Length > 2048
            || !Guid.TryParseExact(turnId, "N", out _)
            || !Guid.TryParseExact(submissionId, "N", out _))
            throw new InvalidOperationException(
                "Sentence receipt needs a valid launch, turn and submission identity.");
    }

    private static string ReceiptKey(string contextKey, string turnId, string submissionId) =>
        NativeJson.Serialize(new[] { contextKey, turnId, submissionId }, JsonOptions);

    private static bool SameResults(IReadOnlyList<VocabQuizSentenceGrade> left, IReadOnlyList<VocabQuizSentenceGrade> right) =>
        NativeJson.Serialize(left, JsonOptions) == NativeJson.Serialize(right, JsonOptions);

    private const string CardSelect =
        "SELECT \"Id\", \"PlanItemId\", \"ActivityType\", \"ResourceId\", \"SkillId\", \"IsCompleted\", "
        + "\"CompletedAt\" FROM \"DailyPlanCompletion\"";

    private static Card ReadCard(SqliteDataReader r) => new(r.Str("Id"), r.Str("PlanItemId"), r.Str("ActivityType"),
        r.StrOrNull("ResourceId"), r.StrOrNull("SkillId"), r.Bool("IsCompleted"), r.TimeOrNull("CompletedAt"));

    private sealed record Card(string Id, string PlanItemId, string ActivityType, string? ResourceId,
        string? SkillId, bool IsCompleted, DateTime? CompletedAt);

    private sealed record QuizWord(string Id, string? TargetLanguageTerm, LexicalUnitType LexicalUnitType);
}
