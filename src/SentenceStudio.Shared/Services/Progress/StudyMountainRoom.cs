namespace SentenceStudio.Services.Progress;

/// <summary>The room for today's mountain on Study, the same on every client.</summary>
public static class StudyMountainRoom
{
    /// <summary>Less height than this, and today's mountain is not drawn.</summary>
    public const double MinHeight = 60;

    /// <summary>Above this text size a phone's header needs its whole row.</summary>
    public const double MaxTextScale = 1.3;

    /// <summary>The room a mountain keeps from the card over it and from the header's text beside it.</summary>
    public const double Gap = 16;

    /// <summary>
    /// The room for today's mountain under the cards of the focus column, or null. It takes what the cards
    /// leave of the page and no more, and is never higher than a mountain so wide can be: it stands at the
    /// bottom of the column, so no card moves for it.
    /// </summary>
    /// <param name="columnWidth">The focus column, or its side of a hinge.</param>
    /// <param name="columnHeight">The page's height without scrolling, or the half's.</param>
    /// <param name="usedHeight">What the header and the cards take of it.</param>
    public static (double Width, double Height)? UnderCards(double columnWidth, double columnHeight, double usedHeight)
    {
        var height = Math.Min(columnHeight - usedHeight - Gap, columnWidth * 0.866);
        return double.IsFinite(height) && height >= MinHeight && columnWidth >= MinHeight ? (columnWidth, height) : null;
    }

    /// <summary>A line of the header's text: where it ends, and its top and bottom from the text's own top.</summary>
    public sealed record Line(double Right, double Top, double Bottom);

    /// <summary>
    /// The room beside the header's text where the cards are stacked (a phone), or null: at most as high as
    /// the text, so the header does not grow for it.
    /// </summary>
    /// <param name="textWidth">The widest line of the header's text beside it.</param>
    public static (double Width, double Height)? BesideHeader(double rowWidth, double textWidth, double textHeight, double textScale)
    {
        var width = Math.Min(rowWidth - textWidth - Gap, textHeight / 0.866 * 1.5);
        return !(double.IsFinite(textScale) && textScale > MaxTextScale) && double.IsFinite(width) && width >= MinHeight
            && textHeight >= MinHeight ? (width, textHeight) : null;
    }

    /// <summary>Where one line of the header's text is long, a mountain this high beside the others is still worth it.</summary>
    public const double MinHeightBesideLines = 40;

    /// <summary>A room beside the header's text, from the text's top; <paramref name="Free"/> is how wide the row is free there.</summary>
    public sealed record Beside(double Width, double Height, double Top, double Free)
    {
        /// <summary>Lower than the text: there is no room for a line under the mountain.</summary>
        public bool IsLow => Height < MinHeight;
    }

    /// <summary>
    /// The room beside the header's text by its lines: beside all of them as <see cref="BesideHeader(double, double, double, double)"/>
    /// has it, also where the text is lower than that, or, where one is too long, as the counts are in Korean, over or under
    /// that one. The one that gives the largest mountain; null without room. Nothing moves for it.
    /// </summary>
    public static Beside? BesideHeader(double rowWidth, double textHeight, double textScale, IReadOnlyList<Line> lines)
    {
        if (lines.Count == 0)
            return null;
        static double Side(Beside? room) => room is null ? 0 : Math.Min(room.Width, room.Height / 0.866);
        var longest = lines.Max(line => line.Right);
        var best = BesideHeader(rowWidth, longest, textHeight, textScale) is { } whole
            ? new Beside(whole.Width, whole.Height, 0, rowWidth - longest - Gap) : null;
        if (best is not null || double.IsFinite(textScale) && textScale > MaxTextScale)
            return best;
        foreach (var line in lines)
        {
            // Beside them all, as on a first day whose header has two lines, or with a little air to the line that bounds it.
            foreach (var (top, bottom) in new[] { (0, textHeight), (0, line.Top - Gap / 4), (line.Bottom + Gap / 4, textHeight) })
            {
                var free = rowWidth - lines.Where(other => other.Top < bottom && other.Bottom > top).Select(other => other.Right).DefaultIfEmpty(0).Max() - Gap;
                var height = bottom - top;
                var room = new Beside(Math.Min(free, height / 0.866 * 1.5), height, top, free);
                if (height >= MinHeightBesideLines && Side(room) >= MinHeightBesideLines && Side(room) > Side(best))
                    best = room;
            }
        }
        return best;
    }
}
