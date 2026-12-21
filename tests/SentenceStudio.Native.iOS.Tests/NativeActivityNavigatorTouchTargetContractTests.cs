using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Issue 890: the previous / next chevrons under Translate and Cloze often did not respond.
// They are plain-style buttons, which take taps only on their label; the 44-point minimum was
// framed outside the button, so only the chevron glyph itself answered a tap.
public sealed class NativeActivityNavigatorTouchTargetContractTests
{
    [Fact]
    public void Navigator_PlainChevron_FramesTheFullTouchTargetInsideTheButton()
    {
        var chevron = SourceSlice.Between(Navigator(), "ActionButton Chevron(", "return new Surface(key)");
        Assert.Contains("Style = bordered ? \"bordered\" : \"plain\"", chevron);
        // A custom label is what the button hit-tests; it must carry the minimum width and
        // height and a rectangle content shape, not only the glyph.
        var label = SourceSlice.Between(chevron, "Children = bordered ? [] :", "};");
        Assert.Contains(
            ".Frame(minWidth: LayoutMetrics.MinimumTouchHeight, minHeight: LayoutMetrics.MinimumTouchHeight)",
            label);
        Assert.Contains(".ContentShape(Shape.Rectangle)", label);
    }

    [Fact]
    public void ActionButton_CustomLabel_IsTheButtonsLabel()
    {
        // The fix relies on a custom label (Children) going inside the Button, which is the
        // hit-tested area, rather than the outer box frame.
        var system = SourceSlice.Between(Source("Controls/AppCompositions.cs"), "private Element SystemButton()",
            "SystemImage = Symbol,");
        Assert.Contains("if (FullWidth || Children.Length > 0 || labelMinHeight > 0)", system);
        Assert.Contains("Children = [label]", system);
    }

    private static string Navigator() => SourceSlice.Between(Source("Views/Activities/ActivityParts.cs"),
        "internal static Surface Navigator(", "internal static Surface BusyButton(");

    private static string Source(string relative) => File.ReadAllText(Path.Combine(Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS")), relative));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
