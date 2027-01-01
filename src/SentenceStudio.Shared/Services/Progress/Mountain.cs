namespace SentenceStudio.Services.Progress;

/// <summary>How many words one source gave, for its button. A null source is not sorted.</summary>
public sealed record MountainSource(string? Source, int Met, int Known);

/// <summary>
/// The words in the order of <see cref="MountainLayout"/>'s dots: from the bottom row up, left to right.
/// A word's index here is its dot's index there. The same words always stand in the same order.
/// </summary>
public sealed class Mountain
{
    private Mountain(List<MountainWord> words, IReadOnlyList<MountainSource> sources)
    {
        Words = words;
        Sources = sources;
        Known = sources.Sum(source => source.Known);
    }

    public IReadOnlyList<MountainWord> Words { get; }

    /// <summary>The sources that gave a word, from the bottom of the mountain up: the largest first, not sorted last.</summary>
    public IReadOnlyList<MountainSource> Sources { get; }

    /// <summary>Today's mountain: its rings leave room for the mark of a word practiced today.</summary>
    internal bool IsToday { get; private init; }

    public int Met => Words.Count;
    public int Known { get; }

    /// <summary>Each source in one band, the largest at the bottom; the known words together at the bottom of each.</summary>
    public static Mountain BySource(IReadOnlyCollection<MountainWord> words)
    {
        var sources = SourcesOf(words);
        var place = sources.Select((source, at) => (source.Source, at)).ToDictionary(item => item.Source ?? string.Empty, item => item.at);
        return new(words.OrderBy(word => place[word.Source ?? string.Empty]).ThenByDescending(word => word.IsKnown)
            .ThenBy(word => word.Id, StringComparer.Ordinal).ToList(), sources);
    }

    /// <summary>
    /// The word practiced last at the top; the ones never practiced at the bottom, the oldest lowest. A
    /// date nobody recorded counts as the earliest.
    /// </summary>
    public static Mountain ByPractice(IReadOnlyCollection<MountainWord> words) =>
        new(words.OrderBy(word => word.IsPracticed).ThenBy(word => (word.IsPracticed ? word.LastPracticedAt : word.AddedAt) ?? DateTime.MinValue)
            .ThenBy(word => word.Id, StringComparer.Ordinal).ToList(), SourcesOf(words));

    /// <summary>
    /// By source and then by word ID alone, so that no dot moves during a day: a word that becomes known
    /// fills in where it stands.
    /// </summary>
    public static Mountain InPlace(IReadOnlyCollection<MountainWord> words)
    {
        var sources = SourcesOf(words);
        var place = sources.Select((source, at) => (source.Source, at)).ToDictionary(item => item.Source ?? string.Empty, item => item.at);
        return new(words.OrderBy(word => place[word.Source ?? string.Empty]).ThenBy(word => word.Id, StringComparer.Ordinal).ToList(), sources);
    }

    /// <summary><see cref="InPlace"/>, where the words practiced today have their mark.</summary>
    internal static Mountain OfToday(IReadOnlyCollection<MountainWord> words)
    {
        var mountain = InPlace(words);
        return new([.. mountain.Words], mountain.Sources) { IsToday = true };
    }

    /// <summary>The words as they are given, for the timeline, which has an order of its own.</summary>
    internal static Mountain InOrder(List<MountainWord> words) => new(words, SourcesOf(words));

    private static List<MountainSource> SourcesOf(IReadOnlyCollection<MountainWord> words) =>
        words.GroupBy(word => word.Source ?? string.Empty, StringComparer.Ordinal)
            .Select(group => new MountainSource(group.Key.Length == 0 ? null : group.Key, group.Count(), group.Count(word => word.IsKnown)))
            .OrderBy(source => source.Source is null).ThenByDescending(source => source.Met)
            .ThenBy(source => WordSources.All.TakeWhile(kind => kind != source.Source).Count()).ToList();

    /// <summary>A word's index, or -1 when it is not on the mountain.</summary>
    public int IndexOf(string wordId)
    {
        for (var at = 0; at < Words.Count; at++)
            if (Words[at].Id == wordId)
                return at;
        return -1;
    }

    /// <summary>
    /// The next (1) or previous (-1) lit word in the order they are drawn, for the card's buttons, arrow
    /// keys and a screen reader. From none (-1) it is the first or the last one; at an end it stays.
    /// </summary>
    public int Step(int from, int by, MountainLight? light = null)
    {
        var lit = light ?? MountainLight.All;
        for (var at = from < 0 && by < 0 ? Words.Count - 1 : from + by; at >= 0 && at < Words.Count; at += by)
            if (lit.On(Words[at]))
                return at;
        return from;
    }

    /// <summary>The met and known words that are lit.</summary>
    public (int Met, int Known) Count(MountainLight light)
    {
        var (met, known) = (0, 0);
        foreach (var word in Words)
            if (light.On(word))
                (met, known) = (met + 1, known + (word.IsKnown ? 1 : 0));
        return (met, known);
    }

    /// <summary>The lit words practiced today, known or not.</summary>
    public int PracticedToday(MountainLight light) => Words.Count(word => light.On(word) && light.IsPracticedToday(word));
}

/// <summary>Which words are lit; the others are dimmed and stay where they are.</summary>
public sealed class MountainLight
{
    private readonly Func<MountainWord, bool> _on;

    private MountainLight(Func<MountainWord, bool> on) => _on = on;

    /// <summary>It names words, which can be a few among thousands and are then drawn larger.</summary>
    internal bool IsWords { get; private init; }

    /// <summary>Every word: nothing is chosen.</summary>
    public static MountainLight All { get; } = new(_ => true);

    public static MountainLight NotKnown { get; } = new(word => !word.IsKnown);

    /// <summary>The words of one source; null is not sorted.</summary>
    public static MountainLight Of(string? source) => new(word => word.Source == source);

    /// <summary>The words with these IDs: today's, when Study opens the Library.</summary>
    /// <param name="practicedToday">Those of them that were practiced today, which have a mark of their own.</param>
    public static MountainLight These(IEnumerable<string> wordIds, IEnumerable<string>? practicedToday = null)
    {
        var ids = wordIds.ToHashSet(StringComparer.Ordinal);
        return new(word => ids.Contains(word.Id)) { IsWords = true, _practiced = (practicedToday ?? []).Where(ids.Contains).ToHashSet(StringComparer.Ordinal) };
    }

    private HashSet<string>? _practiced;

    /// <summary>Some of its words were practiced today.</summary>
    internal bool MarksPractice => _practiced is { Count: > 0 };

    public bool IsPracticedToday(MountainWord word) => word.IsPracticedToday || _practiced?.Contains(word.Id) == true;

    public bool On(MountainWord word) => _on(word);
}
