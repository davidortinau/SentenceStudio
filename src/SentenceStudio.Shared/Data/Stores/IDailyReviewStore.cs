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
    /// The learner's Known words that end in 다, for naming one that changes as today's word did. Read when
    /// a session is finished, not with the day: Study reads the day each time it opens.
    /// </summary>
    Task<IReadOnlyList<DailyReviewWordFacts>> ReadKnownVerbsAsync(string owner, string language, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DailyReviewWordFacts>>([]);

    /// <summary>
    /// A word met in several of the learner's texts and not yet used in a sentence, with those sentences
    /// (<see cref="DailyReviewAgainRules"/>). Reads through texts, so a session looks for it beside its start.
    /// </summary>
    Task<DailyReviewAgain?> ReadAgainAsync(string owner, string language, DateOnly day, CancellationToken cancellationToken = default) =>
        Task.FromResult<DailyReviewAgain?>(null);

    /// <summary>
    /// Saves everything in <paramref name="save"/> in one transaction. False when
    /// <paramref name="owner"/> is not the session's learner or is absent.
    /// </summary>
    Task<bool> SaveAsync(string owner, DailyReviewSave save, DateTime nowUtc, CancellationToken cancellationToken = default);
}
