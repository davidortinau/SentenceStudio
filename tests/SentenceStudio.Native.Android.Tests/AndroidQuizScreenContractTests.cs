using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Vocabulary Quiz screen (AndroidSliceShell.Quiz*.Compose.cs) beside the issues its earlier versions
/// had. The Compose shell cannot be loaded off a device, so its source is pinned.
/// </summary>
public sealed class AndroidQuizScreenContractTests
{
    // A busy action (a check that runs, the prompt playing) must not disable the typed answer, because
    // a disabled field gives up the keyboard. Check waits, and Return checks once.
    [Fact]
    public void TheTypingLineStaysEnabledThroughABusyAction_AndCheckWaits()
    {
        var line = SourceSlice.Between(Question, "private ComposableNode QuizLine(", "private static string? QuizMissedSaid(");
        Assert.Contains("enabled: state.Phase == NativePhase.Ready && state.CanSubmit || again", line);
        Assert.DoesNotContain("Busy", line);
        Assert.Contains("command, enabled && !Busy.Value, primary", Source("AndroidSliceShell.Quiz.Compose.cs"));
        var shell = Source("AndroidSliceShell.cs");
        Assert.Contains("if (!Busy.Value && Quiz is { Phase: NativePhase.Ready, CanSubmit: true }", shell);
        Assert.Contains("if (RequiredQuiz().State is not { Phase: NativePhase.Ready } current || current.TurnId != turnId)", shell);
    }

    // The answer and its retype are two fields on the same line of the page, each with its own text, and a
    // Compose TextFieldValue keeps Korean composition local.
    [Fact]
    public void TheRetypeIsItsOwnField_AndEachQuestionHasItsOwn()
    {
        Assert.Contains("again ? Correction : Answer, wraps: false, again", Question);
        Assert.Contains("again ? SubmitCorrection : SubmitTextAnswer", Question);
        var shell = Source("AndroidSliceShell.cs");
        Assert.Contains("MutableState<TextFieldValue> Answer { get; private set; }", shell);
        Assert.Contains("MutableState<TextFieldValue> Correction { get; private set; }", shell);
        Assert.Contains("Answer = new(ComposeExtensions.NewTextFieldValue(string.Empty));",
            SourceSlice.Between(shell, "AndroidQuizInputPolicy.ShouldClearForNewTurn(", "Quiz = state;"));
    }

    [Fact]
    public void AWrongTypedAnswerCanBeMarkedCorrect()
    {
        Assert.Contains("QuizButton(Localize(NativeText.QuizOverride), \"native.quiz.override\", OverrideQuiz", Question);
        Assert.Contains("RequiredQuiz().OverrideAsCorrectAsync(cancellationToken)", Source("AndroidSliceShell.cs"));
    }

    // Issue 811: at the largest text size one long answer makes the quiz scroll; the next question opens
    // at its top. The round position stays the same when a word leaves it, so it cannot be the key.
    [Fact]
    public void ANewQuestionOpensAtItsTop()
    {
        Assert.Contains("{state.QuestionScrollRequest}", Source("AndroidSliceShell.Quiz.Compose.cs"));
        Assert.Contains("new ComposeScrollState(), scrollKey)", Source("AndroidSliceShell.ActivityScreen.Compose.cs"));
    }

    // What the other choices are, what was asked by sound, and the full form are said once it is answered.
    [Fact]
    public void NothingGivesTheAnswerAwayBeforeItIsGiven()
    {
        var choices = SourceSlice.Between(Question, "private List<ComposableNode> QuizChoices(", "private List<ComposableNode> QuizTyped(");
        // Nor after it: the other choices may still be asked.
        Assert.DoesNotContain("choice.Other", choices);
        Assert.Contains("lettered && !answered ? letter : NativeShownTerm.Of(choice.Text)", choices);
        Assert.Contains("lettered && !answered ? string.Format(CultureInfo.CurrentCulture, Localize(\"NativeVocabQuiz_ChooseChoice\"), letter)", choices);
        var verdict = SourceSlice.Between(Question, "private static VocabQuizVerdict? QuizVerdict(", "private static MissedAnswer? QuizMissed(");
        Assert.Matches(@"if \(state\.AnswerWasCorrect is not \{ \} right\)\s+return null;", verdict);
        Assert.Contains("state.CompleteForm", verdict);
        Assert.Contains("state.Example", verdict);
        // Before that, only the sentence the learner opened is there.
        Assert.Contains("if (verdict is null)\n            return state.Phase == NativePhase.Ready && prompt.IsTargetLanguagePrompt ? QuizSampleSentences(state, two, palette) : [];",
            SourceSlice.Between(Question, "private List<ComposableNode> QuizExplained(", "FeedbackMnemonicText"));
    }

