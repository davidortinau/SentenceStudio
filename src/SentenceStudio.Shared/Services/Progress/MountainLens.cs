namespace SentenceStudio.Services.Progress;

/// <summary>
/// The round lens over a picked word whose neighbours are too close to touch: the words around it, far
/// enough apart. It stands over the word, or under it where there is no room, and inside the mountain's room. Like a
/// magnifying glass it is full to its rim: what is partly outside is cut off there, by the client.
/// </summary>
/// <param name="Words">The index of each word of which some is in it, the picked one among them.</param>
/// <param name="Points">Where each of them is, in the mountain's room.</param>
public sealed record MountainLens(double X, double Y, int Picked, IReadOnlyList<int> Words, IReadOnlyList<MountainPoint> Points)
{
    /// <summary>How far from a dot a finger still picks it.</summary>
    public const double Reach = 24;

    public const double Radius = 66;
    public const double DotRadius = Spacing * 0.42;

    private const double Spacing = 30;
    private const double NeededUnder = 16;
    private const double Gap = 28;

    /// <summary>The lens for a picked word; null when none is picked or its neighbours can be touched as they are.</summary>
    public static MountainLens? For(MountainLayout layout, int picked, double width, double height)
    {
        if (picked < 0 || picked >= layout.Points.Count || layout.Spacing >= NeededUnder)
            return null;
        var word = layout.Points[picked];
        var above = word.Y - Gap - Radius;
        var x = Inside(word.X, width);
        var y = Inside(above >= Radius ? above : word.Y + Gap + Radius, height);
        var (words, points) = (new List<int>(), new List<MountainPoint>());
        var scale = Spacing / layout.Spacing;
        var far = (Radius + DotRadius) / scale;
        for (var at = 0; at < layout.Points.Count; at++)
        {
            var (dx, dy) = (layout.Points[at].X - word.X, layout.Points[at].Y - word.Y);
            if (dx * dx + dy * dy >= far * far)
                continue;
            words.Add(at);
            points.Add(new(x + dx * scale, y + dy * scale));
        }
        return new(x, y, picked, words, points);
    }

    private static double Inside(double at, double room) => room < Radius * 2 ? room / 2 : Math.Clamp(at, Radius, room - Radius);

    public bool Contains(double x, double y) => (x - X) * (x - X) + (y - Y) * (y - Y) <= Radius * Radius;

    /// <summary>
    /// The word a tap or a drag picks, or -1. Pass the lens that is open for a tap: inside it the lens alone
    /// answers, and a place between its dots keeps the picked word. A drag passes none, since the finger is
    /// on the mountain and the lens follows it.
    /// </summary>
    public static int Pick(MountainLayout layout, MountainLens? open, double x, double y)
    {
        if (open is null || !open.Contains(x, y))
            return layout.Nearest(x, y, Reach);
        var (best, distance) = (open.Picked, Reach * Reach);
        for (var at = 0; at < open.Points.Count; at++)
        {
            var (dx, dy) = (open.Points[at].X - x, open.Points[at].Y - y);
            if (dx * dx + dy * dy is var found && found <= distance)
                (best, distance) = (open.Words[at], found);
        }
        return best;
    }

    /// <summary>
    /// The words in the lens, always rings and dots, with the same marks as the mountain under it. Its card and
    /// rim are the client's, and so is the cut at the rim.
    /// </summary>
    public MountainDrawing Draw(Mountain mountain, bool dark, MountainLight? light = null) =>
        MountainDrawing.Large(mountain, [.. Words.Zip(Points)], DotRadius, dark, light);
}
