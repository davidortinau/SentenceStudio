using System.Globalization;
using System.Text;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The start's small mountain with a level's words: thousands of dots, so one path for each source, and each dot only its
/// middle (a line of no length with round ends). The page draws the path twice, the second time as the hole of the ring.
/// </summary>
/// <param name="Dot">How wide a dot is.</param>
public sealed record StartCrowd(double Dot, IReadOnlyList<(string Source, string Path)> Paths)
{
    private const double LargestSpacing = 22;

    /// <summary>The level's words, and the tapped ones over them.</summary>
    public static StartCrowd Of(StartState state, StartWordList list, double width, double height)
    {
        var layout = MountainLayout.For(state.WordCount, width, height, LargestSpacing);
        var tapped = state.Tapped.Select(list.Find).OfType<StartWord>().Select(word => word.Source).Order(StringComparer.Ordinal).ToArray();
        return new(layout.Radius * 2, Enumerable.Repeat(WordSources.List, Math.Max(0, layout.Points.Count - tapped.Length)).Concat(tapped)
            .Zip(layout.Points).GroupBy(dot => dot.First, dot => dot.Second).Select(dots => (dots.Key, PathOf(dots))).ToArray());
    }

    private static string PathOf(IEnumerable<MountainPoint> points)
    {
        var path = new StringBuilder();
        foreach (var point in points)
            path.Append(CultureInfo.InvariantCulture, $"M{point.X:0.#} {point.Y:0.#}h.01");
        return path.ToString();
    }
}
