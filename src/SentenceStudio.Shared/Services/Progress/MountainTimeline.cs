using System.Globalization;
using System.Runtime.InteropServices;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Progress;

/// <summary>One week of the learner's history, as it was at its end.</summary>
/// <param name="Start">Its first day, in the learner's time zone.</param>
/// <param name="New">Words met this week.</param>
/// <param name="BecameKnown">Words that were not known at the end of the week before and are at the end of this one.</param>
/// <param name="WentBack">Words that were known and no longer are.</param>
public sealed record MountainWeek(DateOnly Start, int Met, int Known, int New, int BecameKnown, int WentBack)
{
    internal List<int> Changed { get; } = [];
}

public enum MountainEventKind { FirstWord, FirstOfSource, ManyInOneDay, Thousand, Quiet }

/// <summary>Something worth a pause. What its fields hold depends on the kind.</summary>
public sealed record MountainEvent(MountainEventKind Kind)
{
    /// <summary>The first word, of all or of <see cref="Source"/>.</summary>
    public MountainWord? Word { get; init; }
    public string? Source { get; init; }

    /// <summary>Words met that day, or the round number reached.</summary>
    public int Count { get; init; }
    public DateOnly Day { get; init; }

    /// <summary>A quiet time: how many weeks, the words that became known in it, and whether none is known to have gone back.</summary>
    public int Weeks { get; init; }
    public int BecameKnown { get; init; }
    public bool NothingLost { get; init; }
}

/// <summary>A week the playback stops at, and what happened in it, the most important first.</summary>
public sealed record MountainMoment(int Week, IReadOnlyList<MountainEvent> Events);

/// <summary>
/// The mountain over time, week by week from the learner's first day to today. Every word keeps one place, and
/// the words stand in the order they were met, so a week is always the first so many of them.
/// </summary>
public sealed class MountainTimeline
{
    public const int MostMoments = 8;

    private const int ManyInOneDay = 50;
    private const int WeeksApart = 4;
    private const int QuietWeeks = 4;

    private readonly Mountain _mountain;
    private readonly int[]?[] _turns;

    private MountainTimeline(List<MountainWord> words, int[]?[] turns, List<MountainWeek> weeks, IReadOnlyList<MountainMoment> moments)
    {
        _mountain = Mountain.InOrder(words);
        _turns = turns;
        Weeks = weeks;
        Moments = moments;
    }

    /// <summary>The weeks, oldest first; the last one is today's and has today's counts. Also the graph's two lines.</summary>
    public IReadOnlyList<MountainWeek> Weeks { get; }

    /// <summary>At most <see cref="MostMoments"/>, in the order of their weeks.</summary>
    public IReadOnlyList<MountainMoment> Moments { get; }

    /// <summary>The words in the order they were met, those without a date first.</summary>
    public IReadOnlyList<MountainWord> Words => _mountain.Words;

    public int Last => Weeks.Count - 1;

    public MountainMoment? MomentAt(int week) => Moments.FirstOrDefault(moment => moment.Week == week);

    /// <summary>The week of the next (1) or previous (-1) moment; the last or first week when there is none.</summary>
    public int ToMoment(int week, int by) => by > 0
        ? Moments.FirstOrDefault(moment => moment.Week > week)?.Week ?? Last
        : Moments.LastOrDefault(moment => moment.Week < week)?.Week ?? 0;

