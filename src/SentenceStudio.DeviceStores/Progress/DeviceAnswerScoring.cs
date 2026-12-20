using Microsoft.Data.Sqlite;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Progress;

/// <summary>
/// One answer to a word, scored on the device inside the caller's write transaction: the rules of
/// <see cref="VocabularyProgressService"/> (its static scoring), the stage change, the passive
/// exposure of a phrase's parts and the answer's learning context. The answer is history and is
/// queued as <see cref="SyncChangeKinds.VocabularyAttempt"/>; the progress, stage changes and part
/// exposures are the device's calculated copies (provisional), replaced by the server's.
/// </summary>
internal static class DeviceAnswerScoring
{
    internal sealed record Scored(VocabularyProgress Progress, VocabularyLearningContext Context);

    internal static async Task<Scored> RecordAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, VocabularyAttempt attempt, LexicalUnitType lexicalUnitType, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (attempt.UserId != owner)
            throw new UnauthorizedAccessException("An answer is scored only for its own learner.");
        var now = DateTime.UtcNow;
        var mode = await DeviceQuizRows.LearningModeAsync(connection, transaction, owner, cancellationToken)
            .ConfigureAwait(false);
        var stored = await DeviceQuizRows.FindProgressAsync(connection, transaction, owner,
            attempt.VocabularyWordId, cancellationToken).ConfigureAwait(false);
        // EF reads the stage before the save from the stored row (StageChanges.cs).
        var stageBefore = DeviceQuizRows.StageOf(mode, stored);
        var progress = stored ?? VocabularyProgressService.CreateNewProgress(owner, attempt.VocabularyWordId, now);
        VocabularyProgressService.ApplyAttemptScoring(progress, attempt, now, mode);
        // VocabularyProgressRepository.SaveAsync also refreshes UpdatedAt.
        progress.UpdatedAt = now;
        await DeviceQuizRows.SaveProgressAsync(connection, transaction, progress, stored is not null,
            cancellationToken).ConfigureAwait(false);
        await DeviceQuizRows.RecordStageChangeAsync(connection, transaction, stageBefore, progress, mode, now,
            cancellationToken).ConfigureAwait(false);

        await ExposePartsAsync(connection, transaction, owner, attempt.VocabularyWordId, lexicalUnitType, attempt,
            mode, cancellationToken).ConfigureAwait(false);
        var context = VocabularyProgressService.CreateLearningContext(progress.Id, attempt, now);
        // Match the source repository's new-context timestamp treatment.
        context.CreatedAt = now;
        context.UpdatedAt = now;
        await DeviceQuizRows.InsertContextAsync(connection, transaction, context, cancellationToken)
            .ConfigureAwait(false);
        // The answer is history: the server scores it again from this.
        await DeviceOutbox.EnqueueAttemptAsync(connection, transaction, owner, new SyncVocabularyAttempt(
            context.Id, attempt.VocabularyWordId, attempt.Activity, attempt.InputMode,
            attempt.WasCorrect, attempt.DifficultyWeight, attempt.ContextType,
            attempt.LearningResourceId, attempt.UserInput, attempt.ExpectedAnswer,
            attempt.ResponseTimeMs, attempt.UserConfidence, attempt.PenaltyOverride,
            context.LearnedAt), cancellationToken).ConfigureAwait(false);
        return new Scored(progress, context);
    }

    /// <summary>
    /// A passive exposure of one word (a Reading lookup, a phrase's part): its context and
    /// exposure count, no score. The server does not record these yet, so they are the device's
    /// own calculated rows (provisional, not queued; docs/nativeaot-phase0.md).
    /// </summary>
    internal static async Task<VocabularyProgress> ExposeAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, string wordId, string activity, LearningMode mode,
        CancellationToken cancellationToken)
    {
        var stored = await DeviceQuizRows.FindProgressAsync(connection, transaction, owner, wordId,
            cancellationToken).ConfigureAwait(false);
        var stageBefore = DeviceQuizRows.StageOf(mode, stored);
        var exposedAt = DateTime.UtcNow;
        var progress = stored ?? VocabularyProgressService.CreateNewProgress(owner, wordId, exposedAt);
        var context = VocabularyProgressService.CreatePassiveExposureContext(progress.Id, activity, exposedAt);
        context.CreatedAt = exposedAt;
        context.UpdatedAt = exposedAt;
        VocabularyProgressService.ApplyPassiveExposure(progress, exposedAt);
        await DeviceQuizRows.SaveProgressAsync(connection, transaction, progress, stored is not null,
            cancellationToken).ConfigureAwait(false);
        await DeviceQuizRows.RecordStageChangeAsync(connection, transaction, stageBefore, progress, mode, exposedAt,
            cancellationToken).ConfigureAwait(false);
        await DeviceQuizRows.InsertContextAsync(connection, transaction, context, cancellationToken)
            .ConfigureAwait(false);
        await DeviceQuizRows.MarkProvisionalAsync(connection, transaction, "VocabularyLearningContext",
            context.Id, cancellationToken).ConfigureAwait(false);
        return progress;
    }

    /// <summary>A phrase's recorded parts that are the learner's own get a passive exposure.</summary>
    private static async Task ExposePartsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string phraseWordId, LexicalUnitType lexicalUnitType, VocabularyAttempt attempt,
        LearningMode mode, CancellationToken cancellationToken)
    {
        var activity = VocabularyProgressService.CreateConstituentCascadeActivity(lexicalUnitType, attempt);
        if (activity is null)
            return;
        var constituentIds = await connection.QueryAsync(transaction,
            """
            SELECT pc."ConstituentWordId" AS "Id" FROM "PhraseConstituent" pc
            WHERE pc."PhraseWordId" = @phrase AND pc."ConstituentWordId" IS NOT NULL
              AND pc."ConstituentWordId" IN (SELECT "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner)
            """, r => r.Str("Id"), cancellationToken, ("@phrase", phraseWordId), ("@owner", owner)).ConfigureAwait(false);
        foreach (var constituentId in constituentIds)
            await ExposeAsync(connection, transaction, owner, constituentId, activity, mode, cancellationToken)
                .ConfigureAwait(false);
    }
}
