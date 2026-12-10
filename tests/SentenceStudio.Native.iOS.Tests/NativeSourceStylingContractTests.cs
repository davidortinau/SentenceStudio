using System.Runtime.CompilerServices;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeSourceStylingContractTests
{
    [Fact]
    public void PhoneInsetsAndTouchSizes_AreTheOriginalCssValues()
    {
        Assert.Equal(12, SourceUiLayout.PhoneGutter);
        Assert.Equal(12, SourceUiLayout.PageGap);
        Assert.Equal(20, SourceUiLayout.SectionGap);
        Assert.Equal(8, SourceUiLayout.ItemGap);
        Assert.Equal(16, SourceUiLayout.CardInset);
        Assert.Equal(16, SourceUiLayout.AuthOuterInset);
        Assert.Equal(24, SourceUiLayout.LargeCardInset);
        Assert.Equal(44, SourceUiLayout.MinimumTouchHeight);
    }

    [Theory]
    [InlineData(402, 12)]
    [InlineData(767, 12)]
    [InlineData(768, 16)]
    public void ResponsiveContentGutter_KeepsTheOriginalPhoneAndTabletValues(
        double width, double expected)
    {
        Assert.Equal(expected, SourceUiLayout.PageGutter(width));
    }

    private static string Source(string relative) =>
        File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
