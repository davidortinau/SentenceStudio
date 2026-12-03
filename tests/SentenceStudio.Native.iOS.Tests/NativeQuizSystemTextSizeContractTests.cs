using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Issue 466: Submit and Next choose their padding by the system's text size when they are
/// built (issue 365, <c>SourceUiStyle.QuizPrimaryButton</c>). The scene told the style the new
/// size and did not draw the open quiz again, so a correction that was open when the learner
/// raised the size kept the 48 points each side of the ordinary sizes, and on a phone Submit's
/// label wrapped inside the word until something else published. The scene is not built
/// outside the iOS head, so this reads its source; what the update then does to the mounted
/// page runs in the view tests ("Quiz correction: the page drawn when the system's text size
/// is raised has Submit on one line, the typed answer and the focus").
/// </summary>
public sealed class NativeQuizSystemTextSizeContractTests
{
    [Fact]
    public void ASystemTextSizeChange_UpdatesTheOpenQuiz_AndAWidthAloneDoesNot()
    {
        var scene = ReadHead("App/ApplicationScene.cs");
        var start = scene.IndexOf(
            "private void ViewportChanged(double width, SwiftDynamicTypeSize dynamicType)",
            StringComparison.Ordinal);
        var end = scene.IndexOf("private static SwiftView? FindFocusedInput(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var changed = scene[start..end];

        var update = changed.IndexOf("UpdateQuiz();", StringComparison.Ordinal);
        Assert.True(update >= 0,
            "ViewportChanged tells the style the system's text size and never reaches "
            + "UpdateQuiz: an open quiz page keeps the Submit and Next it was built with, and "
            + "at an accessibility size on a phone Submit's label wraps inside the word until "
            + "something else publishes.");
        // In one place, and only for a mounted page of an open quiz when the size changed: a
        // width alone (a turn of the phone, a window dragged wider) does not draw the quiz.
        Assert.Equal(update, changed.LastIndexOf("UpdateQuiz();", StringComparison.Ordinal));
        var guard = changed.LastIndexOf(
            "if (systemTextSizeChanged && _quizSlot is not null && _app.IsQuizOpen)",
            update, StringComparison.Ordinal);
        Assert.True(guard >= 0);
        // Inside an update the quiz waits for that update's next round, like Sam. Before
        // either, the page of a sentence turn whose editor the learner is in is kept (the
        // review of pull request #641): a new page's editor never asks for the keyboard
        // (issue 444), so drawing one there would take the keyboard from the typing. What
        // KeptThroughSystemTextSize keeps runs in the view tests ("Quiz sentence: a change of
        // the system's text size keeps the editor the learner is in, with the draft and the
        // focus").
        var between = string.Join(' ', changed[guard..update]
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(
            "if (systemTextSizeChanged && _quizSlot is not null && _app.IsQuizOpen) "
            + "{ if (QuizPageSource.KeptThroughSystemTextSize(_quizPageSource, "
            + "Find(_quizSlot, QuizSentenceView.InputId), dynamicType) is { } kept) "
            + "_quizPageSource = kept; else if (_updating) _updateRequested = true; else",
            between);

        // The size is compared before the scene takes the new one, and the style is told
        // before the quiz is drawn from it.
        var compared = changed.IndexOf(
            "var systemTextSizeChanged = _dynamicType != dynamicType;", StringComparison.Ordinal);
        var taken = changed.IndexOf("_dynamicType = dynamicType;", StringComparison.Ordinal);
        var told = changed.IndexOf("_style.DynamicType = dynamicType;", StringComparison.Ordinal);
        Assert.True(compared >= 0 && compared < taken);
        Assert.True(told >= 0 && told < guard);
    }

    private static string ReadHead(string file) => File.ReadAllText(
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Native.iOS", file)));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
