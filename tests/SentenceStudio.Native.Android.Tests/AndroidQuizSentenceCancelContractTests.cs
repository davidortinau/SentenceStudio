using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 435 (as issue 359 on iOS): in "Use in a sentence", when no sentence could be graded
/// the card keeps its Cancel button, and Cancel goes back to the question through the shared
/// presenter. The Compose shell cannot be loaded off a device, so its source is pinned, as in
/// <see cref="AndroidQuizTypedAnswerContractTests"/>; the presenter's behaviour is covered by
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
    public void UngradedSentence_TheHeaderButtonIsDrawnInEveryState()
    {
        var header = Between(Head("AndroidSliceShell.QuizSentence.Compose.cs"),
            "var header = new Row(", "var instruction = string.Format(");

        // The button is added whatever the results are: no state leaves the header empty.
        Assert.DoesNotContain("if (!allUnavailable)", header);
        Assert.DoesNotContain("if (", header);
        Assert.Contains("header.Add(action);", header);
        // Continue only for a submission with a graded sentence; otherwise Cancel.
        Assert.Contains("var continues = graded && !allUnavailable;", header);
        Assert.Contains(
            "onClick: continues ? ContinueAfterQuizSentence : CancelQuizSentence", header);
        Assert.Contains("continues ? \"native.quiz.sentence.continue\"", header);
        Assert.Contains(": \"native.quiz.sentence.cancel\"", header);
        Assert.Contains("Localize(continues ? \"VocabQuiz_ContinueQuiz\" : \"Common_Cancel\")",
            header);
        // Enabled as before: not while busy, and after a submission only when Ready.
        Assert.Contains("enabled: !busy && (!graded || state.Phase == NativePhase.Ready)",
            header);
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
    public void SentenceCard_IsDrawnBeforeTheQuestionWhenAStateHoldsBoth()
    {
        // A failed save of the way back is an Error state with a Prompt and a Sentence: the
        // page must draw the card (with its Retry), not the question (review of issue 359).
        var page = Head("AndroidSliceShell.Compose.cs");
        var card = page.IndexOf("else if (state.Sentence is not null)", StringComparison.Ordinal);
        var question = page.IndexOf("else if (state.Prompt is { } prompt)",
            StringComparison.Ordinal);
        Assert.True(card >= 0 && question > card);
        Assert.Contains("RenderQuizSentence(viewport, state, palette);",
            page[card..question]);

        // And the card's own Retry is the one that repeats the failed sentence write.
        var sentence = Head("AndroidSliceShell.QuizSentence.Compose.cs");
        Assert.Contains("== AndroidQuizRetry.Sentence)", sentence);
        Assert.Contains("\"native.quiz.sentence.retry\"", sentence);
    }

    [Fact]
    public void UngradedSentence_AfterAFailedSaveOnlyTheSavesRetryReadsRetry()
    {
        // Issue 619: the grade button reads Retry when no sentence was graded, and a failed
        // save of the way back adds its own Retry; two buttons with one name do different
        // things. The label follows the shared state, which keeps the ordinary text then.
        var sentence = Head("AndroidSliceShell.QuizSentence.Compose.cs");
        var label = Between(sentence, "var gradeLabel = ", "var grade = Action(");
        Assert.Contains("state.SentenceGradeButtonIsRetry ? NativeText.Retry", label);
        Assert.DoesNotContain("allUnavailable ? NativeText.Retry", label);
        Assert.Contains("\"VocabQuiz_GradeSentences\"", label);
    }
}
