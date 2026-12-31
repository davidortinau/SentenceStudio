using System.Reflection;
using System.Text.RegularExpressions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 790 (from issue 757): the Compose quiz settings carry the Hide answer choices switch
/// and the Compose quiz draws hidden options behind Show answers. The Compose code needs the
/// Android workload to run, so these read the head's source the way its other contract tests do.
/// </summary>
public sealed class AndroidHiddenChoicesContractTests
{
    [Fact]
    public void QuizSettingsDrawTheHideChoicesSwitchThatEditsTheDraft()
    {
        var settings = Source("AndroidSliceShell.Settings.Compose.cs");
        // The switch of a setting is titled and tagged by the setting's name.
        var row = Regex.Match(settings,
            @"Switch\(LearnerSettings\.QuizChoicesHidden,\s*quiz\.HideChoices,\s*value => draft => draft with \{ HideChoices = value \}\)");
        Assert.True(row.Success);
        Assert.Contains("value, chosen => EditQuizSettings(change(chosen)), enabled, palette));", settings);
        Assert.Equal("Settings_HideQuizChoices", QuizSettingsView.TitleKey(LearnerSettings.QuizChoicesHidden));
        Assert.Equal("native.settings.quiz.hide-choices",
            NativeQuizSettingsAccess.Control(LearnerSettings.QuizChoicesHidden));
    }

    [Fact]
    public void HiddenChoicesShowAnswersFirstAndATileTapRevealsToo()
    {
        var quiz = Source("AndroidSliceShell.Quiz.Question.Compose.cs");
        Assert.Contains("state is { ChoicesHidden: true, Phase: NativePhase.Ready }", quiz);
        Assert.Contains("Localize(\"NativeVocabQuiz_ShowChoices\"), \"native.quiz.choices.reveal\", RevealQuizChoices", quiz);
        Assert.Contains("hidden ? RevealQuizChoices : () => AnswerQuiz(choice.Text)", quiz);

        var shell = Source("AndroidSliceShell.Quiz.cs");
        Assert.Contains("_quiz.RevealChoices()", shell);
    }

    [Fact]
    public void QuizSettingsDrawTheRevealDelayUnderTheSwitchOnlyWhileChoicesAreHidden()
    {
        // Issue 789, as iOS QuizSettingsComponent: the four approved delays, stored through the
        // shared draft like the other quiz settings, with the Only-for/reset marks.
        var settings = Source("AndroidSliceShell.Settings.Compose.cs");
        var hidden = settings.IndexOf("Switch(LearnerSettings.QuizChoicesHidden", StringComparison.Ordinal);
        var gate = settings.IndexOf("if (quiz.HideChoices)", StringComparison.Ordinal);
        var translations = settings.IndexOf("Switch(LearnerSettings.ReferenceTranslationsHidden", StringComparison.Ordinal);
        Assert.True(hidden >= 0 && gate > hidden && translations > gate);
        var block = settings[gate..translations];
        Assert.Contains("MoreSegments(NativeQuizSettingsAccess.Control(LearnerSettings.QuizChoicesRevealMs)", block);
        Assert.Contains("LearnerSettings.QuizChoicesRevealDelaysMs", block);
        Assert.Equal([0, 3000, 5000, 10000], LearnerSettings.QuizChoicesRevealDelaysMs);
        Assert.Contains("\"Settings_HideQuizChoicesDelayTapOnly\"", block);
        Assert.Contains("\"Settings_HideQuizChoicesDelaySeconds\"", block);
        Assert.Contains("quiz.HideChoicesRevealDelayMs.ToString(CultureInfo.InvariantCulture)", block);
        Assert.Contains("EditQuizSettings(draft => draft with", block);
        Assert.Contains("HideChoicesRevealDelayMs = int.Parse(value, CultureInfo.InvariantCulture)", block);
        Assert.Contains("Marks(LearnerSettings.QuizChoicesRevealMs);", block);
        Assert.Equal("native.settings.quiz.hide-choices-delay",
            NativeQuizSettingsAccess.Control(LearnerSettings.QuizChoicesRevealMs));
        Assert.Equal("Settings_HideQuizChoicesDelayLabel",
            QuizSettingsView.TitleKey(LearnerSettings.QuizChoicesRevealMs));
    }

    [Fact]
    public void HiddenChoicesRevealThemselvesAfterTheDelayOncePerTurn()
    {
        var shell = Source("AndroidSliceShell.cs");
        // Every state the head draws schedules (or cancels) the turn's timer.
        Assert.Matches(@"Quiz = state;\s*ScheduleChoicesReveal\(state\);", shell);

        var quiz = Source("AndroidSliceShell.Quiz.cs");
        var schedule = SourceSlice.Between(quiz, "private void ScheduleChoicesReveal(", "private async Task RunChoicesRevealAsync(");
        Assert.Contains("state.ChoicesRevealDelayMs <= 0", schedule);
        Assert.Contains("if (!state.ChoicesHidden)", schedule);
        Assert.Contains("CancelChoicesReveal();", schedule);
        Assert.Contains("string.Equals(_choicesRevealTurnId, turn, StringComparison.Ordinal)", schedule);
        Assert.Contains("CreateLinkedTokenSource(_lifetime.Token)", schedule);

        var run = SourceSlice.Between(quiz, "private async Task RunChoicesRevealAsync(", "private void CancelChoicesReveal()");
        Assert.Contains("await Task.Delay(delayMs, cancellation.Token);", run);
        // A late timer never reveals another turn's options or shows the presenter's refusal.
        Assert.Contains("quiz.State is not { ChoicesHidden: true, Phase: NativePhase.Ready } current", run);
        Assert.Contains("current.TurnId != turn", run);
        Assert.Contains("ApplyQuizState(quiz.RevealChoices(turn));", run);

        // Leaving the quiz, another account or another quiz stops it.
        var reset = SourceSlice.Between(quiz, "private void ResetQuizHeadState()", "private void NoteQuizResult(");
        Assert.Contains("CancelChoicesReveal();", reset);
    }

    [Fact]
    public void AHiddenTileDrawsNoReadableText()
    {
        var choice = SourceSlice.Between(Source("AndroidSliceShell.AnswerParts.Compose.cs"),
            "private ComposableNode ListedChoice(", "private static ComposableNode HearButton(");
        // Neither drawn nor named to TalkBack; Show answers is the button that says what to do.
        Assert.Contains("hidden ? \" \" : said", choice);
        Assert.Contains("hidden ? place.ClearAndSetSemantics(string.Empty)", choice);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidHiddenChoicesContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