    /// <summary>The first day the mountain over time is offered when something changes from then on; null without any date.</summary>
    public static DateOnly? OfferedFrom(MountainHistory history, TimeZoneInfo zone) => history.Words.Min(past => past.MetAt) is { } first
        ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(first, DateTimeKind.Utc), zone)).AddDays(7) : null;

    /// <summary>
    /// The learner's history; null when it is not offered: its first and last change are less than seven
    /// days apart.
    /// </summary>
    /// <param name="zone">The learner's time zone: a day, and so a week, is theirs.</param>
    public static MountainTimeline? From(MountainHistory history, TimeZoneInfo zone, DateTime nowUtc)
    {
        DateOnly Day(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));
        var words = history.Words.OrderBy(past => past.MetAt is not null).ThenBy(past => past.MetAt)
            .ThenBy(past => past.Word.Id, StringComparer.Ordinal).ToList();
        var metOn = words.Select(past => past.MetAt is { } at ? Day(at) : (DateOnly?)null).ToList();
        var known = words.SelectMany(past => past.Changes.Count > 0
                ? past.Changes.Where(change => (change.From == VocabularyStage.Known) != (change.To == VocabularyStage.Known)).Select(change => change.At)
                : past.Word.IsKnown && past.KnownSince is { } at ? [at] : [])
            .Select(Day).ToList();
        var dated = metOn.OfType<DateOnly>().ToList();
        var all = dated.Concat(known).ToList();
        if (all.Count == 0 || all.Max().DayNumber - all.Min().DayNumber < 7)
            return null;

        var first = dated.Count > 0 ? dated.Min() : known.Min();
        var last = Math.Max(0, (Day(nowUtc).DayNumber - first.DayNumber) / 7);
        int WeekOf(DateOnly day) => Math.Clamp((day.DayNumber - first.DayNumber) / 7, 0, last);

        var tally = new (int New, int Became, int Back, int Known, bool AnyBack, List<int> Changed)[last + 1];
        for (var week = 0; week <= last; week++)
            tally[week].Changed = [];
        var metBy = new int[last + 1];
        var turns = new int[]?[words.Count];
        for (var at = 0; at < words.Count; at++)
        {
            var past = words[at];
            var met = metOn[at] is { } day ? WeekOf(day) : 0;
            metBy[met]++;
            if (metOn[at] is not null)
            {
                tally[met].New++;
                tally[met].Changed.Add(at);
            }
            foreach (var change in past.Changes)
                if (change.From == VocabularyStage.Known && change.To != VocabularyStage.Known)
                    tally[WeekOf(Day(change.At))].AnyBack = true;

            var replayed = Replay(past, met, last, moment => WeekOf(Day(moment)));
            // The last frame is today's rule, not the replay: a changed mode, a merge or an old version left no
            // change behind. What only the rule knows is no event of that week.
            var unsaid = replayed.Count % 2 == 1 != past.Word.IsKnown;
            if (unsaid && replayed.Count > 0 && replayed[^1] == last)
                replayed.RemoveAt(replayed.Count - 1);
            else if (unsaid)
                replayed.Add(last);
            for (var turn = 0; turn < replayed.Count; turn++)
            {
                ref var week = ref tally[replayed[turn]];
                var becomes = turn % 2 == 0;
                week.Known += becomes ? 1 : -1;
                if (unsaid && replayed[turn] == last)
                    continue;
                if (becomes)
                    week.Became++;
                else
                    week.Back++;
                if (week.Changed.Count == 0 || week.Changed[^1] != at)
                    week.Changed.Add(at);
            }
            turns[at] = replayed.Count == 0 ? null : [.. replayed];
        }

        var weeks = new List<MountainWeek>(last + 1);
        var (metSoFar, knownSoFar) = (0, 0);
        for (var week = 0; week <= last; week++)
        {
            metSoFar += metBy[week];
            knownSoFar += tally[week].Known;
            var made = new MountainWeek(first.AddDays(week * 7), metSoFar, knownSoFar, tally[week].New, tally[week].Became, tally[week].Back);
            made.Changed.AddRange(tally[week].Changed);
            weeks.Add(made);
        }
        var ordered = words.Select(past => past.Word).ToList();
        return new(ordered, turns, weeks, MomentsOf(ordered, metOn, weeks, week => tally[week].AnyBack, WeekOf,
            history.ChangesKeptSince is { } kept ? Day(kept) : null));
    }

    /// <summary>
    /// The weeks at whose end a word's being known has turned: known, no longer, known again. Recorded changes
    /// say it; before them, or without any, when it was mastered, else when the learner declared it.
    /// </summary>
    private static List<int> Replay(MountainPast past, int met, int last, Func<DateTime, int> weekOf)
    {
        var turns = new List<int>();
        void Set(bool known, int week)
        {
            week = Math.Max(week, met);
            if (turns.Count % 2 == 1 == known)
                return;
            // Two turns in one week leave it as it was.
            if (turns.Count > 0 && turns[^1] == week)
                turns.RemoveAt(turns.Count - 1);
            else
                turns.Add(week);
        }

        var since = past.KnownSince;
        if (past.Changes.Count == 0)
        {
            if (past.Word.IsKnown && since is { } at)
                Set(true, weekOf(at));
            return turns;
        }
        var first = past.Changes[0];
        if (first.From == VocabularyStage.Known)
            Set(true, since is { } at && at < first.At ? weekOf(at) : Math.Max(0, weekOf(first.At) - 1));
        foreach (var change in past.Changes)
            Set(change.To == VocabularyStage.Known, weekOf(change.At));
        return turns;
    }

    private static List<MountainMoment> MomentsOf(List<MountainWord> words, List<DateOnly?> metOn, List<MountainWeek> weeks,
        Func<int, bool> anyBack, Func<DateOnly, int> weekOf, DateOnly? keptSince)
    {
        var moments = new SortedDictionary<int, List<MountainEvent>>();
        // In the order of importance: a week that has a moment already takes another event into it.
        void Add(int week, MountainEvent happened)
        {
            if (moments.TryGetValue(week, out var events))
                events.Add(happened);
            else if (moments.Count < MostMoments)
                moments[week] = [happened];
        }

        var firstDated = metOn.FindIndex(day => day is not null);
        if (firstDated >= 0)
            Add(weekOf(metOn[firstDated]!.Value), new(MountainEventKind.FirstWord) { Word = words[firstDated], Day = metOn[firstDated]!.Value });

        foreach (var source in words.Where(word => word.Source is not null).GroupBy(word => word.Source!, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count()).ThenBy(group => WordSources.All.TakeWhile(kind => kind != group.Key).Count()).Take(3))
        {
            var at = words.FindIndex(firstDated < 0 ? words.Count : firstDated, word => word.Source == source.Key);
            if (at >= 0 && at != firstDated)
                Add(weekOf(metOn[at]!.Value), new(MountainEventKind.FirstOfSource) { Word = words[at], Source = source.Key, Day = metOn[at]!.Value });
        }

        var chosen = new List<DateOnly>();
        foreach (var (day, count) in metOn.OfType<DateOnly>().GroupBy(day => day).Select(group => (group.Key, Count: group.Count()))
            .Where(day => day.Count >= ManyInOneDay).OrderByDescending(day => day.Count).ThenBy(day => day.Key))
        {
            if (chosen.Any(other => Math.Abs(other.DayNumber - day.DayNumber) < WeeksApart * 7))
                continue;
            chosen.Add(day);
            Add(weekOf(day), new(MountainEventKind.ManyInOneDay) { Count = count, Day = day });
        }

        for (var thousand = words.Count / 1000; thousand > 0; thousand--)
            if (metOn[thousand * 1000 - 1] is { } reached)
                Add(weekOf(reached), new(MountainEventKind.Thousand) { Count = thousand * 1000, Day = reached });

        foreach (var (start, length) in Quiet(weeks).OrderByDescending(run => run.Length).ThenBy(run => run.Start).Take(2))
        {
            var run = Enumerable.Range(start, length).ToList();
            // At its end, when it has been quiet; one that lasts until today is not what the history ends with.
            Add(Math.Min(run[^1], weeks.Count - 2), new(MountainEventKind.Quiet)
            {
                Weeks = length,
                BecameKnown = run.Sum(week => weeks[week].BecameKnown),
                NothingLost = keptSince <= weeks[start].Start && !run.Any(anyBack),
            });
        }
        return moments.Select(moment => new MountainMoment(moment.Key, moment.Value)).ToList();
    }

    private static IEnumerable<(int Start, int Length)> Quiet(List<MountainWeek> weeks)
    {
        var start = -1;
        for (var week = 0; week <= weeks.Count; week++)
        {
            var quiet = week < weeks.Count && weeks[week].New == 0;
            if (quiet && start < 0)
                start = week;
            if (quiet || start < 0)
                continue;
            if (week - start >= QuietWeeks)
                yield return (start, week - start);
            start = -1;
        }
    }

    internal bool IsKnown(int word, int week)
    {
        if (_turns[word] is not { } turns)
            return false;
        var turned = 0;
        while (turned < turns.Length && turns[turned] <= week)
            turned++;
        return turned % 2 == 1;
    }

    /// <summary>The timeline in a room. Made once for a size; its frames are cheap.</summary>
    public MountainStage In(double width, double height, double largestSpacing) =>
        new(this, _mountain, MountainLayout.For(Words.Count, width, height, largestSpacing));
}

