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

    /// <summary>The words answered today, right or wrong, in an activity or in Daily Review. A lookup is no answer.</summary>
    public IReadOnlySet<string> PracticedToday { get; init; } = new HashSet<string>();

    /// <summary>Puts together what a store read: the answers to the words practiced today, and the changes to known.</summary>
    /// <param name="reviewed">The words answered in today's Daily Review, which keeps answers of its own.</param>
    public static TodaysWords From(IReadOnlyList<MountainWord> words, IEnumerable<(string WordId, DateTime At)> answers,
        IEnumerable<(string WordId, DateTime At)> toKnown, DateTime startUtc, IEnumerable<string>? reviewed = null)
    {
        var before = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        var practiced = new HashSet<string>(reviewed ?? [], StringComparer.Ordinal);
        foreach (var (word, at) in answers)
            if (MountainWords.Usable(at) is not { } usable)
                continue;
            else if (usable >= startUtc)
                practiced.Add(word);
            else if ((!before.TryGetValue(word, out var last) || usable > last))
                before[word] = usable;
        var own = words.Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
        return new(words, before, toKnown.Where(change => own.Contains(change.WordId)).Select(change => (change.WordId, At: MountainWords.Usable(change.At) ?? default))
            .Where(change => change.At >= startUtc).OrderBy(change => change.At).ThenBy(change => change.WordId, StringComparer.Ordinal).ToList(), startUtc)
        {
            PracticedToday = practiced.Where(own.Contains).ToHashSet(StringComparer.Ordinal),
        };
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
/// The words whose filling-in, and whose mark of practice, this device has shown today. Kept as one text under
/// <see cref="PreferenceKey"/>: a preference on a device, the browser's own storage on the web, where the
/// preferences are the server's. A text of another day reads as empty, so it clears itself.
/// </summary>
public sealed class MountainFilled
{
    private readonly DateOnly _day;
    private readonly HashSet<string> _words;
    private readonly HashSet<string> _marked;

    private MountainFilled(DateOnly day, IEnumerable<string> words, IEnumerable<string> marked) =>
        (_day, _words, _marked) = (day, words.ToHashSet(StringComparer.Ordinal), marked.ToHashSet(StringComparer.Ordinal));

    public static string PreferenceKey(string owner) => $"study.mountain.filled.{owner}";

    // A text from before the marks has no third part.
    public static MountainFilled Read(string? stored, DateOnly today)
    {
        string[] Ids(string part) => part.Split(',', StringSplitOptions.RemoveEmptyEntries);
        return stored?.Split('|') is [var day, var words, .. var marked] && day == Key(today)
            ? new(today, Ids(words), marked is [var first, ..] ? Ids(first) : []) : new(today, [], []);
    }

    public bool Has(string wordId) => _words.Contains(wordId);

    /// <summary>Its mark of practice has been shown.</summary>
    public bool HasMark(string wordId) => _marked.Contains(wordId);

    /// <summary>With these words filled in too.</summary>
    public MountainFilled With(IEnumerable<string> wordIds) => new(_day, _words.Concat(wordIds), _marked);

    /// <summary>With everything a mountain shows once shown: its marks and its filling-in.</summary>
    public MountainFilled With(TodaysMountain mountain) => new(_day, _words.Concat(mountain.Filling), _marked.Concat(mountain.Marking));

    public string ToStored()
    {
        static string Text(HashSet<string> ids) => string.Join(',', ids.Order(StringComparer.Ordinal));
        return $"{Key(_day)}|{Text(_words)}" + (_marked.Count == 0 ? string.Empty : $"|{Text(_marked)}");
    }

    private static string Key(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>One of the marks and dots that come in on today's mountain: a circle that grows at the word's place, over what is there.</summary>
/// <param name="Word">Its index on the mountain.</param>
/// <param name="IsKnown">The word fills in; otherwise it gets its mark.</param>
/// <param name="Line">A ring's line width; 0 is a filled dot.</param>
public sealed record MountainStep(int Word, string? Source, bool IsKnown, double X, double Y, double Radius, double Line);

/// <summary>
/// The small mountain of today's words on Study. Every word of the set is in it while the dots stay
/// <see cref="SmallestSpacing"/> apart; past that it is the same part of them all day.
/// </summary>
public sealed class TodaysMountain
{
    public const double SmallestSpacing = 5;
    public const double LargestSpacing = 38;

    private readonly IReadOnlyList<MountainWord> _shown;
    private readonly Func<string, bool> _hadMark;

    private TodaysMountain(TodaysWords today, IReadOnlyList<MountainWord> shown, MountainLayout layout, MountainFilled? filled)
    {
        _shown = shown = [.. shown.Select(word => word with { IsPracticedToday = today.PracticedToday.Contains(word.Id) })];
        _hadMark = id => filled?.HasMark(id) == true;
        Layout = layout;
        Mountain = Mountain.OfToday(shown);
        Met = today.Words.Count;
        Known = today.Words.Count(word => word.IsKnown);
        PracticedToday = today.Words.Count(word => today.PracticedToday.Contains(word.Id));
        var known = shown.Where(word => word.IsKnown).Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
        Filling = today.BecameKnown.Select(change => change.WordId).Distinct(StringComparer.Ordinal)
            .Where(id => known.Contains(id) && filled?.Has(id) != true).ToList();
        Marking = shown.Where(word => word is { IsPracticedToday: true, IsKnown: false } && !_hadMark(word.Id))
            .OrderBy(word => word.LastPracticedAt ?? DateTime.MaxValue).ThenBy(word => word.Id, StringComparer.Ordinal).Select(word => word.Id).ToList();
        Light = MountainLight.These(today.Words.Select(word => word.Id), today.PracticedToday);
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

    /// <summary>Answered today, right or wrong; the known ones too.</summary>
    public int PracticedToday { get; }

    /// <summary>Not every word has a dot: say "120 of 640" under it.</summary>
    public bool IsPart => Mountain.Met < Met;

    /// <summary>
    /// The words that became known today and that this device has not shown yet, in the order they did. They
    /// fill in one after another, once: then keep <c>filled.With(mountain)</c>.
    /// </summary>
    public IReadOnlyList<string> Filling { get; }

    /// <summary>
    /// The words practiced today, not known, whose mark this device has not shown yet, in the order they were
    /// practiced. They get it one after another, once, before <see cref="Filling"/>.
    /// </summary>
    public IReadOnlyList<string> Marking { get; }

    /// <summary>
    /// What comes in, one after another: <see cref="Marking"/>, then <see cref="Filling"/>. Drawn over
    /// <c>At(0, 0)</c>, each growing to its radius (<see cref="MountainFillPace"/> for so many).
    /// </summary>
    public IReadOnlyList<MountainStep> Steps(bool dark)
    {
        var (radius, line) = MountainDrawing.MarkIn(Layout, dark);
        MountainStep Of(string id, bool known)
        {
            var at = Mountain.IndexOf(id);
            return new(at, Mountain.Words[at].Source, known, Layout.Points[at].X, Layout.Points[at].Y, known ? Layout.Radius : radius, known ? 0 : line);
        }
        return [.. Marking.Select(id => Of(id, false)), .. Filling.Select(id => Of(id, true))];
    }

    /// <summary>What the Library lights when the mountain is opened: every one of today's words.</summary>
    public MountainLight Light { get; }

    /// <summary>The mountain with every mark and only the first so many of <see cref="Filling"/> filled in yet.</summary>
    public Mountain At(int filled) => At(Marking.Count, filled);

    /// <summary>The mountain with only the first so many of <see cref="Marking"/> marked and of <see cref="Filling"/> filled in yet.</summary>
    public Mountain At(int marked, int filled)
    {
        var open = Filling.Skip(filled).ToHashSet(StringComparer.Ordinal);
        var bare = Marking.Skip(marked).ToHashSet(StringComparer.Ordinal);
        return open.Count + bare.Count == 0 ? Mountain
            : Mountain.OfToday([.. _shown.Select(word => open.Contains(word.Id) ? word with { IsKnown = false, IsPracticedToday = _hadMark(word.Id) }
                : bare.Contains(word.Id) ? word with { IsPracticedToday = false } : word)]);
    }
}
