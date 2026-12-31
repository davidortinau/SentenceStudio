using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// The quiz screen (Views/Activities/QuizComponent*.cs) beside the issues its earlier versions had.
public sealed class NativeQuizScreenContractTests
{
    // Issue 443: a busy action (a check that runs, the prompt playing) must not disable the typed
    // answer, because a disabled field gives up the keyboard.
    [Fact]
    public void TheTypingLineStaysEnabledThroughABusyAction_AndCheckWaits()
    {
        var line = SourceSlice.Between(Source("QuizComponent.Question.cs"), "_line.Draw(", "size, room, style);");
        Assert.Contains("state.Phase == NativePhase.Ready && state.CanSubmit || state.RequiresCorrection", line);
        Assert.DoesNotContain("IsBusy", line);
        Assert.Contains("enabled: enabled && !controller.IsBusy", SourceSlice.Between(Source("QuizComponent.cs"), "private Element Primary(", "private Element Secondary("));
    }

    // Issue 619: with the save's own Retry on screen no other button is called Retry.
    [Fact]
    public void AfterAFailedSave_OnlyTheSavesRetryReadsRetry()
    {
        var sentence = Source("QuizComponent.Sentence.cs");
        Assert.Contains("if (CanRetry(state))\n                return _screen.Practice(top, about, answer, explained, [retry], style);", sentence);
        Assert.Contains("state.SentenceGradeButtonIsRetry ? NativeText.Retry", sentence);
    }

    // Issue 811: at the largest text size one long answer makes the quiz scroll; the next question opens
    // at its top. The round position stays the same when a word leaves it, so it cannot be the request.
    [Fact]
    public void ANewQuestionOpensAtItsTop()
    {
        Assert.Matches(@"_screen\.Question = .* \? 0 : state\.QuestionScrollRequest;", Source("QuizComponent.cs"));
        var pane = SourceSlice.From(Source("ActivityScreen.cs"), "private Element Spread(");
        Assert.Contains("ScrollAnchor = Reveals is null ? \"top\" : \"bottom\"", pane);
        Assert.Contains("ScrollRequest = Question", pane);
    }

    // At large text the rows over a missed answer push the line to type on out of view.
    [Theory]
    [InlineData("QuizComponent.cs", @"RequiresCorrection: true .* NativeAccess\.QuizAnswer \+ ""\.line""")]
    [InlineData("ClozeComponent.cs", @"MustRetype .* NativeClozeAccess\.Answer \+ ""\.line""")]
    public void TheLineToTypeAgainOnIsBroughtIntoView(string page, string missed) =>
        Assert.Matches(@"_screen\.Reveals = .*" + missed, Source(page));

    // Issue 788: at large text sizes a word and what was answered to it go over each other.
    [Fact]
    public void AMissedWordStacksWhatWasAnswered_AtLargeTextSizes()
    {
        var row = SourceSlice.Between(Source("QuizComponent.Rounds.cs"), "private Element MissedRow(", "private VStack Named(");
        Assert.Contains("AnswerParts.Beside(", row);
        Assert.Contains("ActivityScreen.Stacks(style)", row);
    }

    // What the other choices are is said only once the question is answered.
    [Fact]
    public void NothingGivesTheAnswerAwayBeforeItIsGiven()
    {
        var choices = SourceSlice.Between(Source("QuizComponent.Question.cs"), "private List<Element> Choices(", "private List<Element> Typed(");
        // The other choices can be asked later in the round: what they mean is not shown after an answer either.
        Assert.DoesNotContain(".Other", choices);
        Assert.Contains("lettered && !answered ? letter", choices);
    }

    [Fact]
    public void ASentenceLooksTheSameBeforeAndAfterTheAnswer()
    {
        var explained = SourceSlice.Between(Source("QuizComponent.Question.cs"), "private List<Element> Explained(", "private Element[] Buttons(");
        Assert.Contains("SampleSentences(state, two, style)", explained);
        Assert.Contains("InASentence(state.SentenceHints", explained);
    }

    [Fact]
    public void AnsweringAChoiceMovesNothing()
    {
        var row = SourceSlice.Between(Source("AnswerParts.cs"), "internal Element Listed(", "// ---- Sound");
        Assert.DoesNotContain("answered ?", row);
        Assert.Contains(".Frame(width: markWidth)", row);
        foreach (var page in new[] { "QuizComponent.Question.cs", "ClozeComponent.cs" })
        {
            Assert.Contains("_screen.Steady = !typed;", Source(page));
            Assert.Contains("top.Add(ActivityScreen.Title(", Source(page));
        }
        var quiz = Source("QuizComponent.Question.cs");
        Assert.Contains("ActivityScreen.Kept(", quiz);
        Assert.Contains("PictureCame(state, prompt)", SourceSlice.Between(quiz, "private List<Element> Explained(", "private Element[] Buttons("));
        Assert.Contains("_screen.Steady = two && state.Mode != \"Text\";", quiz);
    }

    // Reduced motion replaces the filling button with a still one.
    [Fact]
    public void NextFillsOnlyWithMotion()
    {
        Assert.Contains("durationMs > 0 && !NativeMotion.IsReduced", SourceSlice.Between(Source("RoundParts.cs"), "double? Waited(", "internal static Element Filling("));
        foreach (var page in new[] { "QuizComponent.cs", "ClozeComponent.cs" })
            Assert.Contains("RoundParts.Waited(state.FeedbackStartedAt, state.AutoAdvanceDurationMs) is { } done", Source(page));
    }

    private static string Source(string file) => File.ReadAllText(Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS/Views/Activities", file)));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