/// <summary>The places of a timeline's words, each word's the same in every week.</summary>
public sealed class MountainStage
{
    private readonly MountainTimeline _timeline;
    private readonly Mountain _mountain;
    private readonly MountainPoint[] _places;

    internal MountainStage(MountainTimeline timeline, Mountain mountain, MountainLayout layout)
    {
        (_timeline, _mountain, Layout) = (timeline, mountain, layout);
        _places = layout.Growth().Select(at => layout.Points[at]).ToArray();
    }

    public MountainLayout Layout { get; }

    /// <summary>The mountain at the end of a week.</summary>
    public MountainFrame At(int week, bool dark)
    {
        week = Math.Clamp(week, 0, _timeline.Last);
        var now = _timeline.Weeks[week];
        var met = Math.Min(now.Met, _places.Length);
        var drawing = new MountainDrawing(MountainDrawing.LayersOf(_mountain, Enumerable.Range(0, met).Select(at => (at, _places[at])),
            Layout.Radius, dark, faded: Layout.Spacing < MountainDrawing.SmallestRingSpacing, null, at => _timeline.IsKnown(at, week)));
        var line = Math.Max(1, Layout.Spacing * 0.12);
        return new(drawing, Circles(Enumerable.Range(met, _places.Length - met), Layout.Spacing * 0.17),
            Circles(now.Changed.Where(at => at < met), Layout.Radius + line / 2), line);
    }

