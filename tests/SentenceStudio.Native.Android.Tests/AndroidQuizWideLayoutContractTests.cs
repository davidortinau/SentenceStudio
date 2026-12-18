using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 810 on Android (iOS a045ed7a): the quiz is a centered 640 dp column from 768 effective
/// dp and four short text options sit in a 2x2 grid there, through the shared
/// NativeAdaptiveLayout rules; a phone keeps one option per row.
/// </summary>
public sealed class AndroidQuizWideLayoutContractTests
{
    [Fact]
    public void TheQuizIsACenteredColumnCappedByTheSharedRule()
    {
        var compose = Source("AndroidSliceShell.Compose.cs");
        var quiz = SourceSlice.Between(compose, "private ComposableNode RenderQuiz(", "if (state.Phase == NativePhase.ResumeChoice)");
        Assert.Contains("Modifier.WidthIn(max: (int)NativeAdaptiveLayout.QuizColumnWidth(\n                    WindowWidthDp, WindowFontScale))", quiz);
        Assert.Contains("new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)", quiz);
        Assert.Contains("scroller.Add(viewport);", quiz);
        Assert.Equal(640, NativeAdaptiveLayout.QuizColumnWidth(1280, 1));
        Assert.Equal(500, NativeAdaptiveLayout.QuizColumnWidth(412, 1));
    }

    [Fact]
    public void FourShortTextOptionsAtATabletWidthSitInTwoRows()
    {
        var choices = Source("AndroidSliceShell.Quiz.Compose.cs");
        Assert.Contains("NativeAdaptiveLayout.QuizOptionsAsGrid(WindowWidthDp, WindowFontScale,\n"
            + "            [.. choices.Select(choice => choice.Text)], audio);", choices);
        Assert.Contains("$\"native.quiz.choices.grid.{index / 2}\"", choices);
        Assert.Contains("if (index % 2 == 0)", choices);
        Assert.True(NativeAdaptiveLayout.QuizOptionsAsGrid(1280, 1, ["coffee", "milk", "water", "bread"], audio: false));
        Assert.False(NativeAdaptiveLayout.QuizOptionsAsGrid(412, 1, ["coffee", "milk", "water", "bread"], audio: false));
        Assert.False(NativeAdaptiveLayout.QuizOptionsAsGrid(1280, 1, ["coffee", "milk", "water", "bread"], audio: true));
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidQuizWideLayoutContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
