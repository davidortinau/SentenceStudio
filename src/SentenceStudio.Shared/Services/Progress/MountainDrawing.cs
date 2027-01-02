using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SentenceStudio.Services.Progress;

/// <summary>Dots that are drawn alike.</summary>
/// <param name="Source">Whose colour they have; null is not sorted. The client has the colours of its theme.</param>
/// <param name="Line">A ring's line width; 0 is a filled dot.</param>
/// <param name="Circles">x, y and radius of each, in the mountain's room. A ring's radius is to the middle of its line.</param>
public sealed record MountainLayer(string? Source, bool IsKnown, bool IsLit, double Opacity, double Line, float[] Circles)
{
    public bool IsRing => Line > 0;

    /// <summary>Filled with the page's colour, not a source's: it parts a larger word from what is under it.</summary>
    public bool IsPage { get; init; }
    public int Count => Circles.Length / 3;

    /// <summary>
    /// The layer as one SVG path, two arcs for each dot. A ring is stroked with <see cref="Line"/> and not
    /// filled, a dot is filled and not stroked.
    /// </summary>
    public string SvgPath()
    {
        var path = new StringBuilder(Circles.Length * 14);
        for (var at = 0; at < Circles.Length; at += 3)
        {
            var (x, y, radius) = (Circles[at], Circles[at + 1], Circles[at + 2]);
            path.Append(CultureInfo.InvariantCulture,
                $"M{x - radius:0.##} {y:0.##}a{radius:0.##} {radius:0.##} 0 1 0 {radius * 2:0.##} 0a{radius:0.##} {radius:0.##} 0 1 0-{radius * 2:0.##} 0z");
        }
        return path.ToString();
    }
}

/// <summary>
/// The mountain as a few layers, however many words there are: every client draws these, then
/// <see cref="Marks"/> and <see cref="Raised"/>, and nothing else.
/// </summary>
public sealed record MountainDrawing(IReadOnlyList<MountainLayer> Layers)
{
    /// <summary>The radius a few named words are raised to, without their outline.</summary>
    public const double RaisedRadius = 6;

    private const double Outline = 1;
    private const double MarkShare = 0.36;
    private const double SmallestGap = 0.9;
    private const double TodaysLineDark = 0.3;
    private const double TodaysLineLight = 0.36;
    private const double RaisedUnderSpacing = 9;
    private const int MostRaised = 60;

    /// <summary>
    /// The mark of each met word practiced today, on today's mountain and where today's words are lit: a small
    /// dot inside its ring. Where the ring leaves no room for one it is the ring at full strength, and those
    /// not practiced are fainter.
    /// </summary>
    public IReadOnlyList<MountainLayer> Marks { get; init; } = [];

    /// <summary>The named words again, larger and over all the others, where they would be lost among them (<see cref="RaisedOf"/>).</summary>
    public IReadOnlyList<MountainLayer> Raised { get; init; } = [];

    /// <summary>Under this spacing a ring closes to a blot, so a met word is a faded dot instead.</summary>
    public const double SmallestRingSpacing = 4.5;

    /// <summary>
    /// How strong a word is drawn. Where met is a dot too, only its strength tells it from known: the two stay
    /// apart lit and dimmed. On a dark page a fainter dot loses its colour. With the words not known lit there is
    /// nothing to tell them from, so they are at full strength.
    /// </summary>
    private static double Strength(bool known, bool faded, bool isLit, bool dark, MountainLight light) => (known || !faded, isLit) switch
    {
        (true, true) => 1,
        (true, false) => 0.2,
        (false, true) => light == MountainLight.NotKnown ? 1 : dark ? 0.55 : 0.4,
        (false, false) => dark ? 0.1 : 0.08,
    };

