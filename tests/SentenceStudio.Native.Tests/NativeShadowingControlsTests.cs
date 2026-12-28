using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

public sealed class NativeShadowingControlsTests
{
    private static string Text(string key) => key switch
    {
        NativeShadowingText.Section => "Section",
        NativeShadowingText.SectionRange => "{0} to {1}",
        NativeShadowingText.SecondsShort => "{0}s",
        NativeShadowingText.LoopPause => "Pause between repeats",
        NativeShadowingText.OneSecond => "1 second",
        NativeShadowingText.Seconds => "{0} seconds",
        NativeShadowingText.SectionStart => "Section start",
        _ => key,
    };

    private static NativeShadowingState State(double start = 0.25, double end = 0.5) =>
        new(NativePhase.Ready, HasAudio: true, DurationSeconds: 4, SectionOn: true,
            SectionStart: start, SectionEnd: end, LoopOn: true, LoopPauseSeconds: 1.5);

    [Fact]
    public void Labels_NameTheRangeThePauseAndTheMarkers()
    {
        var state = State();
        Assert.Equal("0:01.0 \u2013 0:02.0", NativeShadowingControls.SectionRange(state));
        Assert.Equal("Section, 0:01.0 to 0:02.0", NativeShadowingControls.SectionLabel(state, Text));
        Assert.Equal("Section", NativeShadowingControls.SectionLabel(state with { SectionOn = false }, Text));
        Assert.Equal("1.5s", NativeShadowingControls.PauseChip(state, Text));
        Assert.Equal("Pause between repeats, 1.5 seconds", NativeShadowingControls.PauseLabel(state, Text));
        Assert.Equal("Section start", NativeShadowingControls.MarkerLabel(start: true, Text));
        Assert.Equal("1 second", NativeShadowingControls.MarkerValue(state, start: true, Text));
        Assert.Equal("2 seconds", NativeShadowingControls.MarkerValue(state, start: false, Text));
        // Cut, not rounded, as the times beside it are.
        Assert.Equal("2.7 seconds", NativeShadowingControls.SpokenSeconds(2.79, Text));
    }

    [Fact]
    public void StepMarker_GoesATenthOfASecondWithoutTimingsAndToAWordEdgeWithThem()
    {
        var state = State();
        Assert.Equal(0.275, NativeShadowingControls.StepMarker(state, start: true, later: true), 6);
        Assert.Equal(0.475, NativeShadowingControls.StepMarker(state, start: false, later: false), 6);

        var timed = state with { Words = [new("가", 0.1, 0.3), new("나", 0.4, 0.6)] };
        Assert.Equal(ShadowingSectionRules.StepToWord(0.25, timed.Words, start: true, later: true, 4),
            NativeShadowingControls.StepMarker(timed, start: true, later: true));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.4, 0.45)]
    [InlineData(0, 0.05)]
    [InlineData(0.95, 1)]
    public void MarkerArea_KeepsEachLineInItsAreaAndTheTwoApart(double start, double end)
    {
        const float bars = 320, inset = 4, width = 48;
        var a = NativeShadowingWaveform.MarkerArea(start, end, isStart: true, bars, inset, width);
        var b = NativeShadowingWaveform.MarkerArea(start, end, isStart: false, bars, inset, width);

        Assert.InRange(a.Left, 0, bars + 2 * inset);
        Assert.True(b.Left + b.Width <= bars + 2 * inset + 0.01f);
        Assert.True(a.Left + a.Width <= b.Left + 0.01f, "the areas overlap");
        Assert.Equal(inset + start * bars, a.Left + a.Line, 2);
        Assert.Equal(inset + end * bars, b.Left + b.Line, 2);
        Assert.InRange(a.Line, 0, a.Width);
        Assert.InRange(b.Line, 0, b.Width);
    }

    [Fact]
    public async Task MarkerMoves_ApplyOneAtATimeAndKeepOnlyTheNewestWaiting()
    {
        var applied = new List<(bool, double)>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var last = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var moves = new NativeShadowingMarkerMoves(async (start, fraction) =>
        {
            applied.Add((start, fraction));
            if (applied.Count == 1)
                await first.Task;
            else
                last.SetResult();
        });

        moves.Drag(true, 0.2, 0.1);
        moves.Drag(true, 0.25, 0.2);
        moves.Drag(true, 0.25, 0.3);
        moves.Move(true, double.NaN);
        first.SetResult();
        await last.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, applied.Count);
        Assert.Equal(0.3, applied[0].Item2, 6);
        Assert.Equal(0.5, applied[1].Item2, 6);
    }
}
