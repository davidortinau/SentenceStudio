using SentenceStudio.Native;

namespace SentenceStudio.Native.Tests;

public sealed class NativeShadowingWaveformFractionTests
{
    [Theory]
    [InlineData(540, 1080, 0.5)]
    [InlineData(0, 1080, 0)]
    [InlineData(1080, 1080, 1)]
    [InlineData(-4, 1080, 0)]
    [InlineData(1100, 1080, 1)]
    public void TouchOffsetOverRowWidthIsTheFractionOfTheClip(double x, double width, double expected) =>
        Assert.Equal(expected, NativeShadowingWaveform.FractionAt(x, width));

    [Theory]
    [InlineData(10, 0)]
    [InlineData(10, -5)]
    [InlineData(double.NaN, 100)]
    [InlineData(10, double.PositiveInfinity)]
    public void AnUnmeasuredRowOrBadOffsetSeeksNowhere(double x, double width) =>
        Assert.Null(NativeShadowingWaveform.FractionAt(x, width));
}
