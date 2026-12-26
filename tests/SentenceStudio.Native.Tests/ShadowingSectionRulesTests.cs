using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>The shared section and loop rules every Shadowing client uses.</summary>
public sealed class ShadowingSectionRulesTests
{
    [Fact]
    public void Begin_PutsAAtThePlayheadAndBAtTheEndOrAAtTheStartNearTheEnd()
    {
        Assert.Equal((0.25, 1.0), ShadowingSectionRules.Begin(0.25, 4));
        // 0.2 s before the end of a 4 s clip is within 0.3 s of it.
        Assert.Equal((0.0, 1.0), ShadowingSectionRules.Begin(0.95, 4));
    }

    [Fact]
    public void Markers_NeverCrossOrComeCloserThanTheMinimum()
    {
        // 0.3 s of a 3 s clip is 0.1.
        Assert.Equal(0.4, ShadowingSectionRules.ClampStart(0.45, 0.5, 3), 6);
        Assert.Equal(0.6, ShadowingSectionRules.ClampEnd(0.55, 0.5, 3), 6);
        Assert.Equal(0, ShadowingSectionRules.ClampStart(-1, 0.5, 3));
        Assert.Equal(1, ShadowingSectionRules.ClampEnd(2, 0.5, 3));
    }

    [Theory]
    [InlineData(0.1, ShadowingWaveformTapKind.MoveStart)]
    [InlineData(0.5, ShadowingWaveformTapKind.Seek)]
    [InlineData(0.9, ShadowingWaveformTapKind.MoveEnd)]
    public void Tap_InsideSeeksAndOutsideMovesTheNearerMarker(double fraction, ShadowingWaveformTapKind kind) =>
        Assert.Equal(kind, ShadowingSectionRules.Tap(fraction, 0.3, 0.7).Kind);

    [Fact]
    public void PlayFrom_StartsAtAOutsideTheSectionOrAtItsEnd()
    {
        Assert.Equal(0.3, ShadowingSectionRules.PlayFrom(0.1, 0.3, 0.7, 4));
        Assert.Equal(0.5, ShadowingSectionRules.PlayFrom(0.5, 0.3, 0.7, 4));
        Assert.Equal(0.3, ShadowingSectionRules.PlayFrom(0.7, 0.3, 0.7, 4));
        Assert.Equal(0.3, ShadowingSectionRules.PlayFrom(0.9, 0.3, 0.7, 4));
    }

    [Fact]
    public void NextPause_CyclesThroughTheSteps()
    {
        Assert.Equal(1.5, ShadowingSectionRules.NextPause(1));
        Assert.Equal(0, ShadowingSectionRules.NextPause(2));
        Assert.Equal(0.5, ShadowingSectionRules.NextPause(0));
    }

    [Fact]
    public void ClipsShorterThanTheSectionMinimum_AllowOnlyLoop()
    {
        Assert.False(ShadowingSectionRules.AllowsSection(0.5));
        Assert.True(ShadowingSectionRules.AllowsSection(0.6));
    }

    [Fact]
    public void PlayedBars_WithoutASectionFollowTheSourceRule()
    {
        for (var bar = 0; bar < NativeShadowingWaveform.BarCount; bar++)
            foreach (var position in new[] { 0, 0.25, 0.5, 1 })
                Assert.Equal(NativeShadowingWaveform.IsPlayed(bar, position),
                    ShadowingSectionRules.IsBarPlayed(bar, NativeShadowingWaveform.BarCount, 0, position));
        // With a section, bars before A are not played.
        Assert.False(ShadowingSectionRules.IsBarPlayed(10, 80, 0.5, 0.75));
        Assert.True(ShadowingSectionRules.IsBarPlayed(45, 80, 0.5, 0.75));
    }

    [Fact]
    public void NormalizeBars_ScalesToTheLoudestAndRefusesSilence()
    {
        Assert.Equal([1f, 0.5f, 0f], ShadowingSectionRules.NormalizeBars([0.4f, 0.2f, 0f]));
        Assert.Null(ShadowingSectionRules.NormalizeBars([0f, 0f]));
    }
}
