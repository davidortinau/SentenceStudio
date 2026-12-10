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
        var source = Source("Next/QuizComponent.cs");
        var prompt = Role(source,
            @"style\.Text\(NativeAccess\.QuizQuestion, promptText, SourceTextRole\.(\w+)");
        var option = Role(source,
            @"style\.Text\(id \+ ""\.text"", answer\.Trim\(\), SourceTextRole\.(\w+)");
        foreach (var scale in new[] { 0.85, 1, 1.1, 1.2, 1.3, 1.5 })
        {
            var promptSize = SourceUiTypography.For(prompt, width, scale).Size;
            var optionSize = SourceUiTypography.For(option, width, scale).Size;
            Assert.True(promptSize >= optionSize * 1.5,
                $"At width {width} and font scale {scale} the prompt is {promptSize} pt and an option {optionSize} pt.");
        }
    }

    private static SourceTextRole Role(string source, string pattern)
    {
        var match = Regex.Match(source, pattern);
        Assert.True(match.Success, $"QuizComponent no longer matches {pattern}.");
        return Enum.Parse<SourceTextRole>(match.Groups[1].Value);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
