using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Writing screen (AndroidSliceShell.Writing.Compose.cs) and what it shares with the other activities that grade a sentence. The Compose shell cannot be loaded off a device,
/// so its source is pinned; the rules are the shared presenter's, with tests of their own.
/// </summary>
public sealed class AndroidWritingScreenContractTests
{
    // The text of the field is replaced only when the presenter changed it by itself: any other time that
    // would take away the syllable that is being composed.
    [Fact]
    public void AKeystrokeNeverReplacesTheField()
    {
        var follow = SourceSlice.Between(Source("TypingLine.Compose"), "internal void Follow(", "internal void Clear(");
        Assert.Matches(@"if \(string\.Equals\(presented, _given, StringComparison\.Ordinal\)\)\s+return;", follow);
        foreach (var part in new[] { "Writing", "Translation", "WordAssociation", "Scene" })
        {
            var source = Source(part + ".Compose");
            Assert.Contains("Line.Follow(state.", source);
            Assert.DoesNotContain("new TextFieldValue", source);
            Assert.DoesNotContain("NewTextFieldValue", source);
            // What is drawn is the presenter's state as it is now, not a published one that is behind the field.
            Assert.Contains("presenter.State is not { Destination: NativeDestination.Activity } state", source);
        }
    }

    // Grading takes seconds: it must not take the busy gate, which disables Back.
    [Fact]
    public void CommandsStayOffTheBusyGate()
    {
        var run = SourceSlice.Between(Source("ActivityScreen.Compose"), "private async Task RunActivityAsync(", "// ---- Chapters");
        Assert.DoesNotContain("Execute(", run);
        Assert.DoesNotContain("Busy", run);
        foreach (var part in new[] { "Writing", "Translation", "WordAssociation", "Scene" })
            Assert.Contains("_ = RunActivityAsync(token => command(presenter, token)", Source(part + ".Compose"));
    }

    [Fact]
    public void TheWordsTheLineAndTheButtonsAreThere_AndTheOldCardIsNot()
    {
        Assert.Contains("wraps: true, again: false,\n            enabled: !state.IsGrading, dp, WritingTyped, GradeWriting", Writing);
        Assert.Contains("presenter.UseBlockAsync(block.Index, token)", Writing);
        Assert.Contains("NativeWritingAccess.Shuffle, WritingWords[\"Writing_OtherWords\"]", Writing);
        Assert.DoesNotContain("OutlinedTextField", Writing);
        Assert.DoesNotContain("Card(", Writing);
        Assert.DoesNotContain("AverageAccuracy", Writing);
    }

    // The meaning is of the sentence it was asked for, so the page is drawn again once it no longer is.
    [Fact]
    public void ChangingTheSentenceTakesItsMeaningAway() =>
        Assert.Matches(@"if \(Writing\.Meaning is not null && presenter\.State\.Meaning is null\)\s+Publish\(", Writing);

    [Fact]
    public void FinishIsThereFromTheThirdSentenceOn()
    {
        Assert.Contains("state.CanEndSession ? ActivityPair(WritingScreen, FinishWriting(), another) : [another]", Writing);
        Assert.Matches(@"if \(state\.CanEndSession && string\.IsNullOrWhiteSpace\(state\.Draft\)\)\s+return ActivityPair\(WritingScreen, FinishWriting\(\), check\);", Writing);
    }

    // The caption over the line goes when the keyboard comes; if its place went too, the field would be
    // another one and lose the keyboard that just came.
    [Fact]
    public void TheFieldStaysTheSameOneWhenItsCaptionGoes() =>
        Assert.Contains("new Box { bare ? new Box() : new Box {", SourceSlice.Between(Source("TypingLine.Compose"), "private ComposableNode LabelledLine(", "private static void TypeOnLine("));

    // At a large text size two buttons one above the other would leave the line no room over the keyboard.
    [Fact]
    public void AtLargeTextOnlyTheMainButtonStaysUnderTheLine()
    {
        Assert.Contains("page.Main is { } main && ActivityStacks && height <", Source("ActivityScreen.Compose"));
        foreach (var part in new[] { "Writing", "Translation", "Scene" })
            Assert.Contains("alone: true)", Source(part + ".Compose"));
    }

    // TalkBack: the feedback is said whole at its title, and each sentence of the finish is one element.
    [Fact]
    public void FeedbackAndTheRowsOfTheFinishAreEachReadAsOne()
    {
        var parts = Source("SentenceParts.Compose");
        Assert.Contains("semantics.Heading().ContentDescription(said.Spoken)", parts);
        Assert.Contains("TestTag(row).ClearAndSetSemantics(SaidInTurn(line.Text, line.Meaning, line.Wrote))", parts);
        Assert.Contains("TestTag(key).ClearAndSetSemantics(", parts);
    }

    private static string Writing => Source("Writing.Compose");

    private static string Source(string part) => File.ReadAllText(Path.Combine(typeof(AndroidWritingScreenContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, $"AndroidSliceShell.{part}.cs")).ReplaceLineEndings("\n");
}