    /// <param name="dark">Rings are thicker in light mode, where a thin one fades.</param>
    public static MountainDrawing For(Mountain mountain, MountainLayout layout, bool dark, MountainLight? light = null)
    {
        var dots = Enumerable.Range(0, Math.Min(mountain.Words.Count, layout.Points.Count)).Select(at => (at, layout.Points[at])).ToList();
        var faded = layout.Spacing < SmallestRingSpacing;
        // Where all are dots a mark could only look like known; the raised words have theirs with them.
        var raised = RaisedOf(mountain, layout, dark, light);
        var marks = !faded && raised.Count == 0 && HasMarks(mountain, light);
        return new(LayersOf(mountain, dots, layout.Radius, dark, faded, light, marks: marks))
        {
            Marks = marks ? MarksOf(mountain, dots, layout.Radius, TodaysLine(layout.Radius, dark), light) : [],
            Raised = raised,
        };
    }

    private static bool HasMarks(Mountain mountain, MountainLight? light) => mountain.IsToday || light is { MarksPractice: true };

    /// <summary>Some of the words, large enough that none is faded and a mark has room.</summary>
    internal static MountainDrawing Large(Mountain mountain, IReadOnlyList<(int Word, MountainPoint Point)> dots, double radius, bool dark, MountainLight? light)
    {
        var marks = HasMarks(mountain, light);
        return new(LayersOf(mountain, dots, radius, dark, faded: false, light, marks: marks))
        {
            Marks = marks ? MarksOf(mountain, dots, radius, TodaysLine(radius, dark), light) : [],
        };
    }

    /// <summary>A ring that leaves room for the mark in it.</summary>
    private static double TodaysLine(double radius, bool dark) => dark ? Math.Max(1.1, radius * TodaysLineDark) : Math.Max(1.3, radius * TodaysLineLight);

    /// <summary>The mark in a ring of this size: its radius and line, a dot or, where a dot would close the ring, the ring itself.</summary>
    internal static (double Radius, double Line) MarkIn(double radius, double line) =>
        radius - line - radius * MarkShare >= SmallestGap ? (radius * MarkShare, 0) : (radius - line / 2, line);

    /// <summary>The same for today's mountain, whose marks a client can draw one after another.</summary>
    internal static (double Radius, double Line) MarkIn(MountainLayout layout, bool dark) => MarkIn(layout.Radius, TodaysLine(layout.Radius, dark));

    private static List<MountainLayer> MarksOf(Mountain mountain, IEnumerable<(int Word, MountainPoint Point)> dots, double radius, double line,
        MountainLight? light)
    {
        var lit = light ?? MountainLight.All;
        var mark = MarkIn(radius, line);
        return [.. dots.Where(dot => mountain.Words[dot.Word] is { IsKnown: false } word && lit.On(word) && lit.IsPracticedToday(word))
            .GroupBy(dot => mountain.Words[dot.Word].Source ?? string.Empty, StringComparer.Ordinal)
            .Select(group => new MountainLayer(group.Key.Length == 0 ? null : group.Key, false, true, 1, mark.Line,
                [.. group.SelectMany(dot => new[] { (float)dot.Point.X, (float)dot.Point.Y, (float)mark.Radius })]))];
    }

