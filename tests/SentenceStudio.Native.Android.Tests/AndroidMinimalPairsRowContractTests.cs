using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 639 (the Android side of iOS issue 463): Minimal Pairs' Replay and Check answer share
/// a row at a narrow phone's largest text size. Equal Weight(1) halves squeeze a label onto
/// two lines, so each button keeps its own width in a FlowRow.
/// </summary>
public sealed class AndroidMinimalPairsRowContractTests
{
    [Fact]
    public void ReplayAndCheckAnswer_KeepTheirOwnWidthInAFlowRow()
    {
        var source = Source("AndroidSliceShell.MinimalPairs.Compose.cs");
        var start = source.IndexOf("Action(Localize(NativeMinimalPairsText.Replay)", StringComparison.Ordinal);
        Assert.True(start > 0, "Replay button not found");
        var rowStart = source.LastIndexOf("items.Add(new ", start, StringComparison.Ordinal);
        var rowEnd = source.IndexOf("MinimalPairsScroll(", start, StringComparison.Ordinal);
        var row = source[rowStart..rowEnd];

        Assert.Contains("new FlowRow", row);
        Assert.DoesNotContain("Weight(1f)", row);
        Assert.DoesNotContain("new Row(", row);
        Assert.Equal(2, row.Split("fillWidth: false", StringSplitOptions.None).Length - 1);
        Assert.Contains("NativeMinimalPairsAccess.CheckAnswer", row);
    }

    [Fact]
    public void ActionFillsTheWidthUnlessAskedNotTo()
    {
        var visual = Source("AndroidSliceShell.Visual.cs");
        Assert.Contains("bool fillWidth = true", visual);
        Assert.Contains("fillWidth", visual[visual.IndexOf("private static ComposableNode Action(", StringComparison.Ordinal)..]);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidMinimalPairsRowContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
