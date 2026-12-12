using System.Runtime.CompilerServices;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeStylingContractTests
{
    [Fact]
    public void PhoneInsetsAndTouchSizes_AreTheOriginalCssValues()
    {
        Assert.Equal(12, LayoutMetrics.PhoneGutter);
        Assert.Equal(12, LayoutMetrics.PageGap);
        Assert.Equal(20, LayoutMetrics.SectionGap);
        Assert.Equal(8, LayoutMetrics.ItemGap);
        Assert.Equal(16, LayoutMetrics.CardInset);
        Assert.Equal(16, LayoutMetrics.AuthOuterInset);
        Assert.Equal(24, LayoutMetrics.LargeCardInset);
        Assert.Equal(44, LayoutMetrics.MinimumTouchHeight);
    }

    [Theory]
    [InlineData(402, 12)]
    [InlineData(767, 12)]
    [InlineData(768, 16)]
    public void ResponsiveContentGutter_KeepsTheOriginalPhoneAndTabletValues(
        double width, double expected)
    {
        Assert.Equal(expected, LayoutMetrics.PageGutter(width));
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
