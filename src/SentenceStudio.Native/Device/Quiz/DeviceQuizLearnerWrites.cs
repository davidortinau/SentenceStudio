using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Quiz;

/// <summary>
/// The device data layer has no profile write or learner-mark change kind yet
/// (docs/nativeaot-phase0.md, open gaps): those two say so, and the quiz shows a save failure.
/// </summary>
public sealed class DeviceQuizLearnerWrites(IVocabularyProgressStore progress) : INativeQuizLearnerWrites
{
    public Task<bool> SaveShowTextWithPhotoAsync(string owner, bool showText) =>
        throw new NotSupportedException("Saving the quiz photo-text choice is not on the device data layer yet.");

    public Task<VocabularyMarkResult> MarkKnownAsync(string wordId, string owner, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Mark Known is not on the device data layer yet.");

    public async Task<VocabularyProgress?> GetProgressAsync(string wordId, string owner) =>
        (await progress.GetByWordIdsForUserAsync([wordId], owner)).FirstOrDefault();
}
