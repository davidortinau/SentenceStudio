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
        var quiz = Source("AndroidSliceShell.Quiz.Compose.cs");
        Assert.Contains("state.ChoicesHidden && state.Phase == NativePhase.Ready", quiz);
        Assert.Contains("\"NativeVocabQuiz_ShowChoices\"", quiz);
        Assert.Contains("\"native.quiz.choices.reveal\", RevealQuizChoices", quiz);
        Assert.Contains("_ => RevealQuizChoices(), canChoose, hidden: true", quiz);

        var shell = Source("AndroidSliceShell.Quiz.cs");
        Assert.Contains("_quiz.RevealChoices()", shell);
    }

    [Fact]
    public void AHiddenTileDrawsNoReadableText()
    {
        var visual = Source("AndroidSliceShell.Visual.cs");
        Assert.Contains("Modifier.Alpha(0f).ClearAndSetSemantics(string.Empty)", visual);
        Assert.Contains("accessibleName = Localize(\"NativeVocabQuiz_ShowChoices\")", visual);
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidHiddenChoicesContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
