using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The mountain over time as the browser plays it: sent once, and then nothing crosses the connection until
/// the page has another size. Each week is what <see cref="MountainStage.At"/> shows, written down as its
/// difference from the week before, so the browser has no rule of its own (docs/moeum.md, "Over time on the web").
/// </summary>
public sealed class MountainFilm
{
    private readonly MountainTimeline _timeline;

    private MountainFilm(MountainTimeline timeline) => _timeline = timeline;

    /// <summary>The names of the source colours, and the index of each word's among them, in the order the words were met.</summary>
    public IReadOnlyList<string> Colors { get; private init; } = [];
    public byte[] Color { get; private init; } = [];

    /// <summary>The words met and known at each week's end. The first so many words are the ones met.</summary>
    public IReadOnlyList<int> Met { get; private init; } = [];
    public IReadOnlyList<int> Known { get; private init; } = [];

    /// <summary>For each week, the words whose being known is another than the week before.</summary>
    public IReadOnlyList<int[]> Turned { get; private init; } = [];

    /// <summary>A ring stands around each word met that week, but for <see cref="Unringed"/>, and around <see cref="Ringed"/>.</summary>
    public IReadOnlyList<int[]> Ringed { get; private init; } = [];
    public IReadOnlyList<int[]> Unringed { get; private init; } = [];

    /// <summary>When each week comes on, in seconds at the usual speed, and when the last one has been.</summary>
    public IReadOnlyList<double> Arrives { get; private init; } = [];
    public double Lasts { get; private init; }

    public IReadOnlyList<int> Moments { get; private init; } = [];

    public IReadOnlyList<string> Starts { get; private init; } = [];
    public IReadOnlyList<string> Month { get; private init; } = [];
    public IReadOnlyList<string> ShortMonth { get; private init; } = [];
    public IReadOnlyList<string> Title { get; private init; } = [];
    public IReadOnlyList<string> Detail { get; private init; } = [];
    public IReadOnlyList<string> Spoken { get; private init; } = [];

    public static MountainFilm From(MountainTimeline timeline, MountainText text)
    {
        var weeks = Enumerable.Range(0, timeline.Weeks.Count).ToList();
        var colors = timeline.Words.Select(word => word.Source ?? WordSources.Unsorted).Distinct(StringComparer.Ordinal).ToList();
        var stage = timeline.In(1000, 1000, 40);
        var placeOf = new Dictionary<(float, float), int>();
        foreach (var (point, at) in Places(stage).Select((point, at) => (point, at)))
            placeOf[((float)point.X, (float)point.Y)] = at;
        List<int> Words(float[] circles)
        {
            var found = new List<int>(circles.Length / 3);
            for (var at = 0; at < circles.Length; at += 3)
                found.Add(placeOf[(circles[at], circles[at + 1])]);
            return found;
        }

        var (turned, ringed, unringed) = (new List<int[]>(), new List<int[]>(), new List<int[]>());
        var (known, met) = (new HashSet<int>(), 0);
        foreach (var week in weeks)
        {
            var frame = stage.At(week, dark: true);
            var now = frame.Words.Layers.Where(layer => layer.IsKnown).SelectMany(layer => Words(layer.Circles)).ToHashSet();
            turned.Add([.. now.Where(at => !known.Contains(at)).Concat(known.Where(at => !now.Contains(at))).Order()]);
            var arrived = Enumerable.Range(met, timeline.Weeks[week].Met - met).ToHashSet();
            var changed = Words(frame.Changed).ToHashSet();
            ringed.Add([.. changed.Where(at => !arrived.Contains(at)).Order()]);
            unringed.Add([.. arrived.Where(at => !changed.Contains(at)).Order()]);
            (known, met) = (now, timeline.Weeks[week].Met);
        }

        var playback = new MountainPlayback(timeline);
        var captions = weeks.ConvertAll(week => text.Caption(timeline, week));
        return new(timeline)
        {
            Colors = colors,
            Color = [.. timeline.Words.Select(word => (byte)colors.IndexOf(word.Source ?? WordSources.Unsorted))],
            Met = weeks.ConvertAll(week => timeline.Weeks[week].Met),
            Known = weeks.ConvertAll(week => timeline.Weeks[week].Known),
            Turned = turned,
            Ringed = ringed,
            Unringed = unringed,
            Arrives = weeks.ConvertAll(week => playback.TimeOf(week).TotalSeconds),
            Lasts = playback.Duration().TotalSeconds,
            Moments = [.. timeline.Moments.Select(moment => moment.Week)],
            Starts = weeks.ConvertAll(week => timeline.Weeks[week].Start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            Month = weeks.ConvertAll(week => text.Month(timeline, week)),
            ShortMonth = weeks.ConvertAll(week => text.Month(timeline, week, isShort: true)),
            Title = captions.ConvertAll(caption => caption.Title),
            Detail = captions.ConvertAll(caption => caption.Detail),
            Spoken = weeks.ConvertAll(week => text.SpokenWeek(timeline, week)),
        };
    }

    /// <summary>The words' places, each word's the same in every week.</summary>
    public static IEnumerable<MountainPoint> Places(MountainStage stage) => stage.Layout.Growth().Select(at => stage.Layout.Points[at]);

    /// <summary>A dot of one kind, in the mountain's own pixels.</summary>
    public sealed record Dot(double Radius, double Line, double Opacity);

    /// <summary>How one mode is drawn: each colour's known and met words, the places to come and the rings.</summary>
    public sealed record Look(IReadOnlyList<Dot> Known, IReadOnlyList<Dot> Met, double ToCome, double Ring, double RingLine);

    /// <summary>The places for a size, and how both modes are drawn there.</summary>
    public (byte[] Places, double Spacing, Look Dark, Look Light) In(double width, double height, double largestSpacing)
    {
        var stage = _timeline.In(width, height, largestSpacing);
        var places = new List<float>();
        foreach (var point in Places(stage))
            places.AddRange([(float)point.X, (float)point.Y]);
        return (System.Runtime.InteropServices.MemoryMarshal.AsBytes<float>(places.ToArray()).ToArray(), stage.Layout.Spacing, LookOf(stage, true), LookOf(stage, false));
    }

    private Look LookOf(MountainStage stage, bool dark)
    {
        // A known and a met word of each source, drawn by the shared rule at this distance.
        var words = Colors.SelectMany(color => new[] { true, false }.Select(isKnown =>
            new MountainWord($"{color}{isKnown}", color, color, WordSources.Known(color), isKnown, null, null, 0))).ToList();
        var layout = new MountainLayout(stage.Layout.Spacing, [.. words.Select(_ => new MountainPoint())]);
        var layers = MountainDrawing.For(Mountain.BySource(words), layout, dark).Layers;
        List<Dot> Of(bool isKnown) => [.. Colors.Select(color => layers.Single(layer => layer.Source == WordSources.Known(color) && layer.IsKnown == isKnown))
            .Select(layer => new Dot(layer.Circles[2], layer.Line, layer.Opacity))];
        var (toCome, ring, line) = (0.0, 0.0, 0.0);
        for (var week = 0; week <= _timeline.Last && (toCome == 0 || ring == 0); week++)
        {
            var frame = stage.At(week, dark);
            line = frame.ChangedLine;
            if (frame.ToCome.Length > 0)
                toCome = frame.ToCome[2];
            if (frame.Changed.Length > 0)
                ring = frame.Changed[2];
        }
        return new(Of(true), Of(false), toCome, ring, line);
    }
}
