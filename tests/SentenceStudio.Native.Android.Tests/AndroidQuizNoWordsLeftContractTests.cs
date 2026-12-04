using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 530 (as issue 432 on iOS): the summary of a round that left no word to ask says so,
/// offers fresh words and Done, and leaves Continue out, since Continue would only finish the
/// quiz. A summary with words left keeps Continue. The Compose shell cannot be loaded off a
/// device, so its source is pinned, as in <see cref="AndroidQuizShownTermContractTests"/>.
/// </summary>
public sealed class AndroidQuizNoWordsLeftContractTests
{
    private static string Head(string file) => File.ReadAllText(Path.Combine(
        typeof(AndroidQuizNoWordsLeftContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file));

    private static string Summary() => SourceSlice.Between(
        Head("AndroidSliceShell.Compose.cs"),
        "var noWordsLeft = ", "else if (state.Sentence is not null)");

    [Fact]
    public void Summary_WithNoWordsLeft_SaysSoWithATestTag()
    {
        var summary = Summary();

        Assert.Contains("state.Phase == NativePhase.Summary && state.NoWordsLeft", summary);
        Assert.Contains("Localize(NativeText.QuizNoWordsLeft)", summary);
        Assert.Contains("native.quiz.summary.no-words-left", summary);
    }

    [Fact]
    public void Summary_WithNoWordsLeft_OffersFreshWordsAndDone_NotContinue()
    {
        var actions = SourceSlice.Between(Summary(),
            "if (noWordsLeft)\n                viewport.Add(Action(",
            "viewport.Add(Action(Localize(NativeText.Done)")
            .ReplaceLineEndings("\n");

        Assert.Contains("Localize(NativeText.QuizFreshWords)", actions);
        Assert.Contains("\"native.quiz.summary.fresh-words\", FreshWordsQuiz", actions);
        // Continue sits only on the else branch of the no-words-left check.
        Assert.Matches(@"else if \(state\.Phase == NativePhase\.Summary\)\s+viewport\.Add\(Action\(Localize\(""VocabQuiz_ContinueQuiz""\)", actions);
        Assert.Contains("\"native.quiz.summary.continue\", ContinueRound", actions);
        Assert.Contains("\"native.quiz.summary.done\"", Summary());
    }

    [Fact]
    public void FreshWords_CallsThePresentersCommandAndAppliesItsState()
    {
        var command = SourceSlice.Between(Head("AndroidSliceShell.cs"),
            "public void FreshWordsQuiz()", "public void DoneQuiz()");

        Assert.Contains("RequiredQuiz().StartFreshWordsAsync(cancellationToken)", command);
        Assert.Contains("ApplyQuizStateAsync(", command);
    }

    [Fact]
    public void NoFreshWords_IsAPlainNoticeWithItsOwnTag()
    {
        var status = SourceSlice.Between(Head("AndroidSliceShell.Compose.cs"),
            "Localize(state.ErrorKey ?? NativeText.QuizUnavailable)", "QuizHeader(state, palette),");

        Assert.Contains("error: state.Phase is NativePhase.Error or NativePhase.Blocked", status);
        Assert.Contains("state.ErrorKey == NativeText.QuizNoFreshWords", status);
        Assert.Contains("native.quiz.no-fresh-words", status);
    }
}
