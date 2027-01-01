using SentenceStudio.Services.Progress;

namespace SentenceStudio.Data.Stores;

/// <summary>The mountain over time.</summary>
public interface IMountainHistoryStore
{
    /// <summary>
    /// The same words as <see cref="IMountainWordStore"/>, each with its dates and every change of its stage.
    /// Changes of a word the learner no longer has (deleted, or merged into another) are left out. Empty,
    /// logged, without a learner or for another one.
    /// </summary>
    Task<MountainHistory> GetMountainHistoryAsync(string userProfileId, CancellationToken cancellationToken = default);
}
