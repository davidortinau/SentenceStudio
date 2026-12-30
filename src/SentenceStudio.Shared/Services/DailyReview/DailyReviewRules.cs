using SentenceStudio.Data;
using System.Collections.Immutable;
using System.Globalization;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.DailyReview;

/// <summary>A word's misses on one day: how many, and the last.</summary>
public sealed record DailyReviewMiss(string WordId, int Count, DateTime LastAt);

/// <summary>
/// The rules of Daily Review that need no database or screen (docs/daily-review-plan.md, section
/// 4), the same on every client. Days are the learner's local days.
/// </summary>
public static class DailyReviewRules
{
    /// <summary>Whether a language has written form rules, which the form steps and Conjugation are made of.</summary>
    public static bool HasForms(string? language) => TargetLanguageScope.Matches(language, "Korean");

    /// <summary>The planned pick and the two words that can be swapped in or added.</summary>
    public const int CandidateCount = 3;

    /// <summary>With more words than this coming back there is no planned pick.</summary>
    public const int MostReturningWithPick = 5;

    public const int QuickPassWords = 3;
    public const int MinutesPerReturning = 2;
    public const int MinutesPerPick = 5;
    public const int MinutesForMix = 2;

    /// <summary>Logged sessions needed before the learner's own times scale the estimate.</summary>
    public const int SessionsBeforeScaling = 5;

    /// <summary>Days from each planned visit to the next; after the last one the word is done.</summary>
    private static readonly int[] GapsAfterVisit = [3, 7];

    public static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly? ParseDay(string? key) =>
        DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : null;

    /// <summary>
    /// Most misses first, then the latest miss, then word ID, so every device agrees.
    /// </summary>
    public static ImmutableArray<DailyReviewMiss> Rank(IEnumerable<(string WordId, DateTime At)> misses) =>
    [
        .. misses.GroupBy(miss => miss.WordId, StringComparer.Ordinal)
            .Select(word => new DailyReviewMiss(word.Key, word.Count(), word.Max(miss => miss.At)))
            .OrderByDescending(word => word.Count)
            .ThenByDescending(word => word.LastAt)
            .ThenBy(word => word.WordId, StringComparer.Ordinal),
    ];

    public static bool HasPlannedPick(int returning, int candidates) =>
        candidates > 0 && returning <= MostReturningWithPick;

    /// <summary>A new pick, due back tomorrow.</summary>
    public static DailyReviewWord Pick(string owner, string wordId, string language, DateOnly sourceDay,
        DateOnly today, DateTime nowUtc) => new()
    {
        Id = SyncIds.DailyReviewWord(owner, wordId, DayKey(today)),
        UserProfileId = owner,
        VocabularyWordId = wordId,
        Language = language,
        SourceDay = DayKey(sourceDay),
        PickedOn = DayKey(today),
        NextVisitOn = DayKey(today.AddDays(1)),
        CreatedAt = nowUtc,
        UpdatedAt = nowUtc,
    };

    /// <summary>
    /// Settles a visit made on <paramref name="today"/>, however late it was: gaps count from the
    /// day it was done. A miss brings the word back tomorrow for the missed steps only and does
    /// not use up a planned visit; answering those right does.
    /// </summary>
    public static void SettleVisit(DailyReviewWord word, DateOnly today, IReadOnlyCollection<DailyReviewStepKind> missed,
        DateTime nowUtc)
    {
        word.UpdatedAt = nowUtc;
        if (missed.Count > 0)
        {
            word.MissedStep = string.Join(',', missed.Distinct().Order().Select(step => step.ToString()));
            word.NextVisitOn = DayKey(today.AddDays(1));
            return;
        }
        word.MissedStep = null;
        word.VisitsDone++;
        if (word.VisitsDone > GapsAfterVisit.Length)
            word.CompletedAt = nowUtc;
        else
            word.NextVisitOn = DayKey(today.AddDays(GapsAfterVisit[word.VisitsDone - 1]));
    }

    public static ImmutableArray<DailyReviewStepKind> MissedSteps(string? stored) =>
        [.. (stored ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => Enum.TryParse<DailyReviewStepKind>(name, out var step) && Enum.GetName(step) == name ? step : (DailyReviewStepKind?)null)
            .OfType<DailyReviewStepKind>()];

    /// <summary>
    /// Whether a row is waiting on <paramref name="today"/>: not done, and due today or earlier.
    /// </summary>
    public static bool IsDue(DailyReviewWord word, DateOnly today) =>
        word.CompletedAt is null && string.CompareOrdinal(word.NextVisitOn, DayKey(today)) <= 0;

    /// <summary>
    /// One row per word when a merge left two: the one with fewer visits done, so nothing is
    /// skipped. The others are finished when this one is settled.
    /// </summary>
    public static ImmutableArray<DailyReviewWord> OnePerWord(IEnumerable<DailyReviewWord> rows) =>
    [
        .. rows.GroupBy(row => row.VocabularyWordId, StringComparer.Ordinal)
            .Select(word => word.OrderBy(row => row.VisitsDone).ThenBy(row => row.NextVisitOn, StringComparer.Ordinal)
                .ThenBy(row => row.Id, StringComparer.Ordinal).First())
            .OrderBy(row => row.NextVisitOn, StringComparer.Ordinal).ThenBy(row => row.Id, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The minutes a session is planned at. <paramref name="logged"/> are the learner's finished
    /// sessions, as minutes spent and the unscaled minutes for their words (<see cref="BaseMinutes"/>;
    /// against a scaled plan the ratio would drift back to one). Five or more scale the estimate,
    /// within half and double.
    /// </summary>
    public static int EstimateMinutes(int returning, bool pick, IReadOnlyCollection<(int Spent, int Base)>? logged = null)
    {
        if (returning == 0 && !pick)
            return 0;
        double minutes = BaseMinutes(returning, pick ? 1 : 0);
        if (logged is { Count: >= SessionsBeforeScaling } && logged.Sum(row => row.Base) is > 0 and var expected)
            minutes *= Math.Clamp((double)logged.Sum(row => row.Spent) / expected, 0.5, 2);
        return Math.Max(1, (int)Math.Round(minutes, MidpointRounding.AwayFromZero));
    }

    /// <summary>Two minutes a returning word, five a new one, two for the mix.</summary>
    public static int BaseMinutes(int returning, int worked) =>
        returning * MinutesPerReturning + worked * MinutesPerPick + MinutesForMix;
}
