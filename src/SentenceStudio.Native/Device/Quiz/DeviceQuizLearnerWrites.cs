using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>
/// The quiz's learner writes on the device database, with the checks of the EF path
/// (<see cref="EfNativeQuizLearnerWrites"/>). The photo-text choice is a profile field
/// (<c>profile.update</c>); Mark Known is the learner's mark (<c>vocabulary.mark</c>), applied
/// here to the device's calculated copy of the word's progress until the server's arrives.
/// </summary>
public sealed class DeviceQuizLearnerWrites(
    DeviceDatabases databases,
    IVocabularyProgressStore progress,
    ILogger<DeviceQuizLearnerWrites> logger) : INativeQuizLearnerWrites
{
    public async Task<bool> SaveShowTextWithPhotoAsync(string owner, bool showText)
    {
        if (!IsOwner(owner, nameof(SaveShowTextWithPhotoAsync)))
            return false;
        var database = await databases.ForOwnerAsync(owner, CancellationToken.None).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var before = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"VocabQuizShowTextWithPhoto\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                reader => (bool?)reader.Bool("VocabQuizShowTextWithPhoto"), CancellationToken.None,
                ("@owner", owner)).ConfigureAwait(false);
            if (before is null)
            {
                logger.LogWarning("The quiz photo-text choice was not saved: the learner's profile is not on this device.");
                return false;
            }
            if (before == showText)
                return true;
            var now = DateTime.UtcNow;
            await connection.ExecuteAsync(transaction,
                "UPDATE \"UserProfile\" SET \"VocabQuizShowTextWithPhoto\" = @value WHERE \"Id\" = @owner",
                CancellationToken.None, ("@value", showText), ("@owner", owner)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueProfileUpdateAsync(connection, transaction, owner,
                [("VocabQuizShowTextWithPhoto", showText, before.Value)], now, CancellationToken.None)
                .ConfigureAwait(false);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// As <see cref="VocabularyProgressRepository.ApplyLearnerActionAsync(IReadOnlyCollection{string}, VocabularyLearnerAction, string, CancellationToken)"/>
    /// for one word: refused in Practice-led and for a word that is not the learner's.
    /// </summary>
    public async Task<VocabularyMarkResult> MarkKnownAsync(string wordId, string owner, CancellationToken cancellationToken)
    {
        if (!IsOwner(owner, nameof(MarkKnownAsync)) || string.IsNullOrWhiteSpace(wordId))
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        return await database.WriteAsync((connection, transaction) => Progress.DeviceLearnerMarks.ApplyAsync(
            connection, transaction, owner, [wordId], VocabularyLearnerAction.MarkKnown, logger, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<VocabularyProgress?> GetProgressAsync(string wordId, string owner) =>
        (await progress.GetByWordIdsForUserAsync([wordId], owner)).FirstOrDefault();

    private bool IsOwner(string owner, string operation)
    {
        if (!string.IsNullOrWhiteSpace(owner) && Guid.TryParse(owner, out _))
            return true;
        logger.LogWarning("{Operation} called without an active user: nothing was written.", operation);
        return false;
    }
}
