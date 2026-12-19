using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Progress;

/// <summary>
/// The learner's marks (Mark Known, Practice again, Start over) on the device, with the checks of
/// <see cref="VocabularyProgressRepository.ApplyLearnerActionAsync(ApplicationDbContext, IReadOnlyCollection{string}, VocabularyLearnerAction, string, ILogger, CancellationToken)"/>,
/// inside the caller's write transaction. The mark is queued as <c>vocabulary.mark</c>; the
/// progress rows it changes are the device's calculated copies until the server's arrive.
/// </summary>
internal static class DeviceLearnerMarks
{
    internal static async Task<VocabularyMarkResult> ApplyAsync(SqliteConnection connection,
        SqliteTransaction transaction, string owner, IReadOnlyCollection<string> wordIds,
        VocabularyLearnerAction action, ILogger logger, CancellationToken cancellationToken)
    {
        var ids = wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (string.IsNullOrEmpty(owner) || ids.Length == 0)
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        var mode = await DeviceQuizRows.LearningModeAsync(connection, transaction, owner, cancellationToken)
            .ConfigureAwait(false);
        if (action == VocabularyLearnerAction.MarkKnown && mode != LearningMode.LearnerLed)
        {
            logger.LogWarning("Mark Known refused: the learner is in Practice-led, where marks are not read.");
            return VocabularyMarkResult.Refused("Vocabulary_MarkKnownPracticeLed");
        }

        var words = Sql.InList("w", ids);
        var owned = await connection.QueryAsync(transaction,
            $"SELECT \"Id\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({words.Placeholders})",
            r => r.Str("Id"), cancellationToken, [("@owner", owner), .. words.Args]).ConfigureAwait(false);
        if (owned.Count == 0)
        {
            logger.LogWarning("A learner mark named none of the learner's own words; nothing written.");
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        }

        var now = DateTime.UtcNow;
        var changedIds = new List<string>();
        foreach (var wordId in ids.Where(owned.Contains))
        {
            var stored = await DeviceQuizRows.FindProgressAsync(connection, transaction, owner, wordId,
                cancellationToken).ConfigureAwait(false);
            // Practice again is for a Known word: on any other it would raise or lower a score
            // practice earned.
            if (action == VocabularyLearnerAction.PracticeAgain
                && (stored is null || !VocabularyKnownRule.IsKnown(stored, mode)))
                continue;
            var stageBefore = DeviceQuizRows.StageOf(mode, stored);
            var marked = stored ?? new VocabularyProgress
            {
                VocabularyWordId = wordId, UserId = owner, FirstSeenAt = now, LastPracticedAt = now,
                CreatedAt = now, UpdatedAt = now, ReviewInterval = 1, EaseFactor = 2.5f,
            };
            switch (action)
            {
                case VocabularyLearnerAction.MarkKnown:
                    VocabularyKnownMarks.MarkKnown(marked, now);
                    break;
                case VocabularyLearnerAction.PracticeAgain:
                    VocabularyKnownMarks.PracticeAgain(marked, now);
                    break;
                default:
                    VocabularyKnownMarks.StartOver(marked, now);
                    break;
            }
            await DeviceQuizRows.SaveProgressAsync(connection, transaction, marked, exists: stored is not null,
                cancellationToken).ConfigureAwait(false);
            await DeviceQuizRows.RecordStageChangeAsync(connection, transaction, stageBefore, marked, mode, now,
                cancellationToken).ConfigureAwait(false);
            changedIds.Add(wordId);
        }
        if (changedIds.Count == 0)
        {
            logger.LogInformation("Practice again asked for {Count} words, none of them Known; nothing written.", ids.Length);
            return VocabularyMarkResult.Refused("Vocabulary_PracticeAgainNotKnown");
        }
        // One change per word, queued under its progress, so a pull leaves the marked copy alone
        // until the mark is sent.
        foreach (var wordId in changedIds)
            await DeviceOutbox.EnqueueVocabularyMarkAsync(connection, transaction, owner, wordId, Mark(action), now,
                cancellationToken).ConfigureAwait(false);
        return new VocabularyMarkResult(changedIds.Count);
    }

    private static string Mark(VocabularyLearnerAction action) => action switch
    {
        VocabularyLearnerAction.MarkKnown => SyncVocabularyMarks.Known,
        VocabularyLearnerAction.PracticeAgain => SyncVocabularyMarks.PracticeAgain,
        _ => SyncVocabularyMarks.StartOver,
    };
}
