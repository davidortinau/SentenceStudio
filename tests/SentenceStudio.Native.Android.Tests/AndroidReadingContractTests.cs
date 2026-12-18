using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Android Reading redesign follows iOS ReadingComponent through the shared presenter: the
/// blocks as structure, the line that follows the audio, the per-line translation under the
/// target text, the word panel beside the text or as a sheet that does not block it, and a
/// player whose speed reaches the audio.
/// </summary>
public sealed class AndroidReadingContractTests
{
    [Fact]
    public void TheTextIsDrawnAsBlocksInALazyListAndFollowsTheCurrentLine()
    {
        var page = Source("AndroidSliceShell.Reading.Compose.cs");
        var reader = SourceSlice.Between(page, "private ComposableNode ReadingReader(", "private async Task FollowReadingRowAsync(");
        Assert.Contains("new LazyColumn<AndroidReadingLayout.Row>(rows,", reader);
        Assert.Contains("composer.Effect((long)state.CurrentUnitIndex, cancellationToken =>", reader);
        Assert.Contains("AndroidReadingLayout.FollowedRow(state, rows)", reader);
        Assert.Contains("AndroidReadingLayout.PlayerCollapsed(_readingPlayerCollapsed,", reader);
        // The scroll that follows the audio is marked, so it does not fold the player.
        var follow = SourceSlice.Between(page, "private async Task FollowReadingRowAsync(", "private ComposableNode ReadingRow(");
        Assert.Contains("_readingFollowing = true;", follow);
        Assert.Contains("finally\n        {\n            _readingFollowing = false;", follow);
        var passage = Source("AndroidSliceShell.Reading.Passage.Compose.cs");
        Assert.Contains("block.Kind == ReadingBlockKind.Section\n            ? ReadingSection(", passage);
        Assert.Contains("presenter.PlayFromBlockAsync(blockIndex, token)", passage);
        Assert.Contains("presenter.JumpToSentenceAsync(sentenceIndex, token)", passage);
        // Markers are block labels: the old run of text that drew them as words is gone.
        Assert.DoesNotContain("token.IsMarker", passage);
    }

    [Fact]
    public void ATranslationIsAddedUnderTheWordsAndNeverReplacesThem()
    {
        var passage = Source("AndroidSliceShell.Reading.Passage.Compose.cs");
        var line = SourceSlice.Between(passage, "private ComposableNode ReadingLine(", "private ComposableNode ReadingSpeaker(");
        Assert.Contains("ReadingWords(block, state, palette, dialogue),\n        };\n"
            + "        if (ReadingTranslation(block, palette) is { } translation)\n            text.Add(translation);", line);
        Assert.Contains("presenter.ToggleBlockTranslationAsync(blockIndex, token)", passage);
        Assert.Contains("presenter.ToggleAllTranslationsAsync(token)", Source("AndroidSliceShell.Reading.Compose.cs"));
    }

    [Fact]
    public void TheWordPanelIsBesideTheTextOrAStandardSheetThatLeavesTheTextUsable()
    {
        var page = Source("AndroidSliceShell.Reading.Compose.cs");
        var reader = SourceSlice.Between(page, "private ComposableNode ReadingReader(", "private async Task FollowReadingRowAsync(");
        Assert.Contains("var wide = fold is not null || AndroidReadingLayout.IsSideBySide(width, WindowHeightDp, SmallestWidthDp);", reader);
        Assert.Contains("SmallestScreenWidthDp", Source("AndroidSliceShell.Window.cs"));
        Assert.Contains("ReadingSidePanel(state, palette, sideScroll, AndroidReadingLayout.PanelWidthDp(width))", reader);
        Assert.Contains("page.Add(ReadingWordSheet(panel, state, palette, sheetScroll));", reader);
        Assert.Contains("new BackHandler(", reader);
        var panel = Source("AndroidSliceShell.Reading.WordPanel.Compose.cs");
        // No modal sheet: no scrim, and the text above it still takes taps.
        Assert.DoesNotContain("ModalBottomSheet", panel);
        Assert.DoesNotContain("ModalBottomSheet", page);
        foreach (var part in new[]
                 {
                     "NativeReadingAccess.WordPanelHear", "NativeReadingAccess.WordPanelStage",
                     "NativeReadingAccess.WordPanelContext", "NativeReadingAccess.Lookups",
                     "presenter.SelectLookupAsync(position, token)", "presenter.HearWordAsync(token)",
                 })
            Assert.Contains(part, panel);
    }

    [Fact]
    public void ThePlayerAndTheBarHaveTheModeSpeedAndTextSize()
    {
        var player = Source("AndroidSliceShell.Reading.Player.Compose.cs");
        Assert.Contains("presenter.SetPlaybackModeAsync(mode, token)", player);
        Assert.Contains("presenter.SetPlaybackSpeedAsync(value, token)", player);
        Assert.Contains("if (collapsed)\n        {\n            surface.Add(new Box { Modifier.Padding(6), play });", player);
        var page = Source("AndroidSliceShell.Reading.Compose.cs");
        Assert.Contains("presenter.StepFontSizeAsync(-1, token)", page);
        Assert.Contains("presenter.StepFontSizeAsync(1, token)", page);
        // The shell's ScreenHeader bar, so Sam's entry joins these actions.
        Assert.Contains("if (ready && header is TopAppBar bar)\n            bar.Actions = ReadingToolbar(state, palette);", page);
    }

    [Fact]
    public void TheSpeedReachesTheAndroidPlayerAndAPausedPlayerStaysPaused()
    {
        var audio = Source("AndroidAudioPlayerFactory.cs");
        var rate = SourceSlice.Between(audio, "public bool TrySetPlaybackRate(double rate)", "private void ApplyRate()");
        Assert.Contains("_rate = (float)rate;", rate);
        Assert.Contains("if (_player.IsPlaying)\n                ApplyRate();", rate);
        Assert.Contains("new PlaybackParams().SetSpeed(_rate).SetPitch(1f)", audio);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidReadingContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
