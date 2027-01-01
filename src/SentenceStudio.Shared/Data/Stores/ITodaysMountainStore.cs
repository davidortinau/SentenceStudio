using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Data.Stores;

/// <summary>The words of today's mountain on Study.</summary>
public interface ITodaysMountainStore
{
    /// <summary>
    /// The met words of <paramref name="set"/> and what their day needs, in the language the learner studies.
    /// Nothing, without a read, for an empty set; nothing, logged, without a learner or for another one.
    /// </summary>
    Task<TodaysWords> GetTodaysWordsAsync(string userProfileId, TodaysSet set, IPlanDateContext date,
        CancellationToken cancellationToken = default);
}
