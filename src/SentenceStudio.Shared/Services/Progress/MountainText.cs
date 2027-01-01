using System.Globalization;

namespace SentenceStudio.Services.Progress;

/// <summary>The picked word's card.</summary>
/// <param name="State">"Known" or "Met, not known yet".</param>
/// <param name="Source">"Dramas and videos", or "Not sorted".</param>
/// <param name="Practiced">"Last practiced 5 months ago", or "Not practiced yet".</param>
/// <param name="Spoken">All of it, for a screen reader.</param>
public sealed record MountainCard(string Term, string Meaning, string State, string Source, string Practiced, string Spoken);

/// <summary>What stands under the mountain in a week: "Week 34", "22 new words, 4 became known."</summary>
public sealed record MountainCaption(string Title, string Detail);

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

    /// <summary>"12 words are in Night Ferry now."; with words left out also "2 words could not be put in."</summary>
    public string PutDone(int words, string resource, int skipped = 0) =>
        string.Format(_culture, text(words == 1 ? "Mountain_PutDoneOne" : "Mountain_PutDone"), words.ToString("N0", _culture), resource)
        + (skipped == 0 ? string.Empty : " " + Format(skipped == 1 ? "Mountain_PutSkippedOne" : "Mountain_PutSkipped", skipped));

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

    // ---- Today's mountain

    /// <summary>"Today's words, 12 met, 8 practiced today, 1 known. Open your mountain."; without the
    /// second when none was, with "120 of 640" in it when not every word is shown.</summary>
    public string SpokenToday(TodaysMountain today)
    {
        var (met, known, practiced, shown) = (Number(today.Met), Number(today.Known), Number(today.PracticedToday), Number(today.Mountain.Met));
        return (today.IsPart, today.PracticedToday > 0) switch
        {
            (false, false) => string.Format(_culture, text("Mountain_TodaySpoken"), met, known),
            (false, true) => string.Format(_culture, text("Mountain_TodayPracticedSpoken"), met, practiced, known),
            (true, false) => string.Format(_culture, text("Mountain_TodayPartSpoken"), met, known, shown),
            _ => string.Format(_culture, text("Mountain_TodayPartPracticedSpoken"), met, known, shown, practiced),
        };
    }

    /// <summary>"120 of 640", under the mountain; null when every word is shown.</summary>
    public string? Part(TodaysMountain today) => today.IsPart
        ? string.Format(_culture, text("Mountain_TodayPart"), Number(today.Mountain.Met), Number(today.Met)) : null;

    /// <summary>What is lit in the Library after a tap on today's mountain: "Today's words. 12 words met, 8 practiced today, 3 known."</summary>
    public string TodayLit(Mountain mountain, MountainLight light)
    {
        var (met, known) = mountain.Count(light);
        var practiced = mountain.PracticedToday(light);
        return $"{text("Mountain_TodaysWords")}. " + (practiced == 0 ? Counted("Mountain_Counts", "Mountain_CountsOne", met, known)
            : string.Format(_culture, text(met == 1 ? "Mountain_CountsPracticedOne" : "Mountain_CountsPracticed"), Number(met), Number(known), Number(practiced)));
    }

    public string ShowAll => text("Mountain_ShowAll");

    // ---- Over time

    public string OverTime => text("Mountain_OverTime");
    public string Play => text("Mountain_Play");
    public string Pause => text("Mountain_Pause");
    public string PreviousMoment => text("Mountain_PreviousMoment");
    public string NextMoment => text("Mountain_NextMoment");

    /// <summary>"June 2026"; short, where the mountain leaves little room beside it, "Jun 2026".</summary>
    public string Month(MountainTimeline timeline, int week, bool isShort = false) => timeline.Weeks[week].Start.ToString(
        isShort ? _culture.DateTimeFormat.YearMonthPattern.Replace("MMMM", "MMM", StringComparison.Ordinal) : "Y", _culture);

    /// <summary>A date under the graph: "Jun 2026", or "Jun" in a history of about a year.</summary>
    public string GraphDate(MountainTimeline timeline, int week) => week == timeline.Last ? text("Mountain_Today")
        : timeline.Last > MountainGraph.LongHistory ? Month(timeline, week, isShort: true) : timeline.Weeks[week].Start.ToString("MMM", _culture);

    /// <summary>"Speed 2".</summary>
    public string Speed(int speed) => string.Format(_culture, text("Mountain_Speed"), Number(speed));

    /// <summary>In the place of the mountain over time while it is not offered: from when it can be watched.</summary>
    /// <param name="from"><see cref="MountainTimeline.OfferedFrom"/>.</param>
    public string OverTimeLater(DateOnly? from, DateOnly today) => from is { } day && day > today
        ? string.Format(_culture, text("Mountain_TimeFrom"), day.ToString("M", _culture)) : text("Mountain_TimeNext");

    public string OverTimeFailed => text("Mountain_TimeFailed");

    /// <summary>The slider's value for a screen reader: "Week 34. 750 met, 118 known."</summary>
    public string SpokenWeek(MountainTimeline timeline, int week) => string.Format(_culture, text("Mountain_WeekSpoken"),
        Number(week + 1), Number(timeline.Weeks[week].Met), Number(timeline.Weeks[week].Known));

    public MountainCaption Caption(MountainTimeline timeline, int week)
    {
        if (timeline.MomentAt(week) is not { Events: [var main, ..] events })
            return new(week == timeline.Last ? text("Mountain_Today") : string.Format(_culture, text("Mountain_Week"), Number(week + 1)),
                InWeek(timeline.Weeks[week]));
        var detail = Detail(main, timeline.Weeks[week]);
        return new(Name(main), string.Join(' ', new[] { detail }.Concat(events.Skip(1).Select(other => Name(other) + "."))));
    }

    private string Name(MountainEvent happened) => happened.Kind switch
    {
        MountainEventKind.FirstWord => text("Mountain_FirstWord"),
        MountainEventKind.FirstOfSource => string.Format(_culture, text("Mountain_FirstOfSource"), Name(happened.Source)),
        MountainEventKind.ManyInOneDay => string.Format(_culture, text("Mountain_ManyInOneDay"), Number(happened.Count)),
        MountainEventKind.Thousand => string.Format(_culture, text("Mountain_Thousand"), Number(happened.Count)),
        // Nine weeks are two months; "a quiet month" before.
        _ => happened.Weeks < 9 ? text("Mountain_QuietMonth") : Format("Mountain_QuietMonths", (int)(happened.Weeks * 7 / 30.4)),
    };

    private string Detail(MountainEvent happened, MountainWeek week) => happened.Kind switch
    {
        MountainEventKind.FirstWord or MountainEventKind.FirstOfSource when happened.Word is { } word =>
            (word.Meaning.Length == 0 ? word.Term : $"{word.Term}, {word.Meaning}") + ".",
        MountainEventKind.ManyInOneDay => happened.Day.ToString("M", _culture) + ".",
        MountainEventKind.Quiet when happened.BecameKnown > 0 => string.Format(_culture, text("Mountain_QuietKnown"), Number(happened.BecameKnown)),
        MountainEventKind.Quiet => text(happened.NothingLost ? "Mountain_QuietNothingLost" : "Mountain_QuietNothingNew"),
        _ => InWeek(week),
    };

    private string InWeek(MountainWeek week)
    {
        var parts = new List<string>();
        if (week.New > 0)
            parts.Add(string.Format(_culture, text(week.New == 1 ? "Mountain_NewWordsOne" : "Mountain_NewWords"), Number(week.New)));
        if (week.BecameKnown > 0)
            parts.Add(string.Format(_culture, text("Mountain_BecameKnown"), Number(week.BecameKnown)));
        if (week.WentBack > 0)
            parts.Add(string.Format(_culture, text("Mountain_WentBack"), Number(week.WentBack)));
        return parts.Count == 0 ? text("Mountain_QuietWeek") : string.Join(", ", parts) + ".";
    }

    private string Number(int number) => number.ToString("N0", _culture);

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
