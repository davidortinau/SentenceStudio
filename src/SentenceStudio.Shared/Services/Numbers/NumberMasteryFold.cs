using SentenceStudio.Services.Spaced;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Services.Numbers;

/// <summary>
/// How one Number Drill answer moves the learner's mastery of its bucket: the counts, the mean
/// answer time and the SM-2 schedule. One rule for every place an answer is scored (the drill on a
/// device or the web, and the server folding an answer a device synced).
/// </summary>
public static class NumberMasteryFold
{
    /// <summary>
    /// SM-2 quality from correctness and answer time. Thresholds from automaticity research
    /// (Segalowitz): 5 fluent, 4 acceptable, 3 slow but correct; every wrong answer is 1.
    /// </summary>
    public static int Sm2Quality(bool isCorrect, int latencyMs)
    {
        if (!isCorrect)
            return 1;
        return latencyMs switch
        {
            <= 8000 => 5,
            <= 15000 => 4,
            _ => 3,
        };
    }

    /// <summary>
    /// The learner's first mastery row for a bucket, under the ID every client builds for it
    /// (<see cref="NumberSyncIdentity.MasteryId"/>), so practice from every device lands in one row.
    /// </summary>
    public static NumberMasteryProgress NewProgress(string userProfileId, string languageCode, string contextCode,
        string? counterId, NumberSystem system, string bucket, DateTime dueDate) => new()
    {
        Id = NumberSyncIdentity.MasteryId(userProfileId, languageCode, contextCode, counterId, system, bucket),
        UserProfileId = userProfileId,
        LanguageCode = languageCode,
        ContextCode = contextCode,
        CounterId = counterId,
        System = system,
        Bucket = bucket,
        CorrectCount = 0,
        TotalCount = 0,
        MedianLatencyMs = 0,
        EaseFactor = 2.5,
        Interval = 1,
        Repetitions = 0,
        DueDate = dueDate,
    };

    /// <summary>Adds one answer to <paramref name="progress"/>.</summary>
    public static void Apply(NumberMasteryProgress progress, bool isCorrect, int latencyMs, DateTime reviewedAt)
    {
        progress.TotalCount++;
        if (isCorrect)
            progress.CorrectCount++;

        // A running mean stored as "MedianLatencyMs" (phase 1 of the drill; a true median is later work).
        progress.MedianLatencyMs = progress.TotalCount == 1
            ? latencyMs
            : (progress.MedianLatencyMs * (progress.TotalCount - 1) + latencyMs) / progress.TotalCount;

        var schedule = Sm2Scheduler.Update(progress.EaseFactor, progress.Interval, progress.Repetitions,
            Sm2Quality(isCorrect, latencyMs));
        progress.EaseFactor = schedule.EaseFactor;
        progress.Interval = schedule.Interval;
        progress.Repetitions = schedule.Repetitions;
        progress.DueDate = schedule.DueDate;
        progress.LastReviewed = reviewedAt;
    }
}
