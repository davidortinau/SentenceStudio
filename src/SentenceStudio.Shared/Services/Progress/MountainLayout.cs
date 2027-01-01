namespace SentenceStudio.Services.Progress;

/// <summary>Where one word's dot is, from the top left of the mountain's own room.</summary>
public readonly record struct MountainPoint(double X, double Y);

/// <summary>The mountain: one dot for each word, from the bottom row up and from left to right.</summary>
public sealed record MountainLayout(double Spacing, IReadOnlyList<MountainPoint> Points)
{
    private const double RowHeight = 0.8660254037844386;

    /// <summary>The room it was made for; 0 is not known.</summary>
    internal double RoomWidth { get; private init; }
    internal double RoomHeight { get; private init; }
    private const int SmallestTriangle = 40;

    /// <summary>A dot's radius, a ring's line included.</summary>
    public double Radius => Spacing * 0.42;

    /// <summary>
    /// The largest mountain of so many words that fits. Every dot lies between two of the row under it, so the same
    /// count and room always give the same picture.
    /// </summary>
    public static MountainLayout For(int words, double width, double height, double largestSpacing)
    {
        if (words <= 0 || width <= 0 || height <= 0 || largestSpacing <= 0)
            return new(0, []);
        var rows = words >= SmallestTriangle ? Triangle(words) : Small(words, width, height);
        var spacing = Math.Min(largestSpacing, Fits(rows, width, height));
        var points = new List<MountainPoint>(words);
        // The bottom row is in the middle; each row above keeps to the gaps of it.
        var left = (width - Width(rows) * spacing) / 2 - rows.Min(row => row.Start) * spacing + spacing / 2;
        for (var at = 0; at < rows.Count; at++)
        {
            var y = height - spacing / 2 - at * spacing * RowHeight;
            for (var dot = 0; dot < rows[at].Count; dot++)
                points.Add(new(left + (rows[at].Start + dot) * spacing, y));
        }
        return new(spacing, points) { RoomWidth = width, RoomHeight = height };
    }

    /// <summary>The most of so many words that fit with their dots at least <paramref name="smallestSpacing"/> apart.</summary>
    public static int Fitting(int words, double width, double height, double smallestSpacing)
    {
        if (words <= 0 || smallestSpacing <= 0 || width < smallestSpacing || height < smallestSpacing)
            return 0;
        // No more rows than are so high, each at most as long as the room: an upper bound to come down from.
        var rows = (int)(1 + (height / smallestSpacing - 1) / RowHeight);
        var most = Math.Min(words, Math.Min(rows * (rows + 1) / 2 + 2 * rows, rows * (int)(width / smallestSpacing)));
        while (most > 0 && Fits(most >= SmallestTriangle ? Triangle(most) : Small(most, width, height), width, height) < smallestSpacing - 1e-9)
            most--;
        return most;
    }

    /// <summary>
    /// The places in the order a mountain grows in, each prefix a mountain itself: the same lattice, its
    /// middle and its bottom kept, one layer after another on both slopes.
    /// </summary>
    /// <remarks>
    /// For a place in row r (the bottom one is 0) and u spacings from the middle, the smallest mountain that
    /// holds it has 1 + r + 2|u| dots at its bottom. The places stand by that number, in one layer from the bottom
    /// up, and in one row the left one first.
    /// </remarks>
    public int[] Growth()
    {
        var order = Enumerable.Range(0, Points.Count).ToArray();
        if (order.Length == 0)
            return order;
        // The top dot of a full triangle is its middle; a small one is as wide as its bottom row.
        var bottom = Points[0].Y;
        var middle = Points.Count >= SmallestTriangle ? Points[^1].X
            : (Points[0].X + Points.Last(point => Math.Abs(point.Y - bottom) < Spacing / 4).X) / 2;
        var layers = new int[order.Length];
        for (var at = 0; at < order.Length; at++)
            layers[at] = (int)Math.Round((bottom - Points[at].Y) / (Spacing * RowHeight) + 2 * Math.Abs(Points[at].X - middle) / Spacing);
        // The points already run from the bottom up and from left to right.
        Array.Sort(order, (one, other) => layers[one] != layers[other] ? layers[one].CompareTo(layers[other]) : one.CompareTo(other));
        return order;
    }

    /// <summary>The dot closest to a place, or -1 when none is within reach.</summary>
    public int Nearest(double x, double y, double reach)
    {
        var (best, distance) = (-1, reach * reach);
        for (var at = 0; at < Points.Count; at++)
        {
            var (dx, dy) = (Points[at].X - x, Points[at].Y - y);
            if (dx * dx + dy * dy is var found && found <= distance)
                (best, distance) = (at, found);
        }
        return best;
    }

    /// <summary>A row's first dot, in spacings from the start of the full triangle's base, and its number of dots.</summary>
    private readonly record struct Row(double Start, int Count);

    /// <summary>The largest full triangle; what is left over goes to the lowest rows, one at each end.</summary>
    private static List<Row> Triangle(int words)
    {
        var rows = (int)((Math.Sqrt(8.0 * words + 1) - 1) / 2);
        var left = words - rows * (rows + 1) / 2;
        var result = new List<Row>(rows);
        for (var at = 0; at < rows; at++)
        {
            var added = Math.Min(2, left);
            left -= added;
            // A last single one goes to the right end, so the row stays between the dots under it.
            result.Add(new(at * 0.5 - (added == 2 ? 1 : 0), rows - at + added));
        }
        return result;
    }

    /// <summary>The base that gives the largest dots; the top row holds what is left.</summary>
    private static List<Row> Small(int words, double width, double height)
    {
        List<Row> best = [];
        for (var size = 1; size <= words; size++)
        {
            if (size * (size + 1) / 2 < words)
                continue;
            var rows = new List<Row>();
            for (var (left, at) = (words, 0); left > 0; at++)
            {
                var count = Math.Min(size - at, left);
                rows.Add(new(at * 0.5 + (size - at - count) / 2, count));
                left -= count;
            }
            if (best.Count == 0 || Fits(rows, width, height) > Fits(best, width, height) + 0.001)
                best = rows;
        }
        return best;
    }

    private static double Width(List<Row> rows) => rows.Max(row => row.Start + row.Count) - rows.Min(row => row.Start);

    private static double Fits(List<Row> rows, double width, double height) =>
        Math.Min(width / Width(rows), height / (1 + (rows.Count - 1) * RowHeight));
}
