using SentenceStudio.Services.Progress;

namespace SentenceStudio.Services.Starting;

/// <summary>
/// A tapped word on the small mountain. <paramref name="Falls"/>: it was tapped on this visit, so it falls in when its dot first
/// appears. It stays true, because a client may draw the same dot again while it falls.
/// </summary>
public sealed record StartDot(string Term, string Source, MountainPoint Point, bool Falls);

/// <summary>
/// The small mountain beside the words to tap. It has a place for every word of the list, filled from the middle outwards
/// (<see cref="MountainLayout.Growth"/>), so a tapped word takes the next place and no other dot moves. One taken back leaves its
/// place for the next. One for each visit of the screen.
/// </summary>
public sealed class StartMountain
{
    private readonly Dictionary<string, (int Place, bool Falls)> _places = new(StringComparer.Ordinal);
    private MountainLayout? _layout;
    private int[] _growth = [];
    private (int Words, double Width, double Height, double Spacing) _room;
    private bool _shown;

    /// <summary>The radius to the middle of a ring's line, and the line.</summary>
    public (double Radius, double Line) Ring(bool dark)
    {
        var radius = _layout?.Radius ?? 0;
        var line = dark ? radius * 0.42 : radius * 0.52;
        return (radius - line / 2, line);
    }

    /// <summary>The dots for the tapped words, in the order of tapping.</summary>
    public IReadOnlyList<StartDot> Show(StartWordList list, IReadOnlyList<string> tapped, double width, double height, double largestSpacing = 64)
    {
        var room = (list.Words.Count, width, height, largestSpacing);
        if (_layout is null || _room != room)
        {
            _layout = MountainLayout.For(list.Words.Count, width, height, largestSpacing);
            (_growth, _room) = (_layout.Growth(), room);
        }
        foreach (var gone in _places.Keys.Except(tapped).ToArray())
            _places.Remove(gone);
        var dots = new List<StartDot>();
        foreach (var term in tapped)
        {
            if (list.Find(term) is not { } word)
                continue;
            if (!_places.TryGetValue(term, out var own))
            {
                var place = 0;
                while (_places.Values.Any(taken => taken.Place == place))
                    place++;
                _places[term] = own = (place, _shown);
            }
            if (own.Place < _growth.Length)
                dots.Add(new(term, word.Source, _layout.Points[_growth[own.Place]], own.Falls));
        }
        // The words of an earlier visit stand there from the start.
        _shown = true;
        return dots;
    }
}

/// <summary>The mountain of the first screen: nobody's words, only a picture, the same on every client.</summary>
public static class StartPicture
{
    /// <summary>The four colours it is drawn in, on the theme's own: the text on it, a deep one, a warm one and a light one.</summary>
    public enum Tone { Ink, Deep, Warm, Light }

    /// <param name="Circles">x, y and radius of each dot.</param>
    public sealed record Layer(Tone Tone, bool IsRing, double Line, float[] Circles)
    {
        public string SvgPath() => new MountainLayer(null, !IsRing, true, 1, Line, Circles).SvgPath();
    }

    /// <summary>A high mountain and a lower one beside it, as wide as the room and standing at its bottom.</summary>
    public static IReadOnlyList<Layer> For(double width, double height, double spacing)
    {
        if (spacing <= 0 || width < spacing || height < spacing)
            return [];
        var (radius, line) = (spacing * 0.38, spacing * 0.13);
        var layers = new Dictionary<(Tone, bool), List<float>>();
        var rows = (int)((height - spacing) / (spacing * 0.86)) + 1;
        for (var row = 0; row < rows; row++)
        {
            var y = height - spacing / 2 - row * spacing * 0.86;
            var up = (double)row / rows;
            for (var (x, at) = (spacing / 2 + (row % 2 == 0 ? 0 : spacing / 2), 0); x <= width - spacing / 2; x += spacing, at++)
            {
                if (Math.Abs(x - width * 0.6) > width * 0.58 * (1 - up) && Math.Abs(x - width * 0.2) > width * 0.34 * (1 - up * 1.9))
                    continue;
                // The same scatter every time: a hash of the place, not chance.
                var scatter = ((row * 73856093) ^ (at * 19349663)) * 2654435761 % 1000 / 1000.0;
                var band = up + (Math.Abs(scatter) - 0.5) * 0.14 + 0.12 * Math.Abs(x / width - 0.6);
                var tone = band switch { < 0.2 => Tone.Ink, < 0.34 => Tone.Light, < 0.46 => Tone.Deep, < 0.54 => Tone.Light, < 0.62 => Tone.Warm, < 0.72 => Tone.Deep, _ => Tone.Ink };
                var ring = Math.Abs(scatter * 7 % 1) < up * 1.5 - 0.05 + Math.Abs(x / width - 0.6) * 0.7;
                if (!layers.TryGetValue((tone, ring), out var circles))
                    layers[(tone, ring)] = circles = [];
                circles.AddRange([(float)x, (float)y, (float)(ring ? radius - line / 2 : radius)]);
            }
        }
        return layers.OrderBy(layer => layer.Key.Item1).ThenBy(layer => layer.Key.Item2)
            .Select(layer => new Layer(layer.Key.Item1, layer.Key.Item2, layer.Key.Item2 ? line : 0, [.. layer.Value])).ToArray();
    }
}
