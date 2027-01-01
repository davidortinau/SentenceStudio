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
                $"M{x - radius:0.##} {y:0.##}a{radius:0.##} {radius:0.##} 0 1 0 {radius * 2:0.##} 0a{radius:0.##} {radius:0.##} 0 1 0-{radius * 2:0.##} 0");
        }
        return path.ToString();
    }
}

/// <summary>The mountain as a few layers, however many words there are: every client draws these and nothing else.</summary>
public sealed record MountainDrawing(IReadOnlyList<MountainLayer> Layers)
{
    /// <summary>Under this spacing a ring closes to a blot, so a met word is a faded dot instead.</summary>
    public const double SmallestRingSpacing = 4.5;

    private const double FadedMet = 0.4;

    // Keeps the four kinds apart where all are dots: 1 and 0.4 lit, 0.2 and 0.08 dimmed.
    private const double Dimmed = 0.2;

    /// <param name="dark">Rings are thicker in light mode, where a thin one fades.</param>
    public static MountainDrawing For(Mountain mountain, MountainLayout layout, bool dark, MountainLight? light = null) =>
        new(LayersOf(mountain, Enumerable.Range(0, Math.Min(mountain.Words.Count, layout.Points.Count)).Select(at => (at, layout.Points[at])),
            layout.Radius, dark, faded: layout.Spacing < SmallestRingSpacing, light));

    /// <summary>The dimmed ones first, then the sources from the bottom up.</summary>
    internal static List<MountainLayer> LayersOf(Mountain mountain, IEnumerable<(int Word, MountainPoint Point)> dots,
        double radius, bool dark, bool faded, MountainLight? light, Func<int, bool>? isKnown = null)
    {
        var line = dark ? Math.Max(1.1, radius * 0.42) : Math.Max(1.3, radius * 0.52);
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
                        layers.Add(new(source.Source, known, isLit, (known || !faded ? 1 : FadedMet) * (isLit ? 1 : Dimmed),
                            known || faded ? 0 : line, [.. own]));
        return layers;
    }

    /// <summary>The circles of all layers one after another, as the Canvas of the iOS package reads them (32-bit floats).</summary>
    public byte[] CanvasCircles() => MemoryMarshal.AsBytes<float>(Layers.SelectMany(layer => layer.Circles).ToArray()).ToArray();

    /// <summary>A line for each layer, as that Canvas reads them: count, colour, no second colour, opacity, line width.</summary>
    public string CanvasLayers(Func<string?, string> color) => string.Join('\n', Layers.Select(layer => string.Create(
        CultureInfo.InvariantCulture, $"{layer.Count}|{color(layer.Source)}||{layer.Opacity:0.###}|{layer.Line:0.###}")));
}
