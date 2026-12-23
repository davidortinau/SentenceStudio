using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// The Guided card's lightbulb and vocabulary preview sat glyph to glyph, each a plain button that
// takes taps only on its 18-point glyph. Each label is now framed to the full touch target inside
// its button, the two sit apart, and the skill row opens the plan's explanation.
public sealed class NativeGuidedCardHeaderContractTests
{
    [Fact]
    public void HeaderIcons_FrameTheFullTouchTargetInsideTheButton()
    {
        var glyph = SourceSlice.Between(Board(), "private static Element HeaderGlyph(",
            "private static ActionButton GuidedCollapsed(");
        Assert.Contains(
            ".Frame(minWidth: LayoutMetrics.MinimumTouchHeight, minHeight: LayoutMetrics.MinimumTouchHeight)", glyph);
        Assert.Contains(".ContentShape(Shape.Rectangle)", glyph);
        var explain = SourceSlice.Between(Board(), "IEnumerable<Element> ExplainButton(",
            "private static Element ExplanationPanel(");
        var preview = SourceSlice.Between(Board(), "IEnumerable<Element> PreviewButton(",
            "private static Element HeaderGlyph(");
        foreach (var button in new[] { explain, preview })
        {
            Assert.Contains("Style = \"plain\"", button);
            Assert.Contains("Children = [HeaderGlyph(", button);
        }
    }

    [Fact]
    public void HeaderIcons_SitApartInTheirOwnRow()
    {
        var actions = SourceSlice.Between(Board(), "new Surface(key + \".top.actions\")", "switch (state.Phase)");
        Assert.Contains("Spacing = LayoutMetrics.ItemGap", actions);
        Assert.Contains("ExplainButton(controller, explanation)", actions);
        Assert.Contains("PreviewButton(controller, state)", actions);
    }

    [Fact]
    public void SkillRow_OpensThePlansExplanation_OnlyWhenThereIsOne()
    {
        var row = SourceSlice.Between(Board(), "private static ActionButton SkillRow(", "private static string? SkillTitle(");
        Assert.Contains("Action = controller.OpenPlanExplanation", row);
        Assert.Contains("MinHeight = LayoutMetrics.MinimumTouchHeight,",
            SourceSlice.Between(row, "new Surface(key + \".content\")", "new Surface(key + \".lines\")"));
        Assert.Contains("}).ContentShape(Shape.Rectangle),", row);
        var placed = SourceSlice.Between(Board(), "if (SkillTitle(state, content.SkillId) is { } skill)",
            "if (state.RefusedCard is { } refused)");
        Assert.Contains("explanation is not null", placed);
        Assert.DoesNotContain("OpenSkillFromStudy", Board());
    }

    private static string Board() => File.ReadAllText(Path.Combine(Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS")),
        "Views/Dashboard/StudyBoardComponent.cs"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