    /// <summary>The same picture in two parts for a client that moves it: what stands still in the week, and what changes in it.</summary>
    public MountainWeekParts PartsAt(int week, bool dark)
    {
        week = Math.Clamp(week, 0, _timeline.Last);
        var whole = At(week, dark);
        var met = Math.Min(_timeline.Weeks[week].Met, _places.Length);
        // The words met this week are the ones the mountain grew by; one that became known stood there already.
        var before = week == 0 ? 0 : _timeline.Weeks[week - 1].Met;
        var changed = _timeline.Weeks[week].Changed.Where(at => at < met).ToHashSet();
        MountainDrawing Of(Func<int, bool> which) => new(MountainDrawing.LayersOf(_mountain, Enumerable.Range(0, met).Where(which).Select(at => (at, _places[at])),
            Layout.Radius, dark, faded: Layout.Spacing < MountainDrawing.SmallestRingSpacing, null, at => _timeline.IsKnown(at, week)));
        return new(whole with { Words = Of(at => !changed.Contains(at)), Changed = [] }, Of(at => changed.Contains(at) && at < before),
            Of(at => changed.Contains(at) && at >= before), whole.Changed, whole.ChangedLine);
    }

    private float[] Circles(IEnumerable<int> words, double radius) =>
        [.. words.SelectMany(at => new[] { (float)_places[at].X, (float)_places[at].Y, (float)radius })];
}

/// <summary>One week's picture. Drawn in this order: the places still to come, the words, the rings on those that changed.</summary>
/// <param name="ToCome">Faint dots of today's size, in the theme's line colour (x, y, radius).</param>
/// <param name="Changed">A ring around each word that changed this week: light in dark mode, dark in light mode.</param>
public sealed record MountainFrame(MountainDrawing Words, float[] ToCome, float[] Changed, double ChangedLine)
{
    /// <summary>All circles in the order they are drawn, as the Canvas of the iOS package reads them.</summary>
    public byte[] CanvasCircles() => MemoryMarshal.AsBytes<float>(
        ToCome.Concat(Words.Layers.SelectMany(layer => layer.Circles)).Concat(Changed).ToArray()).ToArray();

