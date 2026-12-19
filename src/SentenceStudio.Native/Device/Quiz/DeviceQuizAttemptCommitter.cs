using System.Data;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;
using Receipts = SentenceStudio.Native.Adapters.NativeQuizAttemptCommitterAdapter;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>
/// <see cref="NativeQuizAttemptCommitterAdapter"/> on the device database: one approved,
/// snapshotted quiz turn scored in one write transaction, with a device-only receipt session
/// that makes a replay return the same result. The answer is history (queued as a
/// <see cref="SyncChangeKinds.VocabularyAttempt"/>); the progress and stage changes it makes are
/// calculated rows (provisional, never queued). No sync is started here: the presenter marks the
/// owner's pending writes after the commit and the head's sync monitor sends them.
/// </summary>
public sealed class DeviceQuizAttemptCommitter(
    DeviceDatabases databases,
    IServiceScopeFactory scopes,
    IUserScopeProvider userScope,
    IPreferencesService preferences,
    ILogger<DeviceQuizAttemptCommitter> logger) : INativeQuizAttemptCommitter
{
    private const string ReceiptActivityType = ActivitySessionTypes.NativeAttemptReceipt;
    private const string QuizSessionActivityType = ActivitySessionTypes.VocabularyReview;
    private static readonly JsonSerializerOptions JsonOptions = NativeJson.Web;

    public async Task<NativeQuizCommitReceipt?> FindAsync(
        string userId, string launchContextKey, string turnId, CancellationToken cancellationToken)
    {
        RequireRequest(userId, launchContextKey, turnId, cancellationToken);
        var database = await databases.ForOwnerAsync(userId, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        // One read snapshot for the receipt and everything it is checked against.
        await using var transaction = connection.BeginTransaction(IsolationLevel.Serializable, deferred: true);
        var existing = await ReadReceiptAsync(connection, transaction, userId, launchContextKey, turnId,
            cancellationToken).ConfigureAwait(false);
        RequireOwner(userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        RequireOwner(userId, cancellationToken);
        return existing?.Receipt;
    }

    public async Task<IReadOnlySet<string>> FindAnsweredWordIdsAsync(
        string userId, string launchContextKey, string sourceSessionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(launchContextKey)
            || string.IsNullOrWhiteSpace(sourceSessionId))
            throw new ArgumentException("A quiz receipt read needs an owner, a launch context and a run.");
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(userId, cancellationToken);
        var database = await databases.ForOwnerAsync(userId, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);

        var runStartedAt = await DeviceQuizRows.SingleOrDefaultAsync(connection, null,
            """
            SELECT "StartedAt" FROM "ActivitySession"
            WHERE "Id" = @id AND "UserId" = @owner AND "LaunchContextKey" = @key
            """, r => (DateTime?)r.Time("StartedAt"), cancellationToken,
            ("@id", sourceSessionId), ("@owner", userId), ("@key", launchContextKey)).ConfigureAwait(false);
        if (runStartedAt is null)
            return new HashSet<string>(StringComparer.Ordinal);

        // As the EF adapter: receipts whose key starts with this context, written since the run began.
        var prefix = NativeJson.Serialize(new[] { launchContextKey }, JsonOptions)[..^1] + ",";
        var rows = await connection.QueryAsync(
            """
            SELECT "StateJson", "StartedAt" FROM "ActivitySession"
            WHERE "UserId" = @owner AND "ActivityType" = @type
              AND substr("LaunchContextKey", 1, length(@prefix)) = @prefix
            """, r => (Json: r.Str("StateJson"), StartedAt: r.Time("StartedAt")), cancellationToken,
            ("@owner", userId), ("@type", ReceiptActivityType), ("@prefix", prefix)).ConfigureAwait(false);
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (json, startedAt) in rows)
        {
            if (startedAt < runStartedAt)
                continue;
            var journal = ParseJournal(json);
            if (journal.UserId == userId && journal.LaunchContextKey == launchContextKey
                && journal.SourceSessionId == sourceSessionId)
                words.Add(journal.Attempt?.VocabularyWordId
                    ?? throw new InvalidOperationException("Quiz attempt receipt identity is invalid."));
        }
        RequireOwner(userId, cancellationToken);
        return words;
    }

    public async Task<NativeQuizCommitReceipt> CommitAsync(
        string userId, string launchContextKey, string turnId,
        VocabularyAttempt attempt, CancellationToken cancellationToken)
    {
        RequireRequest(userId, launchContextKey, turnId, cancellationToken);
        ArgumentNullException.ThrowIfNull(attempt);
        // VocabularyAttempt is mutable: freeze every field before the first await.
        var frozenAttempt = NativeJson.Deserialize<VocabularyAttempt>(
            NativeJson.Serialize(attempt, JsonOptions), JsonOptions)
            ?? throw new InvalidOperationException("Quiz attempt could not be captured.");
        if (frozenAttempt.UserId != userId)
            throw new UnauthorizedAccessException("Quiz attempt belongs to another owner.");

        var localDate = LocalDate();
        var database = await databases.ForOwnerAsync(userId, cancellationToken).ConfigureAwait(false);
        var replayed = await database.WriteAsync(async (connection, transaction) =>
        {
            RequireOwner(userId, cancellationToken);
            var existing = await ReadReceiptAsync(connection, transaction, userId, launchContextKey, turnId,
                cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                if (!NativeQuizReceiptRules.SameAttempt(existing.State.Attempt, frozenAttempt))
                    throw new InvalidOperationException(
                        "A committed quiz turn cannot be replayed with a different attempt.");
                RequireOwner(userId, cancellationToken);
                return existing.Receipt;
            }

            var source = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                $"""
                SELECT {DeviceQuizRows.SessionColumns} FROM "ActivitySession"
                WHERE "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key
                  AND "Status" = @status
                """, DeviceQuizRows.ReadSession, cancellationToken,
                ("@owner", userId), ("@type", QuizSessionActivityType), ("@key", launchContextKey),
                ("@status", DeviceQuizRows.InProgress)).ConfigureAwait(false)
                ?? throw new InvalidOperationException(
                    "Quiz scoring requires a persisted, in-progress pending turn.");
            var stored = NativeQuizReceiptRules.ReadStoredState(source.StateJson);
            if (stored.PlanDate != localDate)
                throw new InvalidOperationException(
                    "Quiz scoring requires the approved current user-local plan day.");
            var approved = await RequireApprovedPendingAsync(connection, transaction, userId, launchContextKey,
                turnId, stored, frozenAttempt, cancellationToken).ConfigureAwait(false);

            var mode = await DeviceQuizRows.LearningModeAsync(connection, transaction, userId, cancellationToken)
                .ConfigureAwait(false);
            var storedProgress = await DeviceQuizRows.FindProgressAsync(connection, transaction, userId,
                frozenAttempt.VocabularyWordId, cancellationToken).ConfigureAwait(false);
            // EF reads the stage before the save from the stored row (StageChanges.cs).
            var stageBefore = DeviceQuizRows.StageOf(mode, storedProgress);
            var progress = storedProgress
                ?? VocabularyProgressService.CreateNewProgress(userId, frozenAttempt.VocabularyWordId, DateTime.UtcNow);
            VocabularyProgressService.ApplyAttemptScoring(progress, frozenAttempt, DateTime.UtcNow, mode);
            // VocabularyProgressRepository.SaveAsync also refreshes UpdatedAt.
            progress.UpdatedAt = DateTime.UtcNow;
            RequireOwner(userId, cancellationToken);
            await DeviceQuizRows.SaveProgressAsync(connection, transaction, progress, storedProgress is not null,
                cancellationToken).ConfigureAwait(false);
            await DeviceQuizRows.RecordStageChangeAsync(connection, transaction, stageBefore, progress, mode,
                DateTime.UtcNow, cancellationToken).ConfigureAwait(false);

            await RecordDirectConstituentExposuresAsync(connection, transaction, userId, approved.Word,
                frozenAttempt, mode, cancellationToken).ConfigureAwait(false);
            var context = VocabularyProgressService.CreateLearningContext(progress.Id, frozenAttempt, DateTime.UtcNow);
            // Match the source repository's new-context timestamp treatment.
            context.UpdatedAt = DateTime.UtcNow;
            context.CreatedAt = DateTime.UtcNow;
            await DeviceQuizRows.InsertContextAsync(connection, transaction, context, cancellationToken)
                .ConfigureAwait(false);
            // The answer is history: the server scores it again from this.
            await DeviceOutbox.EnqueueAttemptAsync(connection, transaction, userId, new SyncVocabularyAttempt(
                context.Id, frozenAttempt.VocabularyWordId, frozenAttempt.Activity, frozenAttempt.InputMode,
                frozenAttempt.WasCorrect, frozenAttempt.DifficultyWeight, frozenAttempt.ContextType,
                frozenAttempt.LearningResourceId, frozenAttempt.UserInput, frozenAttempt.ExpectedAnswer,
                frozenAttempt.ResponseTimeMs, frozenAttempt.UserConfidence, frozenAttempt.PenaltyOverride,
                context.LearnedAt), cancellationToken).ConfigureAwait(false);

            var nowUtc = DateTime.UtcNow;
            var journal = new Receipts.StoredAttemptReceipt
            {
                UserId = userId,
                LaunchContextKey = launchContextKey,
                TurnId = turnId,
                PlanDate = stored.PlanDate,
                PlanId = approved.PlanId ?? string.Empty,
                PlanItemRowId = approved.Card.Id,
                SourceSessionId = source.Id,
                SourceStateJson = source.StateJson,
                Attempt = frozenAttempt,
                ScoredProgress = progress,
                LearningContextId = context.Id
            };
            // Device-only: never queued.
            await DeviceQuizRows.InsertSessionAsync(connection, transaction, new ActivitySession
            {
                Id = ActivitySessionTypes.NewReceiptId(),
                UserId = userId,
                ActivityType = ReceiptActivityType,
                LaunchContextKey = NativeQuizReceiptRules.ReceiptKey(launchContextKey, turnId),
                StateJson = NativeJson.Serialize(journal, JsonOptions),
                Status = ActivitySessionStatus.InProgress,
                StartedAt = nowUtc,
                UpdatedAt = nowUtc
            }, cancellationToken).ConfigureAwait(false);

            // The source pending snapshot must still be the one validated in this transaction.
            var sourceJson = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                """
                SELECT "StateJson" FROM "ActivitySession"
                WHERE "Id" = @id AND "UserId" = @owner AND "ActivityType" = @type
                  AND "LaunchContextKey" = @key AND "Status" = @status
                """, r => r.Str("StateJson"), cancellationToken,
                ("@id", source.Id), ("@owner", userId), ("@type", QuizSessionActivityType),
                ("@key", launchContextKey), ("@status", DeviceQuizRows.InProgress)).ConfigureAwait(false);
            if (!string.Equals(sourceJson, source.StateJson, StringComparison.Ordinal)
                || LocalDate() != stored.PlanDate)
                throw new InvalidOperationException(
                    "The pending quiz turn or its local plan date changed before commit.");
            RequireOwner(userId, cancellationToken);
            return (NativeQuizCommitReceipt?)null;
        }, cancellationToken).ConfigureAwait(false);
        if (replayed is not null)
        {
            RequireOwner(userId, cancellationToken);
            return replayed;
        }

        // A commit result is not success-shaped until it reads back with its progress and context.
        await using var readBack = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var verified = (await ReadReceiptAsync(readBack, null, userId, launchContextKey, turnId,
            cancellationToken).ConfigureAwait(false))?.Receipt
            ?? throw new InvalidOperationException("The committed quiz attempt receipt could not be verified.");
        RequireOwner(userId, cancellationToken);
        logger.LogDebug("Device quiz turn committed; the sync monitor sends the queued answer.");
        return verified;
    }

    private async Task<VerifiedReceipt?> ReadReceiptAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string userId,
        string launchContextKey, string turnId, CancellationToken cancellationToken)
    {
        var row = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            $"""
            SELECT {DeviceQuizRows.SessionColumns} FROM "ActivitySession"
            WHERE "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key
            """, DeviceQuizRows.ReadSession, cancellationToken,
            ("@owner", userId), ("@type", ReceiptActivityType),
            ("@key", NativeQuizReceiptRules.ReceiptKey(launchContextKey, turnId))).ConfigureAwait(false);
        if (row is null)
            return null;
        // Changing the status would release the partial unique index: never score again.
        if (row.Status != ActivitySessionStatus.InProgress)
            throw new InvalidOperationException(
                "A quiz attempt receipt lost its permanent uniqueness reservation.");

        var journal = ParseJournal(row.StateJson);
        if (journal.Version != 1 || journal.UserId != userId
            || journal.LaunchContextKey != launchContextKey || journal.TurnId != turnId
            || string.IsNullOrWhiteSpace(journal.SourceSessionId) || journal.PlanId is null
            || string.IsNullOrWhiteSpace(journal.PlanItemRowId)
            || string.IsNullOrWhiteSpace(journal.LearningContextId)
            || journal.Attempt is null || journal.ScoredProgress is null)
            throw new InvalidOperationException("Quiz attempt receipt identity is invalid.");

        var source = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            $"""
            SELECT {DeviceQuizRows.SessionColumns} FROM "ActivitySession"
            WHERE "Id" = @id AND "UserId" = @owner AND "ActivityType" = @type AND "LaunchContextKey" = @key
            """, DeviceQuizRows.ReadSession, cancellationToken,
            ("@id", journal.SourceSessionId), ("@owner", userId), ("@type", QuizSessionActivityType),
            ("@key", launchContextKey)).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Quiz attempt receipt has no owned source session.");
        var captured = NativeQuizReceiptRules.ReadStoredState(journal.SourceStateJson);
        if (captured.PlanDate != journal.PlanDate)
            throw new InvalidOperationException("Quiz attempt receipt plan date changed.");
        if (string.IsNullOrEmpty(captured.Snapshot.PlanItemId) != string.IsNullOrEmpty(journal.PlanId))
            throw new InvalidOperationException("Quiz receipt's direct/assigned launch identity changed.");
        await RequireHistoricalPendingAsync(connection, transaction, userId, launchContextKey, turnId, captured,
            journal, cancellationToken).ConfigureAwait(false);

        var current = NativeQuizReceiptRules.ReadStoredState(source.StateJson);
        if (current.UserId != userId || current.PlanDate != journal.PlanDate
            || current.LaunchContextKey != launchContextKey
            || current.Snapshot.PlanItemId != captured.Snapshot.PlanItemId
            || current.PlanItemRowId != captured.PlanItemRowId
            || VocabQuizSessionSnapshot.BuildLaunchContextKey(
                current.Snapshot.PlanItemId, current.Snapshot.FocusVocabularyIds,
                current.Snapshot.ResourceIds, current.Snapshot.DueOnly,
                current.Snapshot.SkillId) != launchContextKey
            || current.TurnId == turnId
                && (current.PendingAttempt is null && !current.SummaryVisible
                    || current.PendingAttempt is not null
                        && !NativeQuizReceiptRules.SameAttempt(current.PendingAttempt, journal.Attempt)))
            throw new InvalidOperationException(
                "The quiz source session no longer agrees with its turn receipt.");

        var scored = journal.ScoredProgress;
        if (string.IsNullOrWhiteSpace(scored.Id) || scored.UserId != userId
            || scored.VocabularyWordId != journal.Attempt.VocabularyWordId
            || scored.TotalAttempts <= 0)
            throw new InvalidOperationException("The quiz receipt contains no owned scored progress.");
        var persisted = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            DeviceQuizRows.SelectProgress + " WHERE \"Id\" = @id AND \"UserId\" = @owner AND \"VocabularyWordId\" = @word",
            DeviceQuizRows.ReadProgress, cancellationToken,
            ("@id", scored.Id), ("@owner", userId), ("@word", scored.VocabularyWordId)).ConfigureAwait(false);
        if (persisted is null || persisted.TotalAttempts < scored.TotalAttempts
            || persisted.CorrectAttempts < scored.CorrectAttempts)
            throw new InvalidOperationException("The quiz receipt's scored progress is not persisted.");

        var context = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            """
            SELECT * FROM "VocabularyLearningContext" WHERE "Id" = @id AND "VocabularyProgressId" = @progress
            """, DeviceQuizRows.ReadContext, cancellationToken,
            ("@id", journal.LearningContextId), ("@progress", persisted.Id)).ConfigureAwait(false);
        if (context is null || !NativeQuizReceiptRules.ContextMatches(context, journal.Attempt))
            throw new InvalidOperationException("The quiz receipt's learning context is not persisted.");

        return new VerifiedReceipt(new NativeQuizCommitReceipt(turnId, scored), journal);
    }

    private static async Task<ApprovedPending> RequireApprovedPendingAsync(
        SqliteConnection connection, SqliteTransaction transaction, string userId, string launchContextKey,
        string turnId, VocabQuizSavedState stored, VocabularyAttempt attempt, CancellationToken cancellationToken)
    {
        var snapshot = NativeQuizReceiptRules.ValidatePendingTurn(userId, launchContextKey, turnId, stored, attempt);
        var date = DeviceValues.Date(stored.PlanDate);
        if (string.IsNullOrWhiteSpace(snapshot.PlanItemId))
        {
            var adHoc = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                CardSelect + """
                 WHERE "Id" = @id AND "UserProfileId" = @owner AND substr("Date", 1, 10) = @date
                   AND "PlanItemId" = @item AND substr("PlanItemId", 1, 6) = 'adhoc-'
                   AND "ActivityType" = @type AND "IsArchived" = 0
                """, ReadCard, cancellationToken,
                ("@id", stored.PlanItemRowId), ("@owner", userId), ("@date", date),
                ("@item", stored.AdHocPlanItemId), ("@type", QuizSessionActivityType)).ConfigureAwait(false);
            if (adHoc is null
                || adHoc.ResourceId != (snapshot.DueOnly || snapshot.ResourceIds.Count != 1
                    ? null : snapshot.ResourceIds[0])
                || adHoc.SkillId != snapshot.SkillId)
                throw new InvalidOperationException(
                    "Direct quiz scoring needs its current owned ad-hoc activity row.");
            var directWord = await RequireOwnedSnapshotAsync(connection, transaction, userId, snapshot, attempt,
                adHoc, snapshot.FocusVocabularyIds, cancellationToken).ConfigureAwait(false);
            return new ApprovedPending(null, adHoc, directWord);
        }
        var plan = await PlanOfItemAsync(connection, transaction, userId, date, snapshot.PlanItemId,
            cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Quiz scoring requires an owned plan for its local day.");
        // Only the one active row of the logical item can authorize a new attempt.
        var card = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            CardSelect + """
             WHERE "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
               AND "IsArchived" = 0
            """, ReadCard, cancellationToken,
            ("@owner", userId), ("@date", date), ("@item", snapshot.PlanItemId)).ConfigureAwait(false);
        if (card is null || card.ActivityType != QuizSessionActivityType
            || stored.PlanItemRowId != card.Id
            || card.IsCompleted != stored.IsRepractice
            || card.IsCompleted != (card.CompletedAt is not null)
            || card.ResourceId != snapshot.ResourceIds.SingleOrDefault()
            || card.SkillId != snapshot.SkillId)
            throw new InvalidOperationException("Quiz scoring requires its assigned, active plan card.");

        var focus = VocabQuizLaunchValidator.GetPlanFocusVocabularyIds(plan.FocusVocabularyFacts, plan.NarrativeFacts);
        if (snapshot.FocusVocabularyIds.Count != focus.Count
            || !snapshot.FocusVocabularyIds.ToHashSet(StringComparer.Ordinal).SetEquals(focus))
            throw new InvalidOperationException("Quiz snapshot does not match the plan's assigned vocabulary.");

        var word = await RequireOwnedSnapshotAsync(connection, transaction, userId, snapshot, attempt, card, focus,
            cancellationToken).ConfigureAwait(false);
        return new ApprovedPending(plan.Id, card, word);
    }

    private static async Task RequireHistoricalPendingAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string userId, string launchContextKey,
        string turnId, VocabQuizSavedState captured, Receipts.StoredAttemptReceipt journal,
        CancellationToken cancellationToken)
    {
        var snapshot = NativeQuizReceiptRules.ValidatePendingTurn(userId, launchContextKey, turnId, captured, journal.Attempt);
        var date = DeviceValues.Date(captured.PlanDate);
        if (string.IsNullOrWhiteSpace(snapshot.PlanItemId))
        {
            var adHoc = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
                CardSelect + """
                 WHERE "Id" = @id AND "UserProfileId" = @owner AND substr("Date", 1, 10) = @date
                   AND "PlanItemId" = @item AND substr("PlanItemId", 1, 6) = 'adhoc-' AND "ActivityType" = @type
                """, ReadCard, cancellationToken,
                ("@id", journal.PlanItemRowId), ("@owner", userId), ("@date", date),
                ("@item", captured.AdHocPlanItemId), ("@type", QuizSessionActivityType)).ConfigureAwait(false);
            if (adHoc is null || journal.PlanId.Length != 0
                || adHoc.ResourceId != (snapshot.DueOnly || snapshot.ResourceIds.Count != 1
                    ? null : snapshot.ResourceIds[0])
                || adHoc.SkillId != snapshot.SkillId)
                throw new InvalidOperationException("Direct quiz receipt lost its original owned activity row.");
            await RequireOwnedSnapshotAsync(connection, transaction, userId, snapshot, journal.Attempt, adHoc,
                snapshot.FocusVocabularyIds, cancellationToken).ConfigureAwait(false);
            return;
        }
        // The receipt's original row ID is the stable evidence; a regenerated plan may archive it.
        var card = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            CardSelect + """
             WHERE "Id" = @id AND "UserProfileId" = @owner AND substr("Date", 1, 10) = @date AND "PlanItemId" = @item
            """, ReadCard, cancellationToken,
            ("@id", journal.PlanItemRowId), ("@owner", userId), ("@date", date),
            ("@item", snapshot.PlanItemId)).ConfigureAwait(false);
        if (card is null || card.ActivityType != QuizSessionActivityType
            || captured.PlanItemRowId != journal.PlanItemRowId
            || card.ResourceId != snapshot.ResourceIds.SingleOrDefault()
            || card.SkillId != snapshot.SkillId)
            throw new InvalidOperationException("Quiz attempt receipt lost its original owned plan card.");
        await RequireOwnedSnapshotAsync(connection, transaction, userId, snapshot, journal.Attempt, card,
            snapshot.FocusVocabularyIds, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<QuizWord> RequireOwnedSnapshotAsync(
        SqliteConnection connection, SqliteTransaction? transaction, string userId,
        VocabQuizSessionSnapshot snapshot, VocabularyAttempt attempt, Card card, IReadOnlyList<string> focus,
        CancellationToken cancellationToken)
    {
        var selectedResourceIds = snapshot.ResourceIds.ToHashSet(StringComparer.Ordinal);
        var resources = Sql.InList("r", selectedResourceIds);
        if (await connection.CountAsync(transaction,
                $"SELECT COUNT(*) FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({resources.Placeholders})",
                cancellationToken, [("@owner", userId), .. resources.Args]).ConfigureAwait(false)
            != selectedResourceIds.Count)
            throw new InvalidOperationException("Quiz resources are not owned by the active user.");
        if (snapshot.SkillId is not null
            && !await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"SkillProfile\" WHERE \"Id\" = @skill AND \"UserProfileId\" = @owner",
                cancellationToken, ("@skill", snapshot.SkillId), ("@owner", userId)).ConfigureAwait(false))
            throw new InvalidOperationException("Quiz plan skill is not owned by the active user.");

        var batchIds = snapshot.BatchPool.Select(item => item.WordId).ToArray();
        // Session words include a word mastered mid-round; it must still be owned.
        var checkedIds = batchIds.Union(snapshot.SessionItemsWordIds, StringComparer.Ordinal).ToArray();
        var anyOwnedResource = selectedResourceIds.Count == 0
            || card.PlanItemId.StartsWith("adhoc-", StringComparison.Ordinal)
                && (snapshot.DueOnly || snapshot.FocusVocabularyIds.Count > 0);
        var words = Sql.InList("w", checkedIds);
        // Only the owner's words; with a resource scope, those the owner's selected resources link.
        var reachable = anyOwnedResource
            ? await connection.QueryAsync(transaction,
                $"SELECT \"Id\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({words.Placeholders})",
                r => r.Str("Id"), cancellationToken, [("@owner", userId), .. words.Args]).ConfigureAwait(false)
            : await connection.QueryAsync(transaction,
                $"""
                SELECT DISTINCT m."VocabularyWordId" AS "Id"
                FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE r."UserProfileId" = @owner AND r."Id" IN ({resources.Placeholders})
                  AND m."VocabularyWordId" IN ({words.Placeholders})
                  AND m."VocabularyWordId" IN (SELECT "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner)
                """, r => r.Str("Id"), cancellationToken,
                [("@owner", userId), .. resources.Args, .. words.Args]).ConfigureAwait(false);
        if (batchIds.Any(id => !reachable.Contains(id, StringComparer.Ordinal))
            || focus.Count > 0 && batchIds.Any(id => !focus.Contains(id, StringComparer.Ordinal))
            || VocabQuizLaunchValidator.CountRejectedSnapshotReferences(
                snapshot, card.PlanItemId.StartsWith("adhoc-", StringComparison.Ordinal)
                    ? string.Empty : card.PlanItemId,
                focus, snapshot.ResourceIds, snapshot.DueOnly, card.SkillId, reachable) != 0)
            throw new InvalidOperationException(
                "Quiz pending turn references vocabulary outside its approved owner graph.");

        var word = await DeviceQuizRows.SingleOrDefaultAsync(connection, transaction,
            """
            SELECT "Id", "TargetLanguageTerm", "NativeLanguageTerm", "LexicalUnitType" FROM "VocabularyWord"
            WHERE "UserProfileId" = @owner AND "Id" = @id
            """, r => new QuizWord(r.Str("Id"), r.StrOrNull("TargetLanguageTerm"), r.StrOrNull("NativeLanguageTerm"),
                (LexicalUnitType)r.Int("LexicalUnitType")), cancellationToken,
            ("@owner", userId), ("@id", attempt.VocabularyWordId)).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Quiz pending word is missing.");
        var expected = snapshot.PromptUsesNativeLanguage ? word.TargetLanguageTerm : word.NativeLanguageTerm;
        if (string.IsNullOrWhiteSpace(expected)
            || !string.Equals(expected, attempt.ExpectedAnswer, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Quiz pending answer does not match the persisted word and direction.");
        return word;
    }

    /// <summary>
    /// The phrase's parts get a passive exposure, as the EF adapter's
    /// RecordDirectConstituentExposuresAsync. The server does not apply these yet, so the device
    /// writes them as its own calculated rows (provisional, not queued).
    /// </summary>
    private static async Task RecordDirectConstituentExposuresAsync(
        SqliteConnection connection, SqliteTransaction transaction, string userId, QuizWord word,
        VocabularyAttempt attempt, LearningMode mode, CancellationToken cancellationToken)
    {
        var activity = VocabularyProgressService.CreateConstituentCascadeActivity(word.LexicalUnitType, attempt);
        if (activity is null)
            return;
        // Only parts recorded to the learner (the one ownership rule).
        var constituentIds = await connection.QueryAsync(transaction,
            """
            SELECT pc."ConstituentWordId" AS "Id" FROM "PhraseConstituent" pc
            WHERE pc."PhraseWordId" = @phrase AND pc."ConstituentWordId" IS NOT NULL
              AND pc."ConstituentWordId" IN (SELECT "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner)
            """, r => r.Str("Id"), cancellationToken, ("@phrase", word.Id), ("@owner", userId)).ConfigureAwait(false);
        foreach (var constituentId in constituentIds)
        {
            var stored = await DeviceQuizRows.FindProgressAsync(connection, transaction, userId, constituentId,
                cancellationToken).ConfigureAwait(false);
            var stageBefore = DeviceQuizRows.StageOf(mode, stored);
            var child = stored ?? VocabularyProgressService.CreateNewProgress(userId, constituentId, DateTime.UtcNow);
            var exposedAt = DateTime.UtcNow;
            var context = VocabularyProgressService.CreatePassiveExposureContext(child.Id, activity, exposedAt);
            context.CreatedAt = exposedAt;
            context.UpdatedAt = exposedAt;
            VocabularyProgressService.ApplyPassiveExposure(child, exposedAt);
            await DeviceQuizRows.SaveProgressAsync(connection, transaction, child, stored is not null,
                cancellationToken).ConfigureAwait(false);
            await DeviceQuizRows.RecordStageChangeAsync(connection, transaction, stageBefore, child, mode, exposedAt,
                cancellationToken).ConfigureAwait(false);
            await DeviceQuizRows.InsertContextAsync(connection, transaction, context, cancellationToken)
                .ConfigureAwait(false);
            await DeviceQuizRows.MarkProvisionalAsync(connection, transaction, "VocabularyLearningContext",
                context.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>PlanLanguage.PlanOfItem: the owner's plan for the day in the item's language, newest first.</summary>
    internal static Task<PlanRow?> PlanOfItemAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string userId, string date, string planItemId, CancellationToken cancellationToken) =>
        connection.FirstOrDefaultAsync(transaction,
            """
            SELECT p."Id", p."FocusVocabularyFacts", p."NarrativeFacts" FROM "DailyPlan" p
            WHERE p."UserProfileId" = @owner AND substr(p."Date", 1, 10) = @date
              AND EXISTS (SELECT 1 FROM "DailyPlanCompletion" c
                          WHERE c."UserProfileId" = @owner AND substr(c."Date", 1, 10) = @date
                            AND c."PlanItemId" = @item AND c."Language" IS p."Language")
            ORDER BY p."GeneratedAtUtc" DESC LIMIT 1
            """, r => new PlanRow(r.Str("Id"), r.StrOrNull("FocusVocabularyFacts"), r.StrOrNull("NarrativeFacts")),
            cancellationToken, ("@owner", userId), ("@date", date), ("@item", planItemId));

    private const string CardSelect =
        "SELECT \"Id\", \"PlanItemId\", \"ActivityType\", \"ResourceId\", \"SkillId\", \"IsCompleted\", "
        + "\"CompletedAt\" FROM \"DailyPlanCompletion\"";

    private static Card ReadCard(SqliteDataReader r) => new(r.Str("Id"), r.Str("PlanItemId"), r.Str("ActivityType"),
        r.StrOrNull("ResourceId"), r.StrOrNull("SkillId"), r.Bool("IsCompleted"), r.TimeOrNull("CompletedAt"));

    private static Receipts.StoredAttemptReceipt ParseJournal(string json)
    {
        try
        {
            return NativeJson.Deserialize<Receipts.StoredAttemptReceipt>(json, JsonOptions)
                ?? throw new JsonException("Quiz attempt receipt is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("The persisted quiz attempt receipt is invalid.", ex);
        }
    }

    private DateOnly LocalDate()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPlanDateContext>().UserLocalDate;
    }

    private void RequireOwner(string userId, CancellationToken cancellationToken) =>
        NativeQuizOwnerGuard.RequireActiveOwner(userId, userScope, preferences, cancellationToken);

    private void RequireRequest(string userId, string launchContextKey, string turnId,
        CancellationToken cancellationToken)
    {
        RequireOwner(userId, cancellationToken);
        if (string.IsNullOrWhiteSpace(launchContextKey) || launchContextKey.Length > 2048
            || !Guid.TryParseExact(turnId, "N", out _))
            throw new InvalidOperationException("Quiz receipt requires a valid launch context and stable turn ID.");
    }

    internal sealed record PlanRow(string Id, string? FocusVocabularyFacts, string? NarrativeFacts);

    private sealed record Card(string Id, string PlanItemId, string ActivityType, string? ResourceId,
        string? SkillId, bool IsCompleted, DateTime? CompletedAt);

    private sealed record QuizWord(string Id, string? TargetLanguageTerm, string? NativeLanguageTerm,
        LexicalUnitType LexicalUnitType);

    private sealed record ApprovedPending(string? PlanId, Card Card, QuizWord Word);

    private sealed record VerifiedReceipt(NativeQuizCommitReceipt Receipt, Receipts.StoredAttemptReceipt State);
}
