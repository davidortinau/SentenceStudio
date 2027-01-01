using System.Globalization;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Services.Progress;

/// <summary>
/// Whose words today's mountain on Study shows: words by their IDs, or all the words of some resources.
/// Neither is nothing to show.
/// </summary>
public sealed record TodaysSet(IReadOnlyList<string> WordIds, IReadOnlyList<string> ResourceIds)
{
    public static TodaysSet None { get; } = new([], []);

    public bool IsEmpty => WordIds.Count == 0 && ResourceIds.Count == 0;

    /// <summary>
    /// Guided, and Quick pass: the plan's focus words and today's Daily Review words, else the words of the
    /// plan's resources. Nothing while there is no plan: loading, failed or missing.
    /// </summary>
    /// <param name="hasPlan">Today's plan is loaded.</param>
    /// <param name="focusWordIds">The focus words of every step, the completed ones too.</param>
    public static TodaysSet Guided(bool hasPlan, IEnumerable<string> focusWordIds, DailyReviewDay? review,
        IEnumerable<string> planResourceIds)
    {
        if (!hasPlan)
            return None;
        var words = Clean(focusWordIds.Concat(ReviewWords(review)));
        return words.Count > 0 ? new(words, []) : new([], Clean(planResourceIds));
    }

    /// <summary>Self study: the words of what is chosen. Nothing chosen is nothing to show.</summary>
    public static TodaysSet SelfStudy(IEnumerable<string> chosenResourceIds) => new([], Clean(chosenResourceIds));

    /// <summary>
    /// The words of today's Daily Review: those coming back, the one the day was planned with, the chosen one
    /// and the ones added. Not the other candidates, nor the words its wrong choices come from.
    /// </summary>
    public static IEnumerable<string> ReviewWords(DailyReviewDay? review)
    {
        if (review is null)
            return [];
        string?[] picks = [review.PlannedWordId, review.Session is { } session ? session.PickWordId
            : review.PlannedWordId is null && review.Material.HasPlannedPick ? review.Material.Candidates[0].WordId : null];
        return review.Material.Returning.Select(word => word.WordId).Concat(picks.OfType<string>())
            .Concat(review.Session?.AddedWordIds ?? []);
    }

    private static List<string> Clean(IEnumerable<string> ids) =>
        ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
}

/// <summary>What a store reads for today's mountain.</summary>
/// <param name="Words">The met words of the set, as they are now.</param>
/// <param name="PracticedBefore">
/// For a word practiced today, when it was last practiced before the day began, from its answers. One
/// without an entry was first practiced today.
/// </param>
/// <param name="BecameKnown">When a word became known today, from its stage changes, in that order.</param>
/// <param name="StartUtc">When the learner's day began.</param>
public sealed record TodaysWords(IReadOnlyList<MountainWord> Words, IReadOnlyDictionary<string, DateTime> PracticedBefore,
    IReadOnlyList<(string WordId, DateTime At)> BecameKnown, DateTime StartUtc)
{
    public static TodaysWords None { get; } = new([], new Dictionary<string, DateTime>(), [], default);

    /// <summary>Puts together what a store read: the answers to the words practiced today, and the changes to known.</summary>
    public static TodaysWords From(IReadOnlyList<MountainWord> words, IEnumerable<(string WordId, DateTime At)> answers,
        IEnumerable<(string WordId, DateTime At)> toKnown, DateTime startUtc)
    {
        var before = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var (word, at) in answers)
            if (MountainWords.Usable(at) is { } usable && usable < startUtc && (!before.TryGetValue(word, out var last) || usable > last))
                before[word] = usable;
        var own = words.Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
        return new(words, before, toKnown.Where(change => own.Contains(change.WordId)).Select(change => (change.WordId, At: MountainWords.Usable(change.At) ?? default))
            .Where(change => change.At >= startUtc).OrderBy(change => change.At).ThenBy(change => change.WordId, StringComparer.Ordinal).ToList(), startUtc);
    }

    private DateTime? PracticedAsTheDayBegan(MountainWord word) => word.LastPracticedAt is { } last && last < StartUtc ? last
        : PracticedBefore.TryGetValue(word.Id, out var before) ? before : null;

    /// <summary>
    /// The words a room of so many shows, the same all day: the ones practiced longest ago as the day began,
    /// then the ones never practiced. Practicing one today changes neither.
    /// </summary>
    internal IReadOnlyList<MountainWord> First(int count) => count >= Words.Count ? Words
        : Words.Select(word => (Word: word, Before: PracticedAsTheDayBegan(word)))
            .OrderBy(item => item.Before is null).ThenBy(item => item.Before).ThenBy(item => item.Word.Id, StringComparer.Ordinal)
            .Take(count).Select(item => item.Word).ToList();
}

