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
        // A cancelled drag ends too, and a new one never starts from the last one's distance.
        Assert.Contains("onDragStart: _ => EndShadowingMarkerDrag(start)", screen);
        Assert.Contains("onDragCancel: () => EndShadowingMarkerDrag(start)", screen);
    }
}
