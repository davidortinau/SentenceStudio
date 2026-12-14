using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Issue 811: at the largest text size one long answer makes the quiz scroll; the next question
// must open at its prompt, not at the previous question's scroll position.
public sealed class NativeQuizScrollResetContractTests
{
    [Fact]
    public void QuizScroll_ReturnsToTheTopWhenTheQuestionChanges()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS/Views/Activities/QuizComponent.cs")));
        var scroll = SourceSlice.Between(source, "new Scroll(\"native.quiz.screen\")", "Padding = 0,");

        Assert.Contains("ScrollTarget = anchorBottom ? string.Empty : \"native.quiz.scroll.content\"", scroll);
        Assert.Contains("\"top\"", scroll);
        Assert.Contains("ScrollRequest = state.QuestionScrollRequest", scroll);
        // The round position stays the same when a word is removed, so it cannot be the request.
        Assert.DoesNotContain("CurrentTurn", scroll);
    }

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
