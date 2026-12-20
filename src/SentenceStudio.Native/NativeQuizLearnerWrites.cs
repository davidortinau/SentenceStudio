using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// The quiz's learner writes outside an answer: the show-text-with-photo choice and Mark Known,
/// and the word's progress read again after a mark.
/// </summary>
public interface INativeQuizLearnerWrites
{
    Task<bool> SaveShowTextWithPhotoAsync(string owner, bool showText);

    Task<VocabularyMarkResult> MarkKnownAsync(string wordId, string owner, CancellationToken cancellationToken);

    Task<VocabularyProgress?> GetProgressAsync(string wordId, string owner);
}

/// <summary>Through the EF repositories.</summary>
public sealed class EfNativeQuizLearnerWrites(UserProfileRepository profiles, VocabularyProgressRepository progress)
    : INativeQuizLearnerWrites
{
    public Task<bool> SaveShowTextWithPhotoAsync(string owner, bool showText) =>
        profiles.SaveVocabQuizShowTextWithPhotoAsync(owner, showText);

    public Task<VocabularyMarkResult> MarkKnownAsync(string wordId, string owner, CancellationToken cancellationToken) =>
        progress.ApplyLearnerActionAsync([wordId], VocabularyLearnerAction.MarkKnown, owner, cancellationToken);

    public Task<VocabularyProgress?> GetProgressAsync(string wordId, string owner) =>
        progress.GetByWordIdAndUserIdAsync(wordId, owner);
}
