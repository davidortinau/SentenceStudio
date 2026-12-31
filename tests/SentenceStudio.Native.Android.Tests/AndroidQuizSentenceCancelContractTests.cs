using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 435 (as issue 359 on iOS): in "Use in a sentence", when no sentence could be graded
/// the card keeps its Cancel button, and Cancel goes back to the question through the shared
/// presenter. The Compose shell cannot be loaded off a device, so its source is pinned, as in
/// <see cref="AndroidQuizScreenContractTests"/>; the presenter's behaviour is covered by
/// NativeQuizSentenceSourceTests in SentenceStudio.Native.Tests.
/// </summary>
public sealed class AndroidQuizSentenceCancelContractTests
{
    private static string Head(string file) => File.ReadAllText(Path.Combine(
        typeof(AndroidQuizSentenceCancelContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file));

    private static string Between(string source, string from, string to)
    {
        var start = source.IndexOf(from, StringComparison.Ordinal);
        var end = start < 0 ? -1 : source.IndexOf(to, start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"'{from}' then '{to}' not found.");
        return source[start..end];
    }

    [Fact]
    public void UngradedSentence_KeepsCancel_AndAGradedOneGoesOn()
    {
        var sentence = Head("AndroidSliceShell.Quiz.Sentence.Compose.cs");
        // Graded means that at least one sentence was; otherwise the page to write on, with Cancel, stays.
        Assert.Contains("!state.SentenceResults.IsDefaultOrEmpty && !state.SentenceResults.All(result => result.GradeUnavailable)", sentence);
        Assert.Contains("IsSentenceGraded(state) ? QuizSentenceResultPage(state, word, two, palette) : QuizSentenceWritePage(", sentence);
        var write = Between(sentence, "private ActivityPage QuizSentenceWritePage(", "private ActivityPage QuizSentenceResultPage(");
        Assert.Contains("id + \".cancel\", CancelQuizSentence, primary: false, enabled: !submitting", write);
        Assert.DoesNotContain("ContinueAfterQuizSentence", write);
        var result = Between(sentence, "private ActivityPage QuizSentenceResultPage(", "private List<ComposableNode> QuizSentenceWritten(");
        Assert.Contains("id + \".continue\", ContinueAfterQuizSentence, enabled: state.Phase == NativePhase.Ready", result);
        Assert.DoesNotContain("CancelQuizSentence", result);
    }

    [Fact]
    public void UngradedSentence_CancelGoesBackToTheQuestionThroughThePresenter()
    {
        var cancel = Between(Head("AndroidSliceShell.Quiz.cs"),
            "public void CancelQuizSentence()", "public void SubmitQuizSentence()");

        // Results no longer refuse Cancel outright.
        Assert.DoesNotContain("|| !Quiz.SentenceResults.IsDefaultOrEmpty)", cancel);
        // A card with a graded sentence is still refused: it has Continue.
        var refusal = cancel.IndexOf(
            "if (!results.All(result => result.GradeUnavailable))", StringComparison.Ordinal);
        var command = cancel.IndexOf(
            "await quiz.CancelUngradedSentenceAsync(cancellationToken)",
            StringComparison.Ordinal);
        Assert.True(refusal >= 0, "A card with a graded sentence must be refused.");
        Assert.True(command > refusal, "The saved way back runs only after that refusal.");
        Assert.Contains("Execute(async cancellationToken =>", cancel);
        // What was typed goes only when the question came back; a failed save keeps the card.
        var cleared = cancel.IndexOf("if (returned.Sentence is null)", StringComparison.Ordinal);
        Assert.True(cleared > command, "The draft is cleared only for a returned question.");
        // Before grading, Cancel is still the unsaved one.
        Assert.Contains("quiz.CancelSentenceShortcut()", cancel);
        // A refused Cancel (a failed save left the card in its error, seen on the emulator)
        // keeps what was typed: only a returned question clears it.
        Assert.Matches(@"var state = quiz\.CancelSentenceShortcut\(\);[^}]*if \(state\.Sentence is null\)\s*ClearSentenceDraft\(\);", cancel);
    }

    [Fact]
    public void UngradedSentence_RetryOfAFailedWayBackClearsTheDraftWithTheCard()
    {
        var retry = Between(Head("AndroidSliceShell.Quiz.cs"),
            "case AndroidQuizRetry.Sentence:", "case AndroidQuizRetry.Override:");

        Assert.Contains("await quiz.RetryPendingSentenceAsync(cancellationToken)", retry);
        Assert.Contains("if (state.Sentence is null)", retry);
        Assert.Contains("ClearSentenceDraft", retry);
    }

    [Fact]
    public void Sentence_IsDrawnBeforeTheQuestionWhenAStateHoldsBoth()
    {
        // A failed save of the way back is an Error state with a Prompt and a Sentence: the
        // page must draw the sentence (with its Retry), not the question.
        var page = Head("AndroidSliceShell.Quiz.Compose.cs");
        var sentence = page.IndexOf("return QuizSentencePage(", StringComparison.Ordinal);
        var question = page.IndexOf("QuizQuestionPage(state, prompt, two, palette)", StringComparison.Ordinal);
        Assert.True(sentence >= 0 && question > sentence);
        // And its Retry is the one that repeats the failed sentence write.
        Assert.Matches(@"AndroidQuizRetry\.Sentence => \[QuizButton\(Localize\(NativeText\.Retry\), ""native\.quiz\.sentence\.retry""", page);
    }

    [Fact]
    public void UngradedSentence_AfterAFailedSaveOnlyTheSavesRetryReadsRetry()
    {
        // Issue 619: Check reads Retry when no sentence was graded, and a failed save of the way
        // back has its own Retry, which then stands alone.
        var sentence = Head("AndroidSliceShell.Quiz.Sentence.Compose.cs");
        Assert.Contains("var buttons = retry.Count > 0 ? retry : ActivityPair(", sentence);
        Assert.Contains("state.SentenceGradeButtonIsRetry ? NativeText.Retry : \"DailyReview_Check\"", sentence);
    }
}
