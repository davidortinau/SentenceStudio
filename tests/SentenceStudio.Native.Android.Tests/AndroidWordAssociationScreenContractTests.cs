using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Word Association screen (AndroidSliceShell.WordAssociation.Compose.cs). The Compose shell cannot be loaded off a device,
/// so its source is pinned; the rules are the shared presenter's, with tests of their own.
/// </summary>
public sealed class AndroidWordAssociationScreenContractTests
{
    [Fact]
    public void ReturnAddsAnAnswer_AndCheckCountsTheOneBeingTyped()
    {
        Assert.Contains("enabled: !state.IsGrading, dp, AssociationTyped, AddAssociation, palette)", Association);
        Assert.Contains("private void AddAssociation() => AssociationCommand((presenter, token) => presenter.AddClueAsync(token));", Association);
        Assert.Contains("FollowingButtons(() => [AssociationMain(state with { Draft = _associationLine.Text })])", Association);
        Assert.Contains("AssociationWords.Check(waiting)", Association);
    }

    // One main button: check, skip while nothing is written, or go on.
    [Fact]
    public void TheMainButtonIsCheckSkipOrNext()
    {
        var main = SourceSlice.Between(Association, "private ComposableNode AssociationMain(", "private ComposableNode NextAssociation(");
        Assert.True(main.IndexOf("IsGrading: true", StringComparison.Ordinal) < main.IndexOf("WaitingCount: > 0", StringComparison.Ordinal));
        Assert.True(main.IndexOf("WaitingCount: > 0", StringComparison.Ordinal) < main.IndexOf("CanSkip: true", StringComparison.Ordinal));
        Assert.Contains("state.IsLastWord ? \"WordAssoc_SeeResult\" : \"WordAssoc_NextWord\"", Association);
        Assert.DoesNotContain("KeyboardArrow", Association);
    }

    // Related or not is a mark and words as well as a colour, and a row is one element to TalkBack.
    [Fact]
    public void ACheckedAnswerIsReadAsOne_AndDoesNotRelyOnColour()
    {
        var row = SourceSlice.Between(Association, "private ComposableNode AssociationRow(", "// ---- The end of the round");
        Assert.Contains("ClearAndSetSemantics(line.Said)", row);
        Assert.Contains("line.IsRelated ? Icons.Default.Check : Icons.Default.Close", row);
        Assert.Contains("AssociationWords.PointCount(line.Points)", row);
    }

    [Fact]
    public void AnAddedAnswerCanBeTakenAway() =>
        Assert.Contains("AssociationWords.Answers.Format(\"WordAssoc_Remove\", clue.Text), () => AssociationCommand((presenter, token) => presenter.RemoveClueAsync(clue.Index, token)), Removes: true", Association);

    private static string Association => Source("WordAssociation.Compose");

    private static string Source(string part) => File.ReadAllText(Path.Combine(typeof(AndroidWordAssociationScreenContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, $"AndroidSliceShell.{part}.cs")).ReplaceLineEndings("\n");
}