/// <summary>
/// The words whose filling-in this device has shown today. Kept as one text under
/// <see cref="PreferenceKey"/>: a preference on a device, the browser's own storage on the web, where the
/// preferences are the server's. A text of another day reads as empty, so it clears itself.
/// </summary>
public sealed class MountainFilled
{
    private readonly DateOnly _day;
    private readonly HashSet<string> _words;

    private MountainFilled(DateOnly day, IEnumerable<string> words) => (_day, _words) = (day, words.ToHashSet(StringComparer.Ordinal));

    public static string PreferenceKey(string owner) => $"study.mountain.filled.{owner}";

    public static MountainFilled Read(string? stored, DateOnly today) => new(today,
        stored?.Split('|', 2) is [var day, var words] && day == Key(today) ? words.Split(',', StringSplitOptions.RemoveEmptyEntries) : []);

    public bool Has(string wordId) => _words.Contains(wordId);

    public MountainFilled With(IEnumerable<string> wordIds) => new(_day, _words.Concat(wordIds));

    public string ToStored() => $"{Key(_day)}|{string.Join(',', _words.Order(StringComparer.Ordinal))}";

    private static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>
/// The small mountain of today's words on Study. Every word of the set is in it while the dots stay
/// <see cref="SmallestSpacing"/> apart; past that it is the same part of them all day.
/// </summary>
public sealed class TodaysMountain
{
    public const double SmallestSpacing = 5;
    public const double LargestSpacing = 38;

    private readonly IReadOnlyList<MountainWord> _shown;

    private TodaysMountain(TodaysWords today, IReadOnlyList<MountainWord> shown, MountainLayout layout, MountainFilled? filled)
    {
        _shown = shown;
        Layout = layout;
        Mountain = Mountain.InPlace(shown);
        Met = today.Words.Count;
        Known = today.Words.Count(word => word.IsKnown);
        var known = shown.Where(word => word.IsKnown).Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
        Filling = today.BecameKnown.Select(change => change.WordId).Distinct(StringComparer.Ordinal)
            .Where(id => known.Contains(id) && filled?.Has(id) != true).ToList();
        Light = MountainLight.These(today.Words.Select(word => word.Id));
    }

    /// <summary>The mountain for a room; null when there are no words or no room, and then nothing is drawn.</summary>
    public static TodaysMountain? For(TodaysWords today, double width, double height, MountainFilled? filled)
    {
        var count = MountainLayout.Fitting(today.Words.Count, width, height, SmallestSpacing);
        return count == 0 ? null : new(today, today.First(count), MountainLayout.For(count, width, height, LargestSpacing), filled);
    }

    /// <summary>The words as they are now.</summary>
    public Mountain Mountain { get; }
    public MountainLayout Layout { get; }

    /// <summary>All of today's words, shown or not.</summary>
    public int Met { get; }
    public int Known { get; }

    /// <summary>Not every word has a dot: say "120 of 640" under it.</summary>
    public bool IsPart => Mountain.Met < Met;

    /// <summary>
    /// The words that became known today and that this device has not shown yet, in the order they did. They
    /// fill in one after another (<see cref="At"/>), once: then keep <c>filled.With(Filling)</c>.
    /// </summary>
    public IReadOnlyList<string> Filling { get; }

    /// <summary>What the Library lights when the mountain is opened: every one of today's words.</summary>
    public MountainLight Light { get; }

    /// <summary>The mountain with only the first so many of <see cref="Filling"/> filled in yet.</summary>
    public Mountain At(int filled)
    {
        var open = Filling.Skip(filled).ToHashSet(StringComparer.Ordinal);
        return open.Count == 0 ? Mountain
            : Mountain.InPlace(_shown.Select(word => open.Contains(word.Id) ? word with { IsKnown = false } : word).ToList());
    }
}
