using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Data.Stores;

/// <summary>
/// Daily Review's reads and writes. The web and the API have the EF version; a device answers in
/// plain SQL on the owner's database and queues what it writes for sync. Both hand the rows they
/// read to <see cref="DailyReviewFacts.Compose"/>, so the choice of words is one rule. An absent
/// owner reads nothing and writes nothing.
/// </summary>
public interface IDailyReviewStore
{
    /// <summary>The learner's Daily Review today in their target language; null with no owner, profile or language.</summary>
    Task<DailyReviewDay?> ReadDayAsync(string owner, IPlanDateContext date, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves everything in <paramref name="save"/> in one transaction. False when
    /// <paramref name="owner"/> is not the session's learner or is absent.
    /// </summary>
    Task<bool> SaveAsync(string owner, DailyReviewSave save, DateTime nowUtc, CancellationToken cancellationToken = default);
}
