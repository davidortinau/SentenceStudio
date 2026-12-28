using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidShadowingSeekTests
{
    private static string Screen() => File.ReadAllText(Path.Combine(
        Path.GetFullPath(typeof(AndroidShadowingSeekTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!),
        "AndroidSliceShell.Shadowing.Compose.cs"));

    [Fact]
    public void TouchOnTheWaveformSeeksThePlayHeadThroughTheSharedPresenter()
    {
        var screen = Screen();
        Assert.Contains(".DetectTapGestures(", screen);
        // With a section the same touch moves a marker, so the presenter decides.
        Assert.Contains("presenter.TapWaveformAsync(", screen);
        Assert.Contains("NativeShadowingAccess.Seek", screen);
        // Offsets are pixels and the layout width is dp: the fraction needs the density.
        Assert.Contains("DisplayMetrics?.Density", screen);
    }

    // Issue 497 review: a pointer gesture alone leaves the control out of TalkBack's reach.
    [Fact]
    public void WaveformIsOneAdjustableControlWithItsRangeValueAndSetProgressAction()
    {
        var screen = Screen();
        Assert.Contains("semantics.Progress(", screen);
        Assert.Contains("new FloatRange(0f, 1f)", screen);
        Assert.Contains("NativeShadowingWaveform.AdjustStepCount", screen);
        Assert.Contains("semantics.StateDescription(seekValue)", screen);
        Assert.Contains("NativeShadowingWaveform.PositionValue(state)", screen);
        // The action is the same shared seek the touch uses.
        Assert.Contains("presenter.SeekAsync(Math.Clamp(value, 0f, 1f), token)", screen);
    }

    // Seen on the emulator: a wrapped 30 sp Korean sentence drew its lines over each other.
    [Fact]
    public void TheSentenceHasALineHeightForItsSize()
    {
        var screen = Screen();
        Assert.Matches(@"FontSize = new Sp\(30\),(\s*//[^\n]*\n)+\s*LineHeight = new Sp\(48\),", screen);
    }

    [Fact]
    public void WordsMarkersAndControlsAreNamedAdjustableAndHaveStableIds()
    {
        var screen = Screen();
        foreach (var id in new[] { "Word(index)", "SectionStart", "SectionEnd", "Section,", "Loop,", "LoopPause", "Controls" })
            Assert.Contains("NativeShadowingAccess." + id, screen);
        Assert.Contains("presenter.TapWordAsync(index, token)", screen);
        Assert.Contains("AdjustShadowingMarker(start, at)", screen);
        // Sideways drags only: a vertical swipe on a marker belongs to the page. The press starts a new drag.
        Assert.Contains("Orientation.Horizontal", screen);
        Assert.Contains("onPress: _ => EndShadowingMarkerDrag(start)", screen);
        Assert.DoesNotContain("DetectDragGestures", screen);
    }

    // PR 923 review: a clip too short for a section only faded its button. The facade has no "disabled"
    // marker of its own, so the tile has to be a Material button that is given the state.
    [Fact]
    public void AControlThatCannotBeUsedIsADisabledButtonNotOnlyAFadedOne()
    {
        var screen = Screen();
        var from = screen.IndexOf("ComposableNode ShadowingTile(", StringComparison.Ordinal);
        var tile = screen[from..screen.IndexOf("ComposableNode ShadowingFooter(", from, StringComparison.Ordinal)];
        Assert.Contains("new TextButton(command, enabled)", tile);
        Assert.DoesNotContain(".Clickable(", tile);
        Assert.Contains("state.CanUseSection && !state.IsBuffering", screen);
    }
}
