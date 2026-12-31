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

    [Fact]
    public void WithNoWordsLeft_ItSaysSoAndOffersFreshWords_NotAnotherRound()
    {
        // It follows NoWordsLeft alone, so the summary returned with a save error (Phase Error) keeps it.
        Assert.Contains("return state.NoWordsLeft ? QuizDonePage(state, two, palette)", Head("AndroidSliceShell.Quiz.Compose.cs"));
        var rounds = Head("AndroidSliceShell.Quiz.Rounds.Compose.cs");
        var done = SourceSlice.Between(rounds, "private ActivityPage QuizDonePage(", "private ActivityPage QuizAllKnownPage(");
        Assert.Contains("id + \".no-words-left\", QuizWords[\"VocabQuiz_EveryWordDone\"]", done);
        Assert.Contains("id + \".fresh-words\", FreshWordsQuiz", done);
        Assert.DoesNotContain("ContinueRound", done);
        var summary = SourceSlice.Between(rounds, "private ActivityPage QuizSummaryPage(", "private List<ComposableNode> QuizEnding(");
        Assert.Contains("id + \".continue\", ContinueRound", summary);
    }

    [Fact]
    public void AfterAFailedFinish_OnlyRetryIsOffered()
    {
        // Fresh words and another round are accepted only in the Summary phase.
        var ending = SourceSlice.Between(Head("AndroidSliceShell.Quiz.Rounds.Compose.cs"),
            "private List<ComposableNode> QuizEnding(", "private ComposableNode QuizMissedRow(");
        Assert.Matches(@"if \(state\.Phase == NativePhase\.Error\)\s+return QuizRetryButtons\(\);", ending);
        Assert.Contains("NativeAccess.QuizSummary + \".done\", DoneQuiz", ending);
        Assert.Matches(@"Destination == NativeDestination\.QuizSummary\)\s+return AndroidQuizRetry\.Done", Head("AndroidQuizTurnPolicy.cs"));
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
        var failure = SourceSlice.Between(Head("AndroidSliceShell.Quiz.Compose.cs"),
            "private ActivityPage QuizFailurePage(", "private static List<ComposableNode> QuizNotices(");

        Assert.Contains("if (state.Phase != NativePhase.Empty)", failure);
        Assert.Contains("error == NativeText.QuizNoFreshWords ? \"native.quiz.no-fresh-words\"", failure);
    }
}
