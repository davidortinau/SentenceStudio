using System.Text.RegularExpressions;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Issue #640: Word Association's Next / Finish round button is given the row's leftover width
/// ahead of the position beside it (layout priority) at every system text size. A size test with
/// a fixed width kept it on one line only up to the default size, and above it the row's equal
/// shares wrapped "Finish round" while the position had room to spare.
/// </summary>
public sealed class NativeWordAssociationAdvanceButtonTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }

    private static string InputBarSource()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SentenceStudio.Native.iOS", "Views", "Activities",
            "WordAssociationComponent.cs"));
        var start = source.IndexOf("private Surface InputBar(", StringComparison.Ordinal);
        var end = source.IndexOf("private void AddClue()", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "InputBar not found in WordAssociationComponent.cs.");
        return source[start..end];
    }

    [Fact]
    public void AdvanceButton_TakesLayoutPriorityAtEveryTextSize()
    {
        var bar = InputBarSource();

        // Next and Finish round are the two buttons the bar builds for the advance slot.
        Assert.Equal(2, Regex.Matches(bar, @"layoutPriority:\s*1").Count);
    }

    [Fact]
    public void Position_KeepsItsOwnWidthBesideThePriorityButton()
    {
        var bar = InputBarSource();
        var start = bar.IndexOf("new Surface(NativeWordAssociationAccess.Position + \".frame\")", StringComparison.Ordinal);
        Assert.True(start >= 0, "The position frame is not in InputBar.");
        var frame = bar[start..bar.IndexOf("Children =", start, StringComparison.Ordinal)];

        // Without it, Finish round's priority squeezed "5 / 5" to one character per line at
        // Accessibility5 on an iPhone 17e simulator.
        Assert.Contains("FixedWidth = true", frame);
    }

    [Fact]
    public void AdvanceButton_IsNotFixedWidthAtAnyTextSize()
    {
        var bar = InputBarSource();

        Assert.DoesNotContain("fixedWidth", bar);
        Assert.DoesNotContain("DynamicType", bar);
    }
}
