using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Tests;

// Issue 758: the quiz prompt must read larger than its answer options at every app font scale
// and on phone and iPad widths. The system text size multiplies both alike, so it is left out.
public sealed class NativeQuizPromptSizeTests
{
    [Theory]
    [InlineData(375)]
    [InlineData(402)]
    [InlineData(440)]
    [InlineData(768)]
    [InlineData(834)]
    [InlineData(1024)]
    [InlineData(1376)]
    public void QuizPrompt_IsAtLeastHalfAgainAsLargeAsAnOption_AtEveryFontScale(double width)
    {
        var source = Source("Views/Activities/QuizComponent.cs");
        var prompt = Role(source,
            @"style\.Text\(NativeAccess\.QuizQuestion, promptText, TextRole\.(\w+)");
        var option = Role(source,
            @"style\.Text\(id \+ ""\.text"", answer\.Trim\(\), TextRole\.(\w+)");
        foreach (var scale in new[] { 0.85, 1, 1.1, 1.2, 1.3, 1.5 })
        {
            var promptSize = Typography.For(prompt, width, scale).Size;
            var optionSize = Typography.For(option, width, scale).Size;
            Assert.True(promptSize >= optionSize * 1.5,
                $"At width {width} and font scale {scale} the prompt is {promptSize} pt and an option {optionSize} pt.");
        }
    }

    // Issue 810: the prompt, options, feedback and answer field take the width-aware column,
    // not a fixed 500 pt, so an iPad is not left with a phone-width column.
    [Fact]
    public void QuizQuestionColumn_UsesTheAdaptiveWidthNotAFixed500()
    {
        var source = Source("Views/Activities/QuizComponent.cs");
        var start = source.IndexOf("private void Question(", StringComparison.Ordinal);
        var end = source.IndexOf("private ActionButton Override(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var column = source[start..end];
        Assert.DoesNotMatch(@"MaxWidth = 500\b|\b500\)\);|, 500\)\)", column);
        Assert.Contains("NativeAdaptiveLayout.QuizColumnWidth(", source);
    }

    private static TextRole Role(string source, string pattern)
    {
        var match = Regex.Match(source, pattern);
        Assert.True(match.Success, $"QuizComponent no longer matches {pattern}.");
        return Enum.Parse<TextRole>(match.Groups[1].Value);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
