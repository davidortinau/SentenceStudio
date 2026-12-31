using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Translation screen (AndroidSliceShell.Translation.Compose.cs). The Compose shell cannot be loaded off a device,
/// so its source is pinned; the rules are the shared presenter's, with tests of their own.
/// </summary>
public sealed class AndroidTranslationScreenContractTests
{
    // The keyboard comes with the line, not with the tiles; going back to typing brings it again.
    [Fact]
    public void TheTilesDoNotBringTheKeyboard()
    {
        Assert.Contains("palette, keyboard: !state.ShowsBlocks)", Translation);
        var line = Source("TypingLine.Compose");
        Assert.Contains("if (enabled && keyboard)", line);
        // Another field, so that the one that had the keyboard does not keep it.
        Assert.Contains("return again || !keyboard ? new Column", line);
    }

    // Used is said and has a dashed line: not colour alone.
    [Fact]
    public void AUsedTileSaysSo_AndCanStillBeTapped()
    {
        Assert.Contains("tile.Used ? TranslationWords.Sentence.Format(\"Translation_TileUsed\", tile.Text) : tile.Text", Translation);
        Assert.Contains("presenter.UseBlockAsync(tile.Index, token)), tile.Used)", Translation);
        Assert.Contains("dashed: chip.Used", Source("WordChips.Compose"));
    }

    // Typing a tile's word on the line uses the tile; every other letter redraws nothing but the buttons.
    [Fact]
    public void WhatIsTypedUsesTheTiles() =>
        Assert.Contains("typed.Tiles.SequenceEqual(Translation.Tiles)", SourceSlice.Between(Translation, "private void TranslationTyped()", "// ---- The screen"));

    // Without arrows this is the only way past a sentence that will not come, or cannot be checked offline.
    [Fact]
    public void ASentenceCanBeSkipped_AndNothingElsePassesIt()
    {
        var buttons = SourceSlice.From(Translation, "private List<ComposableNode> TranslationButtons(");
        Assert.Matches(@"if \(state\.GradeFailed && state\.CanGrade\)\s+return alone \? \[check\] : ActivityPair\(TranslationScreen, Skip\(\), check\);", buttons);
        Assert.Contains("var main = state.CanSkip ? Skip() : check;", buttons);
        Assert.DoesNotContain("KeyboardArrow", Translation);
        Assert.DoesNotContain("PreviousAsync", Translation);
    }

    // The wait for the AI is on the panel that then says what is to be translated.
    [Fact]
    public void TheWaitSaysWhatIsBeingWritten() =>
        Assert.Contains("\"Sentence_Making\", NativeTranslationPresenter.SentenceCount", Translation);

    [Fact]
    public void AGradedSentenceLeadsToTheStudyTimeOffer() =>
        Assert.Contains("NotePractice(!translation.Sentences.IsEmpty, translation.Phase == NativePhase.Summary);", Source("StudyTime"));

    private static string Translation => Source("Translation.Compose");

    private static string Source(string part) => File.ReadAllText(Path.Combine(typeof(AndroidTranslationScreenContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, $"AndroidSliceShell.{part}.cs")).ReplaceLineEndings("\n");
}
