using CoreGraphics;
using Microsoft.SwiftUI.Next.Elements;

namespace SentenceStudio.Native.iOS.Controls;

/// <summary>
/// Places children left to right and starts a new line when the next child does not fit (the source
/// ButtonGroup with wraps: true). Each child keeps its ideal size, up to the width; a line's children are
/// centered vertically in the line.
/// </summary>
internal sealed record AppFlowLayout(double Spacing, double LineSpacing) : Layout
{
    /// <summary>A flow container with the key as its accessibility identifier, as a SwiftUI container with
    /// <c>.accessibilityElement(children: .contain)</c>.</summary>
    internal static Element Make(string key, double spacing, double lineSpacing, Element[] children) =>
        new CustomLayout(key) { Layout = new AppFlowLayout(spacing, lineSpacing), Children = children }
            .AccessibilityElement(AccessibilityChildBehavior.Contain).AccessibilityIdentifier(key);

    private readonly record struct Line(int Start, int Count, double Width, double Height);

    private List<Line> Lines(double width, CGSize[] sizes)
    {
        var lines = new List<Line>();
        int start = 0, count = 0;
        double lineWidth = 0, lineHeight = 0;
        for (var index = 0; index < sizes.Length; index++)
        {
            var w = Math.Min((double)sizes[index].Width, width);
            if (count > 0 && lineWidth + Spacing + w > width)
            {
                lines.Add(new Line(start, count, lineWidth, lineHeight));
                start = index; count = 0; lineWidth = 0; lineHeight = 0;
            }
            lineWidth = count == 0 ? w : lineWidth + Spacing + w;
            lineHeight = Math.Max(lineHeight, (double)sizes[index].Height);
            count++;
        }
        if (count > 0)
            lines.Add(new Line(start, count, lineWidth, lineHeight));
        return lines;
    }

    private static CGSize[] Sizes(double width, LayoutSubviews subviews)
    {
        var proposal = new ProposedViewSize(double.IsFinite(width) ? width : null, null);
        var sizes = new CGSize[subviews.Count];
        for (var index = 0; index < sizes.Length; index++)
            sizes[index] = subviews[index].SizeThatFits(proposal);
        return sizes;
    }

    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var width = proposal.Width ?? double.PositiveInfinity;
        var lines = Lines(width, Sizes(width, subviews));
        var height = lines.Sum(line => line.Height) + LineSpacing * Math.Max(lines.Count - 1, 0);
        var used = lines.Count == 0 ? 0 : lines.Max(line => line.Width);
        return new CGSize(double.IsFinite(width) ? width : used, height);
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var width = (double)bounds.Width;
        var sizes = Sizes(width, subviews);
        var y = (double)bounds.Y;
        foreach (var line in Lines(width, sizes))
        {
            var x = (double)bounds.X;
            for (var index = line.Start; index < line.Start + line.Count; index++)
            {
                var w = Math.Min((double)sizes[index].Width, width);
                var h = (double)sizes[index].Height;
                subviews[index].Place(new CGPoint(x, y + (line.Height - h) / 2), UnitPoint.TopLeading,
                    new ProposedViewSize(w, h));
                x += w + Spacing;
            }
            y += line.Height + LineSpacing;
        }
    }
}