    /// <summary>
    /// The layers that raise the words of <see cref="MountainLight.These"/>, in the order they are drawn: none
    /// for another light, for more than 60 words, or where the dots are large enough to be found. A word is a
    /// ring or a dot by its state, on a disc of the page's colour. Of two that overlap the later one of the
    /// mountain is over the other, so each leaves a part of the one before it free.
    /// </summary>
    public static IReadOnlyList<MountainLayer> RaisedOf(Mountain mountain, MountainLayout layout, bool dark, MountainLight? light)
    {
        if (light is not { IsWords: true } || layout.Spacing >= RaisedUnderSpacing)
            return [];
        var lit = Enumerable.Range(0, Math.Min(mountain.Words.Count, layout.Points.Count)).Where(at => light.On(mountain.Words[at]))
            .Take(MostRaised + 1).ToList();
        if (lit.Count is 0 or > MostRaised)
            return [];
        const double Edge = RaisedRadius + Outline;
        // Words that do not touch are drawn together; one that lies over another comes in a later turn.
        var turns = new List<List<(int Word, MountainPoint Point)>>();
        foreach (var at in lit)
        {
            var point = new MountainPoint(Inside(layout.Points[at].X, layout.RoomWidth, Edge), Inside(layout.Points[at].Y, layout.RoomHeight, Edge));
            var under = turns.FindLastIndex(turn => turn.Any(other => Math.Pow(other.Point.X - point.X, 2) + Math.Pow(other.Point.Y - point.Y, 2)
                < (Edge + RaisedRadius) * (Edge + RaisedRadius)));
            if (under + 1 == turns.Count)
                turns.Add([]);
            turns[under + 1].Add((at, point));
        }
        return [.. turns.SelectMany(turn => LayersOf(mountain, turn, RaisedRadius, dark, faded: false, null, marks: light.MarksPractice)
            .Concat(MarksOf(mountain, turn, RaisedRadius, TodaysLine(RaisedRadius, dark), light))
            .Prepend(new(null, false, true, 1, 0, [.. turn.SelectMany(word => new[] { (float)word.Point.X, (float)word.Point.Y, (float)Edge })]) { IsPage = true }))];
    }

    // A raised word at the rim of the room stays whole.
    private static double Inside(double at, double room, double edge) => room < edge * 2 ? at : Math.Clamp(at, edge, room - edge);

    /// <summary>The dimmed ones first, then the sources from the bottom up.</summary>
    internal static List<MountainLayer> LayersOf(Mountain mountain, IEnumerable<(int Word, MountainPoint Point)> dots,
        double radius, bool dark, bool faded, MountainLight? light, Func<int, bool>? isKnown = null, bool marks = false)
    {
        var line = marks ? TodaysLine(radius, dark) : UsualLine(radius, dark);
        // The mark is the ring itself there, so a ring without it stands back.
        var ring = marks && MarkIn(radius, line).Line > 0 ? 0.5 : 1;
        var lit = light ?? MountainLight.All;
        var circles = new Dictionary<(bool Lit, string Source, bool Known), List<float>>();
        foreach (var (at, point) in dots)
        {
            var word = mountain.Words[at];
            var known = isKnown?.Invoke(at) ?? word.IsKnown;
            var kind = (lit.On(word), word.Source ?? string.Empty, known);
            if (!circles.TryGetValue(kind, out var own))
                circles[kind] = own = [];
            own.AddRange([(float)point.X, (float)point.Y, (float)(known || faded ? radius : radius - line / 2)]);
        }
        var layers = new List<MountainLayer>();
        foreach (var isLit in new[] { false, true })
            foreach (var source in mountain.Sources)
                foreach (var known in new[] { true, false })
                    if (circles.TryGetValue((isLit, source.Source ?? string.Empty, known), out var own))
                        layers.Add(new(source.Source, known, isLit, Strength(known, faded, isLit, dark, lit) * (known || !isLit ? 1 : ring),
                            known || faded ? 0 : line, [.. own]));
        return layers;
    }

    private IEnumerable<MountainLayer> Drawn => Layers.Concat(Marks).Concat(Raised);

    private static double UsualLine(double radius, bool dark) => dark ? Math.Max(1.1, radius * 0.42) : Math.Max(1.3, radius * 0.52);

    /// <summary>The circles of all layers one after another, then the marks and the raised ones, as the Canvas of the iOS package reads them (32-bit floats).</summary>
    public byte[] CanvasCircles() => MemoryMarshal.AsBytes<float>(Drawn.SelectMany(layer => layer.Circles).ToArray()).ToArray();

    /// <summary>A line for each layer, as that Canvas reads them: count, colour, no second colour, opacity, line width.</summary>
    /// <param name="page">The colour behind the mountain.</param>
    public string CanvasLayers(Func<string?, string> color, string page) => string.Join('\n', Drawn.Select(layer => string.Create(
        CultureInfo.InvariantCulture, $"{layer.Count}|{(layer.IsPage ? page : color(layer.Source))}||{layer.Opacity:0.###}|{layer.Line:0.###}")));
}