    // "How well you know this word" takes the answer's place, and shows no answer.
    [Fact]
    public void HowWellTheWordIsKnown_OpensOverTheQuestionWithoutTheAnswer()
    {
        Assert.Contains("OpenQuizDetails,\n                AndroidQuizTurnPolicy.CanOpenDetails(state, Busy.Value)", Question);
        Assert.Contains("_quiz.OpenDetails()", Source("AndroidSliceShell.Quiz.cs"));
        Assert.Contains("state is { Overlay: NativeQuizOverlay.LearningDetails, Details: { } facts }", Source("AndroidSliceShell.Quiz.Compose.cs"));
        var facts = SourceSlice.From(Question, "private ActivityPage QuizFactsPage(");
        Assert.Contains("QuizWords[\"VocabQuiz_BackToQuestion\"], id + \".back\", DismissOverlay", facts);
        Assert.Contains("QuizWords.Facts(facts, DateTime.UtcNow)", facts);
        Assert.Contains("QuizWords.Schedule(facts)", facts);
        Assert.DoesNotContain("CorrectAnswerAfterGrading", facts);
        Assert.DoesNotContain("PromptText", facts);
    }

    // A wrong choice is looked at for as long as the learner wants.
    [Fact]
    public void AWrongChoiceWaitsForNext()
    {
        var shell = Source("AndroidSliceShell.cs");
        Assert.Contains("RequiresCorrection: false, WaitsForNext: false } && state.TurnId == turnId", SourceSlice.Between(shell, "private void AdvanceAfter(", "private async Task AutoAdvanceAsync("));
        // The one place that starts it.
        Assert.Equal(2, shell.Split("_ = AutoAdvanceAsync(").Length);
        Assert.DoesNotContain("_ = AutoAdvanceAsync(", Source("AndroidSliceShell.Quiz.cs"));
    }

    // Animations turned off in the system replace the filling button with a still one.
    [Fact]
    public void NextFillsOnlyWithMotion()
    {
        Assert.Matches(@"!global::Android\.Animation\.ValueAnimator\.AreAnimatorsEnabled\(\)\)\s+return Action\(title, id, next, enabled\);",
            Source("AndroidSliceShell.RoundParts.Compose.cs"));
        Assert.Contains("state.WaitsForNext ? null : state.FeedbackStartedAt", Source("AndroidSliceShell.Quiz.Compose.cs"));
    }

    [Fact]
    public void AChoiceIsMarkedWhileItIsChecked_WithoutScoringItEarly()
    {
        Assert.Contains("Quiz = Quiz with { SelectedAnswer = response }", Source("AndroidSliceShell.cs"));
        var choice = SourceSlice.Between(Source("AndroidSliceShell.AnswerParts.Compose.cs"), "private ComposableNode ListedChoice(", "private static ComposableNode HearButton(");
        Assert.Contains("semantics.Selected(chosen);", choice);
        Assert.Contains("chosen && !answered && !hidden", choice);
    }

    // A choice is answered where the finger is: nothing on the page moves, and what is new stands in a place
    // that was kept for it.
    [Fact]
    public void NothingMovesWhenAChoiceIsAnswered()
    {
        var parts = Source("AndroidSliceShell.AnswerParts.Compose.cs");
        var choice = SourceSlice.Between(parts, "private ComposableNode ListedChoice(", "private static ComposableNode HearButton(");
        Assert.Contains("hidden ? \" \" : said, two ? 28 : 22,", choice);
        Assert.Contains("var marked = new Box { Modifier.Size(24) };", choice);
        Assert.Contains("button, new HorizontalDivider { Color = palette.Border } };", choice);
        Assert.Contains("ControlHeight, 120) : 56;", Source("AndroidSliceShell.RoundParts.Compose.cs"));
        Assert.Contains("KeptPlace(Action(Localize(NativeText.QuizNext), \"native.quiz.next.place\"", Question);
        Assert.Contains("SteadyTitle(NativeAccess.QuizFeedback, verdict.Title, two", Question);
        Assert.Contains("SteadyTitle(\"native.quiz.instruction\", QuizInstruction(state, prompt), two", Question);
        Assert.Contains("Steady: !typed", Question);
        // An answer is not another page, which would begin at its top.
        Assert.Contains("QuizIsSteady(state) ? \"choices\" :", Source("AndroidSliceShell.Quiz.Compose.cs"));
    }

