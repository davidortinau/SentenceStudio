using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// The Guided card's lightbulb and vocabulary preview sat glyph to glyph, each a plain button that
// takes taps only on its 18-point glyph. Each label is now framed to the full touch target inside
// its button, the two sit apart, and the skill row opens the skill's details in the same sheet.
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
    public void SkillRow_OpensTheSkillsDetails_InTheCardsSheet()
    {
        var row = SourceSlice.Between(Board(), "private static ActionButton SkillRow(", "private static string? SkillTitle(");
        Assert.Contains("Action = controller.OpenSkillDetails", row);
        Assert.Contains("MinHeight = LayoutMetrics.MinimumTouchHeight,",
            SourceSlice.Between(row, "new Surface(key + \".content\")", "new Surface(key + \".lines\")"));
        Assert.Contains("}).ContentShape(Shape.Rectangle),", row);
        Assert.DoesNotContain("OpenSkillFromStudy", Board());

        // One sheet shows either why this plan or the skill, whichever the learner opened.
        var sheet = SourceSlice.Between(Board(), "return new Sheet(key + \".explain.sheet\")", "Children = [card],");
        Assert.Contains("controller.SkillDetailsOpen && guidedSkill is not null", sheet);
        Assert.Contains("SkillPanel(style, guidedSkill)", sheet);
        var panel = SourceSlice.Between(Board(), "private static Element SkillPanel(", "private static Element Panel(");
        Assert.Contains("skill.Description", panel);
        Assert.Contains("Study_SkillNoDescription", panel);
    }

    private static string Board() => File.ReadAllText(Path.Combine(Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS")),
        "Views/Dashboard/StudyBoardComponent.cs"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