    public string CanvasLayers(Func<string?, string> color, string toCome, string changed) => string.Join('\n', new[]
    {
        ToCome.Length == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{ToCome.Length / 3}|{toCome}||1|0"),
        Words.CanvasLayers(color, toCome),
        Changed.Length == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{Changed.Length / 3}|{changed}||1|{ChangedLine:0.###}"),
    }.Where(lines => lines.Length > 0));
}

/// <summary>One week in two parts (<see cref="MountainStage.PartsAt"/>).</summary>
/// <param name="Still">The places to come and the words that did not change, without the rings.</param>
/// <param name="Turned">The words that became known this week, or no longer are.</param>
/// <param name="New">The words met this week, which grow in.</param>
/// <param name="Changed">The ring around each of both.</param>
public sealed record MountainWeekParts(MountainFrame Still, MountainDrawing Turned, MountainDrawing New, float[] Changed, double ChangedLine)
{
    /// <summary>What changes, as the Canvas of the iOS package reads it.</summary>
    /// <param name="grown">How far the week has come, 1 is whole: the size of the new words and the strength of the rings.</param>
    public (byte[] Circles, string Layers) Moving(double grown, Func<string?, string> color, string ring)
    {
        var size = (float)grown;
        var grows = new MountainDrawing([.. New.Layers.Select(layer => layer with
        {
            Line = layer.Line * grown,
            Circles = [.. layer.Circles.Select((value, at) => at % 3 == 2 ? value * size : value)],
        })]);
        var circles = Turned.Layers.Concat(grows.Layers).SelectMany(layer => layer.Circles).Concat(Changed).ToArray();
        return (MemoryMarshal.AsBytes<float>(circles).ToArray(), string.Join('\n', new[]
        {
            Turned.CanvasLayers(color, ring), grows.CanvasLayers(color, ring),
            Changed.Length == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{Changed.Length / 3}|{ring}||{grown:0.###}|{ChangedLine:0.###}"),
        }.Where(lines => lines.Length > 0)));
    }
}

/// <summary>
/// When the playback is at which week. The weeks take about half a minute together, however many they are,
/// and it stands still two seconds at each moment; twice the speed halves both. With Reduce Motion the steps
/// are the same and nothing moves between them.
/// </summary>
public sealed class MountainPlayback(MountainTimeline timeline)
{
    private const double Movement = 30;
    private const double Pause = 2;

    // A history of a few weeks would stand ten seconds and more at each.
    private const double LongestWeek = 3;

    private readonly double _week = timeline.Last == 0 ? 0 : Math.Min(LongestWeek, Movement / timeline.Last);

    /// <summary>How long a week stays when nothing happens in it.</summary>
    public TimeSpan PerWeek(double speed = 1) => TimeSpan.FromSeconds(_week / speed);

    public TimeSpan Duration(double speed = 1) => TimeSpan.FromSeconds((timeline.Last * _week + timeline.Moments.Count * Pause) / speed);

    /// <summary>When a week comes on, to go on playing from it.</summary>
    public TimeSpan TimeOf(int week, double speed = 1) => TimeSpan.FromSeconds(Arrives(Math.Clamp(week, 0, timeline.Last)) / speed);

    /// <summary>The week at a time, and its moment while it stands still there.</summary>
    public (int Week, MountainMoment? Moment) At(TimeSpan elapsed, double speed = 1)
    {
        var at = Math.Max(0, elapsed.TotalSeconds * speed) + 1e-6;
        var week = 0;
        while (week < timeline.Last && Arrives(week + 1) <= at)
            week++;
        return (week, timeline.MomentAt(week) is { } moment && at < Arrives(week) + Pause ? moment : null);
    }

    private double Arrives(int week) => week * _week + timeline.Moments.Count(moment => moment.Week < week) * Pause;
}
