using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Issue 701: the quiz summary's footer (Views/Activities/QuizComponent.cs, Summary).
public sealed class NativeQuizSummaryFooterContractTests
{
    // At the ordinary text sizes Continue quiz and Done share one row on any screen. The width
    // alone cannot decide that: a phone's text-scaled width is under the 568 points the row
    // asks for, so a width-only rule stacks the two on every phone.
    [Theory]
    [InlineData(375d)]
    [InlineData(402d)]
    public void QuizSummary_AtOrdinaryTextSizes_PutsContinueAndDoneSideBySideOnAPhone(double phone)
    {
        Assert.True(NativeAdaptiveLayout.EffectiveWidth(phone, 1.0) < 568,
            "A phone is now wide enough for the width rule; this test no longer shows issue 701.");
        var summary = Summary();
        var decision = SourceSlice.Between(summary, "var sideBySide =", "Element row = sideBySide");
        Assert.Contains("style.DynamicType < AccessibilityDynamicType", decision);
        Assert.Contains("Axis = \"horizontal\"", summary);
        Assert.Contains("Spacing = LayoutMetrics.ItemGap", summary);
    }

    // No strip between the divider and the buttons: the footer stacks them with no spacing
    // and the bar under the divider is painted.
    [Fact]
    public void QuizSummary_Footer_HasNoGapBetweenDividerAndButtons()
    {
        var footer = SourceSlice.Between(Summary(), "return new VStack(\"native.quiz.summary.footer\")",
            "AppStyle.CenteredRow(\"native.quiz.summary.actions.frame\"");
        Assert.Contains("Spacing = 0", footer);
        Assert.Contains("new Divider(\"native.quiz.summary.footer.divider\")", footer);
        Assert.Contains("ActivityParts.DockedBar(\"native.quiz.summary.bar\"", footer);
        var bar = SourceSlice.Between(Source("Views/Activities/ActivityParts.cs"),
            "internal static Surface DockedBar(", "/// <summary>Source MessageBanners");
        Assert.Contains("FillLight = (fill ?? AppColors.Page).Light", bar);
    }

    // Issue 788: at accessibility text sizes the one-line row left the meaning a letter of
    // width. The word and arrow keep a line, the meaning wraps by word beneath them; the
    // ordinary sizes keep the single row.
    [Fact]
    public void QuizSummary_ResultRow_AtAccessibilityTextSizes_StacksTheMeaningUnderTheWord()
    {
        var rows = SourceSlice.Between(Summary(), "var results = state.Results", "items.Add(style.Card(NativeAccess.QuizSummary,");
        var decision = SourceSlice.Between(rows, "Children = style.DynamicType", ": [statusSymbol");
        Assert.Contains("style.DynamicType >= AccessibilityDynamicType", decision);
        Assert.Contains("Children = [word, arrow]", decision);
        Assert.Contains("meaning]", decision);
        Assert.Contains("FlexibleWidth = true", decision);
        Assert.Contains(": [statusSymbol, word, arrow, meaning]", rows);
    }

    // Issue 801: four stat columns in one row left each label a quarter of the width, and at
    // accessibility text sizes "Correct" broke mid-word. Each stat takes its own line there; the
    // ordinary sizes keep the row.
    [Fact]
    public void QuizSummary_Stats_AtAccessibilityTextSizes_StackSoEachLabelKeepsItsWidth()
    {
        var stats = SourceSlice.Between(Summary(), "Element[] stats", "if (state.NoWordsLeft)");
        var decision = SourceSlice.Between(stats, "summary.Add(style.DynamicType", ": new HStack(\"native.quiz.summary.stats\")");
        Assert.Contains("style.DynamicType >= AccessibilityDynamicType", decision);
        Assert.Contains("new Surface(\"native.quiz.summary.stats\")", decision);
        Assert.Contains("Children = stats", decision);
        Assert.Contains(": new HStack(\"native.quiz.summary.stats\") { Children = stats }", stats);
    }

    private static string Summary() => SourceSlice.Between(Source("Views/Activities/QuizComponent.cs"),
        "private Element? Summary(List<Element> items, NativeQuizState state)", "private Surface Statistic(");

    private static string Source(string relative) => File.ReadAllText(Path.Combine(Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS")), relative));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
