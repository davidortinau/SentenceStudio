using System.Globalization;

namespace SentenceStudio.Services.Progress;

/// <summary>The picked word's card.</summary>
/// <param name="State">"Known" or "Met, not known yet".</param>
/// <param name="Source">"Dramas and videos", or "Not sorted".</param>
/// <param name="Practiced">"Last practiced 5 months ago", or "Not practiced yet".</param>
/// <param name="Spoken">All of it, for a screen reader.</param>
public sealed record MountainCard(string Term, string Meaning, string State, string Source, string Practiced, string Spoken);

/// <summary>What the mountain says, the same on every client. Built with a client's own lookup of a text key.</summary>
public sealed class MountainText(Func<string, string> text, CultureInfo? culture = null)
{
    private readonly CultureInfo _culture = culture ?? CultureInfo.CurrentCulture;

    public string Title => text("Mountain_Title");
    public string BySource => text("Mountain_BySource");
    public string ByPractice => text("Mountain_ByPractice");
    public string SeeList => text("Mountain_SeeList");
    public string NotKnown => text("Mountain_NotKnown");
    public string PracticeIt => text("Mountain_PracticeIt");
    public string OpenWord => text("Mountain_OpenWord");
    public string PreviousWord => text("Mountain_PreviousWord");
    public string NextWord => text("Mountain_NextWord");

    /// <summary>The mountain's name for a screen reader: "Your mountain. 1,284 words met, 376 known."</summary>
    public string Summary(Mountain mountain) => Counted("Mountain_Summary", "Mountain_SummaryOne", mountain.Met, mountain.Known);

    /// <summary>A source's name on its button: "Dramas and videos", "Not sorted".</summary>
    public string Name(string? source) => text(WordSources.TextKey(source));

    /// <summary>A source's button for a screen reader: "Dramas and videos. 430 words met, 120 known."</summary>
    public string Spoken(MountainSource source) =>
        $"{Name(source.Source)}. {Counted("Mountain_Counts", "Mountain_CountsOne", source.Met, source.Known)}";

    /// <summary>The large number over the mountain, and what stands under it: "1,284", "words met".</summary>
    public (string Number, string Label) Met(int words) =>
        (words.ToString("N0", _culture), text(words == 1 ? "Mountain_WordsMetOne" : "Mountain_WordsMet"));

    /// <summary>"1,284 met".</summary>
    public string MetCount(int words) => Format("Study_Met", words);

    /// <summary>"376 known".</summary>
    public string Known(int words) => Format("Study_Known", words);

    /// <summary>The legend: an open ring is met, a filled dot is known.</summary>
    public (string Met, string Known) Legend => (text("Mountain_Met"), text("Mountain_StateKnown"));

    public string Hint => text("Mountain_Hint");
    public string PracticeExplained => text("Mountain_PracticeExplained");
    public string NotKnownCount(int words) => Format("Mountain_NotKnownCount", words);

    public string Sort => text("Mountain_Sort");
    public string SortHint => text("Mountain_SortHint");
    public string SortDone => text("Mountain_SortDone");
    public string PutInResource => text("Mountain_PutInResource");

    /// <summary>"12 words are in no resource."</summary>
    public string WithoutResource(int words) => Format(words == 1 ? "Mountain_NoResourceOne" : "Mountain_NoResource", words);

    /// <summary>"12 words are in Night Ferry now."</summary>
    public string PutDone(int words, string resource) =>
        string.Format(_culture, text(words == 1 ? "Mountain_PutDoneOne" : "Mountain_PutDone"), words.ToString("N0", _culture), resource);

    /// <summary>"Bring 10 old ones back up", with how many there are.</summary>
    public string BringBack(int count) => Format(count == 1 ? "Mountain_BringBackOne" : "Mountain_BringBack", count);

    /// <param name="today">The learner's local day.</param>
    /// <param name="local">A stored UTC time as the learner's local time.</param>
    public MountainCard Card(MountainWord word, DateOnly today, Func<DateTime, DateTime> local)
    {
        var state = text(word.IsKnown ? "Mountain_StateKnown" : "Mountain_StateMet");
        var source = Name(word.Source);
        var practiced = !word.IsPracticed ? text("Mountain_NotPracticed")
            : word.LastPracticedAt is { } at ? Ago(today.DayNumber - DateOnly.FromDateTime(local(at)).DayNumber)
            : text("Mountain_PracticedBefore");
        var name = word.Meaning.Length == 0 ? word.Term : $"{word.Term}, {word.Meaning}";
        return new(word.Term, word.Meaning, state, source, practiced, $"{name}. {state}. {source}. {practiced}.");
    }

    // The steps are chosen so that a number in the text is never one.
    private string Ago(int days) => days switch
    {
        <= 0 => text("Mountain_PracticedToday"),
        1 => text("Mountain_PracticedYesterday"),
        < 14 => Format("Mountain_PracticedDays", days),
        < 61 => Format("Mountain_PracticedWeeks", days / 7),
        < 730 => Format("Mountain_PracticedMonths", Math.Min(23, (int)(days / 30.4))),
        _ => Format("Mountain_PracticedYears", days / 365),
    };

    private string Counted(string many, string one, int met, int known) =>
        string.Format(_culture, text(met == 1 ? one : many), met.ToString("N0", _culture), known.ToString("N0", _culture));

    private string Format(string key, int number) => string.Format(_culture, text(key), number.ToString("N0", _culture));
}
