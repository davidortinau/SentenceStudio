using SentenceStudio.Services.Progress;

namespace SentenceStudio.Data.Stores;

/// <summary>The words of the learner's mountain.</summary>
public interface IMountainWordStore
{
    /// <summary>
    /// Every word the learner has met in the language they study: the words Study's header, the Library and
    /// the Vocabulary list count. In no particular order (<see cref="Mountain"/> orders them). Empty, logged,
    /// without a learner or for another one than the signed-in one. Read once when the Library opens, and
    /// again after a sync or a session.
    /// </summary>
    Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(string userProfileId, CancellationToken cancellationToken = default);
}
