using System.Reflection;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 485 (as issue 328 on iOS): a vocabulary term can be stored with white space around
/// it (a line break after it, a space before it). The quiz's state carries the term as stored,
/// because an option answers with it and is matched exactly against storage
/// (NativeQuizPresenter.Session.cs, ValidateChoices), so each Compose view that draws one trims
/// what it draws and leaves the value it answers with alone. The Compose shell cannot be loaded
/// off a device, so its source is pinned, as in
/// <see cref="AndroidQuizSentenceCancelContractTests"/>.
/// </summary>
public sealed class AndroidQuizShownTermContractTests
{
    private static string Head(string file) => File.ReadAllText(Path.Combine(
        typeof(AndroidQuizShownTermContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file));

    private static int Count(string source, string piece) =>
        source.Split(piece).Length - 1;

    /// <summary>What the views below draw through: the stored term without its white space.</summary>
    [Theory]
    [InlineData("to die\n", "to die")]
    [InlineData(" 죽다", "죽다")]
    [InlineData("\t to die \r\n", "to die")]
    [InlineData("to die", "to die")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void ShownTerm_IsTheStoredTermWithoutTheWhiteSpaceAroundIt(
        string? stored, string shown) =>
        Assert.Equal(shown, NativeShownTerm.Of(stored));

    [Fact]
    public void Option_DrawsAndReadsOutTheTrimmedTerm_AndAnswersWithTheStoredOne()
    {
        var choices = SourceSlice.Between(Head("AndroidSliceShell.Quiz.Question.Compose.cs"),
            "private List<ComposableNode> QuizChoices(", "private List<ComposableNode> QuizTyped(");

        Assert.Contains("NativeShownTerm.Of(choice.Text)", choices);
        Assert.Contains("NativeShownTerm.Of(choice.Other)", choices);
        // The answer, and the marks that compare it, keep the term as stored.
        Assert.Contains("AnswerQuiz(choice.Text)", choices);
        Assert.Contains("string.Equals(choice.Text, state.CorrectAnswerAfterGrading,", choices);
        Assert.DoesNotContain("AnswerQuiz(said)", choices);
    }

    [Fact]
    public void Question_DrawsWhatIsAskedAndTheAnswersTrimmed()
    {
        var question = Head("AndroidSliceShell.Quiz.Question.Compose.cs");

        // What is asked, the missed answer and the right one are read once each, to make the shown one.
        Assert.Contains("NativeShownTerm.Of(state.Asked ?? (prompt.ShowWrittenPrompt ? prompt.PromptText : null))", question);
        Assert.Equal(2, Count(question, "prompt.ShowWrittenPrompt ?"));
        Assert.Equal(1, Count(question, "prompt.PromptText"));
        Assert.Equal(Count(question, "state.CorrectAnswerAfterGrading"), Count(question, "NativeShownTerm.Of(state.CorrectAnswerAfterGrading)")
            + Count(question, "string.Equals(choice.Text, state.CorrectAnswerAfterGrading"));
    }

    [Fact]
    public void Summary_DrawsTheWordsAndTheirMeaningsTrimmed()
    {
        var rounds = Head("AndroidSliceShell.Quiz.Rounds.Compose.cs");
        Assert.Contains("QuizNamed(id, NativeShownTerm.Of(word.Word), NativeShownTerm.Of(word.Meaning)", rounds);
        Assert.Contains("NativeShownTerm.Of(words[index].Word), NativeShownTerm.Of(words[index].Meaning)", rounds);
        Assert.Contains("words.Select(word => NativeShownTerm.Of(word.Word))", rounds);
    }

    [Fact]
    public void SentenceScreens_DrawTheWordTrimmed()
    {
        var sentence = Head("AndroidSliceShell.Quiz.Sentence.Compose.cs");
        Assert.Contains("var word = NativeShownTerm.Of(sentence.TargetLanguageTerm);", sentence);
        Assert.Equal(1, Count(sentence, "TargetLanguageTerm"));
    }
}
