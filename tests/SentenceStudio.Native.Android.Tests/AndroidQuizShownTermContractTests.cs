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
        var option = SourceSlice.From(Head("AndroidSliceShell.Visual.cs"),
            "private static ComposableNode ChoiceAction(");

        Assert.Contains("var shown = NativeShownTerm.Of(choice.Text);", option);
        // The text on the button and the name a screen reader says.
        Assert.Contains("var label = (letter ?? shown) + caption;", option);
        Assert.Contains("var accessibleName = (letter is null ? shown", option);
        Assert.Contains("button.Add(new Text(label));", option);
        Assert.Contains("semantics.ContentDescription(accessibleName);", option);
        // The answer, and the marks that compare it, keep the term as stored.
        Assert.Contains("new ComposeButton(() => answer(choice.Text), enabled: enabled)", option);
        Assert.Contains("string.Equals(choice.Text,\n            state.CorrectAnswerAfterGrading,",
            option.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("answer(shown)", option);
    }

    [Fact]
    public void Question_DrawsThePromptTheAnswerLineAndTheFullFormTrimmed()
    {
        var question = SourceSlice.FromTo(Head("AndroidSliceShell.Compose.cs"),
            "private void RenderQuestion(", "if (state.Mode == \"MultipleChoice\")");

        Assert.Contains("var written = NativeShownTerm.Of(prompt.PromptText);", question);
        Assert.Contains("prompt.ShowWrittenPrompt && written.Length > 0", question);
        Assert.Contains("viewport.Add(QuizPromptHeading(question, palette));", question);
        Assert.Contains("NativeShownTerm.Of(state.CorrectAnswerAfterGrading), palette, 22)",
            question);
        Assert.Contains("var fullForm = NativeShownTerm.Of(state.CompleteForm);", question);
        Assert.Contains("Localize(\"NativeVocabQuiz_FullForm\"), fullForm);", question);
        // Nothing here draws one of the three as stored.
        Assert.DoesNotContain("? prompt.PromptText", question);
        Assert.DoesNotContain("Heading(state.CorrectAnswerAfterGrading", question);
        Assert.Equal(1, Count(question, "state.CompleteForm"));
    }

    [Fact]
    public void SummaryRow_DrawsTheWordAndItsMeaningTrimmed()
    {
        var rows = SourceSlice.FromTo(Head("AndroidSliceShell.Compose.cs"),
            "var id = $\"{NativeAccess.QuizSummaryResult}.{index}\";",
            "Body(Localize(statusKey),");

        Assert.Contains("Heading(NativeShownTerm.Of(result.TargetLanguageTerm), palette, 20,",
            rows);
        Assert.Contains("Body(NativeShownTerm.Of(result.NativeLanguageTerm), palette,", rows);
    }

    [Fact]
    public void SentenceCard_DrawsTheWordTrimmedInEveryLineThatNamesIt()
    {
        var card = SourceSlice.From(Head("AndroidSliceShell.QuizSentence.Compose.cs"),
            "private void RenderQuizSentence(");

        Assert.Contains("var shownTerm = NativeShownTerm.Of(sentence.TargetLanguageTerm);", card);
        // The stored term is read once, to make the shown one: the heading, the instruction,
        // the placeholder, the results line and the "not confirmed" line all draw that.
        Assert.Equal(1, Count(card, "sentence.TargetLanguageTerm"));
        Assert.Contains("var term = Heading(shownTerm, palette, 24,", card);
        Assert.Contains("Localize(sentence.InstructionKey), shownTerm);", card);
        Assert.Contains("Localize(\"VocabQuiz_SentencePlaceholder\"), shownTerm);", card);
        Assert.Contains("state.SentenceSuccessCount, results.Length, shownTerm),", card);
        Assert.Contains("Localize(NativeText.SentenceTargetUnconfirmed),\n"
            + "                            shownTerm)),", card.ReplaceLineEndings("\n"));
    }
}