    // A picture that comes with the answer stands with what is said of it. In one column those lines keep their
    // distance, or a sentence that was open would move; in two, its button stays where it is tapped.
    [Fact]
    public void APictureThatComesWithTheAnswerMovesNothing()
    {
        var came = SourceSlice.Between(Question, "        if (QuizPictureCame(state))\n        {", "FeedbackMnemonicText");
        Assert.Contains("two ? Alignment.Vertical.Bottom : Alignment.Vertical.Top", came);
        Assert.Contains("photo ?? new Box()", came);
        Assert.Contains("new Column(Arrangement.SpacedBy(12)) { Modifier.Weight(1f) }", came);
    }

    // The word that was mixed up with this one is named, in one column too.
    [Fact]
    public void TheMixedUpWordIsNamed() =>
        Assert.Contains("if (verdict is { Caption: { } caption, Detail: { } detail })\n", Question);

    // Opened before the answer or shown for a right one, the word in a sentence is one piece in one place.
    [Fact]
    public void AnOpenedSentenceStaysAsItIsWhenTheAnswerIsRight()
    {
        Assert.Equal(3, Question.Split("QuizInASentence(").Length - 1);
        Assert.Contains("if (verdict.IsRight && state is { SentenceHintsExpanded: true, SentenceHints.IsDefaultOrEmpty: false })\n            said = QuizInASentence(", Question);
        Assert.Contains("return two ? [.. lines, .. said] : [.. said, .. lines];", Question);
    }

    // Over a list stands a band with its name, not one more meaning.
    [Fact]
    public void GroupsHaveABandWithTheirName()
    {
        var band = SourceSlice.Between(Source("AndroidSliceShell.ActivityScreen.Compose.cs"), "private ComposableNode ActivityGroupTitle(", "private ActivityPage ActivityStopped(");
        Assert.Contains("FontWeight.Bold", band);
        Assert.Contains("palette.Elevated", band);
        Assert.Contains("semantics.Heading()", band);
        foreach (var part in new[] { "Quiz.Rounds", "Cloze", "SentenceParts", "Translation", "WordAssociation" })
            Assert.Contains("ActivityGroupTitle(", Source($"AndroidSliceShell.{part}.Compose.cs"));
    }

    // An answer that is marked whole has room inside its box, which the size of its text leaves free.
    [Fact]
    public void AnAnswerMarkedWholeHasRoomAroundIt()
    {
        var squares = Source("AndroidSliceShell.WordSquares.Compose.cs");
        Assert.Contains("whole ? MarkInset : 3, vertical: whole ? 4 : 0", squares);
        Assert.Contains("(width - 2 * MarkInset) /", squares);
    }

    // Issue 235: a quiz that opens with every word Known says so, not "0 of 0 right". Issue 245: a word
    // the learner marked Known is neither right nor missed.
    [Fact]
    public void WordsThatAreKnownAreSaidToBeKnown()
    {
        var rounds = Source("AndroidSliceShell.Quiz.Rounds.Compose.cs");
        Assert.Contains("state.AllWordsKnown ? QuizAllKnownPage(state, two, palette) : QuizSummaryPage(state, two, palette)", Source("AndroidSliceShell.Quiz.Compose.cs"));
        Assert.Contains("\".all-known\", Localize(NativeText.QuizAllKnown)", rounds);
        Assert.Contains("QuizRoundWords(\"known\", Localize(\"Vocabulary_Known\"), said.Known", rounds);
    }

    // Issue 788: at large text sizes a word and what was answered to it go over each other.
    [Fact]
    public void AMissedWordStacksWhatWasAnswered_AtLargeTextSizes() => Assert.Matches(@"if \(ActivityStacks\)\s+return ActivityBeside\(",
        SourceSlice.Between(Source("AndroidSliceShell.Quiz.Rounds.Compose.cs"), "private ComposableNode QuizMissedRow(", "private Column QuizNamed("));

    private static string Question => Source("AndroidSliceShell.Quiz.Question.Compose.cs");

    private static string Source(string file) => File.ReadAllText(Path.Combine(typeof(AndroidQuizScreenContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, file)).ReplaceLineEndings("\n");
}
