using Microsoft.SwiftUI.Elements;

namespace SentenceStudio.Native.iOS.Controls;

/// <summary>
/// A piece of a page that is drawn again by itself, for what changes with the frames of a display: the page around
/// it stays as it is. The body's first element keeps its type and key.
/// </summary>
internal sealed class AppPart(Func<AppPart, Element> body) : Component
{
    /// <summary>Light or dark as the part is drawn; reading it draws the part again when that changes.</summary>
    internal ColorScheme Scheme => EnvironmentValue(EnvironmentValues.ColorScheme);

    protected override Element Body() => body(this);
}

/// <summary>The first child at its own size, and the others over it in the same bounds: nothing moves for them.</summary>
internal sealed record AppOverLayout : Layout
{
    internal static readonly AppOverLayout Instance = new();

    public override CoreGraphics.CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews) =>
        subviews.Count == 0 ? CoreGraphics.CGSize.Empty : subviews[0].SizeThatFits(proposal);

    public override void PlaceSubviews(CoreGraphics.CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        for (var index = 0; index < subviews.Count; index++)
            subviews[index].Place(new CoreGraphics.CGPoint(bounds.X, bounds.Y), UnitPoint.TopLeading, new ProposedViewSize(bounds.Width, bounds.Height));
    }
}
