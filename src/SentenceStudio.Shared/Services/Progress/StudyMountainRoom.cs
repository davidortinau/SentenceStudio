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
}
