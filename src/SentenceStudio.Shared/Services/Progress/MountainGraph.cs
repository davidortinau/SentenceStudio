namespace SentenceStudio.Services.Progress;

/// <summary>
/// The graph of words met and known under the mountain over time, which is also its slider: where a week and a
/// count are in a room, which week a touch means, and which weeks have their date under it.
/// </summary>
public sealed class MountainGraph(MountainTimeline timeline, double width, double height)
{
    /// <summary>In a history longer than this many weeks a date needs its year.</summary>
    internal const int LongHistory = 56;

    /// <summary>The room the handle needs at the ends and over the highest point.</summary>
    public const double Edge = 11;

    /// <summary>The line both areas stand on.</summary>
    public double Ground => height - 2;

    public double X(int week) => Edge + (timeline.Last == 0 ? 0 : (double)week / timeline.Last * (width - Edge * 2));

    public double Y(int words) => Ground - (double)words / Math.Max(1, timeline.Weeks[^1].Met) * (Ground - Edge);

    /// <summary>The week at a place across the graph.</summary>
    public int WeekAt(double x) => width <= Edge * 2 ? 0
        : (int)Math.Round(Math.Clamp((x - Edge) / (width - Edge * 2), 0, 1) * timeline.Last);

    /// <summary>The weeks whose date stands under the graph, evenly apart: as many as have room, today the last one.</summary>
    /// <param name="textSize">The size of the dates' text, in the unit of the width.</param>
    public IReadOnlyList<int> Dates(double textSize)
    {
        var room = (int)(width / (textSize * (timeline.Last > LongHistory ? 6.5 : 4)));
        var many = Math.Max(1, Math.Min(timeline.Last, room));
        return many == 1 ? [timeline.Last] : [.. Enumerable.Range(0, many).Select(at => (int)Math.Round((double)at * timeline.Last / (many - 1)))];
    }
}
