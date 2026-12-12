using System.Collections.Immutable;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>Issue 619: the sentence card never shows two buttons that both read Retry.</summary>
public sealed class NativeQuizSentenceGradeButtonTests
{
    private static NativeQuizState State(NativePhase phase, string? errorKey, bool unavailable) =>
        new(phase, NativeDestination.VocabularyQuiz, ErrorKey: errorKey)
        {
            SentenceResults = [new VocabQuizSentenceGrade("s", false, "", null, null, "", "", "", "",
                GradeUnavailable: unavailable)],
        };

    [Fact]
    public void GradeButtonReadsRetryWhenNothingWasGradedAndNoSaveFailed() =>
        Assert.True(State(NativePhase.Ready, null, unavailable: true).SentenceGradeButtonIsRetry);

    [Fact]
    public void GradeButtonKeepsItsTextWhileTheFailedSavesRetryIsShown() =>
        Assert.False(State(NativePhase.Error, NativeText.SaveFailed, unavailable: true)
            .SentenceGradeButtonIsRetry);

    [Fact]
    public void GradeButtonKeepsItsTextWhenASentenceWasGradedOrNoneWasSent()
    {
        Assert.False(State(NativePhase.Ready, null, unavailable: false).SentenceGradeButtonIsRetry);
        Assert.False(new NativeQuizState(NativePhase.Ready, NativeDestination.VocabularyQuiz)
            .SentenceGradeButtonIsRetry);
    }
}
