using System.Runtime.CompilerServices;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Voice and Quiz page by language on the iOS head (docs/settings-by-language.md, "Quiz
/// and voice"): the picker at its top on the Settings list's scope, the marks under each quiz
/// control, the voice of one language, and the controller wiring. What the page holds is in
/// NativeQuizSettingsByLanguageTests and NativeSettingsOwnerTests.
/// </summary>
public sealed class NativeQuizSettingsByLanguageContractTests
{
    [Fact]
    public void ThePage_HasTheScopePickerAtItsTop_OnTheSettingsListsScope()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        // Only for a learner of two or more languages, above the first section.
        var scope = SourceSlice.Between(quiz, "if (view is { Scopes.Count: > 0 })",
            "new Section(\"native.settings.quiz.section.voice\")");
        Assert.Contains("new Section(\"native.settings.quiz.section.scope\")", scope);
        var picker = SourceSlice.From(scope, "new Picker(NativeQuizSettingsAccess.Scope)");
        Assert.Contains("Style = \"segmented\"", picker);
        // A segmented picker hides its title: the segments are named by it.
        Assert.Contains("AccessibilityText = text(LanguageSettingsView.ScopeLabelKey)", picker);
        Assert.Contains("Options = LanguageSettingsSections.Options(view.Scopes)", picker);
        Assert.Contains("Selection = view.ScopeSelection", picker);
        Assert.Contains("Changed = selectScope", picker);
        Assert.Contains("NativeQuizSettingsAccess.ScopeHint, view.ScopeHint", scope);
        // The picker's own ID: on an iPad the Settings list's picker is on screen beside it.
        Assert.NotEqual(NativeLanguageSettingsAccess.Scope, NativeQuizSettingsAccess.Scope);

        // One scope for both pickers: the page's values are the list coordinator's.
        var app = Source("App/AppRootComponent.cs");
        var page = SourceSlice.Between(app, "_quiz = new QuizSettingsComponent(", "_appearance = new AppearanceComponent(");
        Assert.Contains("controller.SelectLanguageSettingsScope", page);
        Assert.Contains("controller.ResetQuizSetting", page);
        Assert.Contains("controller.RetryLanguageSettings", page);
        Assert.Contains("() => controller.QuizSettingsEnabled", page);
        var controller = Source("App/AppController.cs");
        var open = SourceSlice.Between(controller, "internal void OpenSettingsPage(", "internal void CloseSettingsPage()");
        Assert.Contains("if (LanguageSettings.Phase == LanguageSettingsPhase.Closed)", open);
        Assert.Contains("_languageSettings);", SourceSlice.From(open, "new SettingsCoordinator("));
        // The voices of the language shown, which then follow the scope.
        Assert.Contains("_settings.LoadVoicesAsync(_lifetime.Token)", open);
    }

    [Fact]
    public void EveryQuizControl_KeepsItsId_AndDrawsItsMarksUnderIt()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        // The pickers and the slider keep their IDs in the page; the switches take theirs
        // from the setting's name.
        foreach (var id in new[]
                 {
                     "new Picker(\"native.settings.quiz.voice-language\")", "new Picker(\"native.settings.quiz.voice\")",
                     "new Picker(\"native.settings.quiz.direction\")", "new Picker(\"native.settings.quiz.hide-choices-delay\")",
                     "new Slider(\"native.settings.quiz.duration\")", "\"native.settings.quiz.save\"",
                     "\"native.settings.quiz.feedback\"", "\"native.settings.form\"",
                 })
            Assert.Contains(id, quiz);
        var toggle = SourceSlice.From(quiz, "private Toggle Switch(string name, bool isOn, bool enabled,");
        Assert.Contains("new(NativeQuizSettingsAccess.Control(name))", toggle);
        Assert.Contains("Title = text(QuizSettingsView.TitleKey(name))", toggle);
        Assert.Contains("IsEnabled = enabled,", toggle);
        foreach (var (name, id) in new[]
                 {
                     (LearnerSettings.QuizDirection, "native.settings.quiz.direction"),
                     (LearnerSettings.QuizChoicesRevealMs, "native.settings.quiz.hide-choices-delay"),
                     (LearnerSettings.QuizAdvanceMs, "native.settings.quiz.duration"),
                 })
            Assert.Equal(id, NativeQuizSettingsAccess.Control(name));

        // Marks: "Only for Korean" with its reset, or which languages hold their own value.
        var marks = SourceSlice.Between(quiz, "IEnumerable<Element> Marks(string name)", "StyledText Help(");
        Assert.Contains("LanguageSettingsSections.Marks(", marks);
        Assert.Contains("NativeQuizSettingsAccess.Control(name), view?.Mark(name), enabled, () => resetSetting(name)", marks);
        foreach (var setting in new[]
                 {
                     nameof(LearnerSettings.QuizDirection), nameof(LearnerSettings.QuizAutoplayWord),
                     nameof(LearnerSettings.QuizMnemonic), nameof(LearnerSettings.QuizChoicesHidden),
                     nameof(LearnerSettings.QuizChoicesRevealMs), nameof(LearnerSettings.ReferenceTranslationsHidden),
                     nameof(LearnerSettings.QuizPromptText), nameof(LearnerSettings.QuizPromptAudio),
                     nameof(LearnerSettings.QuizPromptPhoto), nameof(LearnerSettings.QuizAdvanceMs),
                 })
            Assert.Contains($"Marks(LearnerSettings.{setting})", quiz);
        Assert.Equal(LearnerSettings.QuizNames.Count,
            System.Text.RegularExpressions.Regex.Matches(quiz, @"Marks\(LearnerSettings\.\w+\)").Count);
        // A switch's marks are the rows after it; the direction's come before its help line.
        Assert.True(quiz.IndexOf("Marks(LearnerSettings.QuizDirection)", StringComparison.Ordinal)
            < quiz.IndexOf("\"native.settings.quiz.direction.help\"", StringComparison.Ordinal));

        var shared = SourceSlice.Between(Source("Views/Settings/LanguageSettingsSections.cs"),
            "internal static IEnumerable<Element> Marks(AppStyle style", "private static Picker Choice(");
        Assert.Contains("style.Text(NativeLanguageSettingsAccess.Own(id), onlyFor", shared);
        var reset = SourceSlice.From(shared, "new ActionButton(NativeLanguageSettingsAccess.Reset(id))");
        Assert.Contains("Title = mark.ResetTitle", reset);
        // The reset names its setting to VoiceOver: several are on the page.
        Assert.Contains("AccessibilityText = mark.ResetAccessibilityText", reset);
        Assert.Contains("IsEnabled = enabled,", reset);
        Assert.Contains("Action = reset,", reset);
        Assert.Contains("style.Text(NativeLanguageSettingsAccess.Note(id), note", shared);
    }

    [Fact]
    public void AVoiceBelongsToOneLanguage_SoALanguageShownByItselfHasNoLanguagePicker()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        var language = SourceSlice.Between(quiz, "if (state.Scope is null && quiz.VoiceLanguage.Length > 0)",
            "if (state.VoiceLoading)");
        Assert.Contains("new Picker(\"native.settings.quiz.voice-language\")", language);
        Assert.Contains("Changed = selectVoiceLanguage", language);
        // The app offers voices for these five, whatever the learner studies.
        Assert.Contains("NativeQuizSettings.Languages.Select(", language);
        Assert.Equal(new[] { "Korean", "English", "French", "German", "Spanish" }, NativeQuizSettings.Languages.ToArray());
        var voice = SourceSlice.From(quiz, "new Picker(\"native.settings.quiz.voice\")");
        Assert.Contains("Changed = value => quizChanged(draft => draft with { VoiceId = value })", voice);
    }

    [Fact]
    public void WithoutTheLearnersSettings_ThePageSaysSo_AndItsControlsAreOff()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        Assert.Contains("var enabled = view is not null && readEnabled();", quiz);
        var loading = SourceSlice.Between(quiz, "if (state.IsLoading)", "else if (state.LoadFailed)");
        Assert.Contains("new Progress(NativeQuizSettingsAccess.Status)", loading);
        Assert.Contains("AccessibilityText = text(\"Common_Loading\")", loading);
        var failed = SourceSlice.Between(quiz, "else if (state.LoadFailed)", "if (view is { Scopes.Count: > 0 })");
        Assert.Contains("text(LanguageSettingsCoordinator.LoadFailedKey), NativeMessageKind.Error", failed);
        var retry = SourceSlice.From(failed, "new ActionButton(NativeQuizSettingsAccess.Retry)");
        Assert.Contains("Title = text(NativeText.Retry)", retry);
        Assert.Contains("Action = retry", retry);
        // Every control that takes a change is off with them.
        Assert.Equal(7, System.Text.RegularExpressions.Regex.Matches(quiz, @"IsEnabled = enabled,").Count);
        Assert.Contains("enabled && !state.VoiceLoading, saveQuiz", quiz);

        var controller = Source("App/AppController.cs");
        Assert.Contains("internal bool QuizSettingsEnabled => !IsBusy && !LanguageSettings.IsSaving;", controller);
        // A change that was not taken draws its control again from what is stored.
        var edit = SourceSlice.Between(controller, "internal void EditQuiz(", "internal bool QuizSettingsEnabled");
        Assert.Contains("if (_settings?.Edit(change) != true)", edit);
        Assert.Contains("Publish();", edit);
        // The page is drawn from the list's settings: it closes with them.
        var close = SourceSlice.From(Source("App/AppController.LanguageSettings.cs"), "private void CloseLanguageSettings()");
        Assert.Contains("CloseSettings();", close);
    }

    [Fact]
    public void TheStudyHeadersSwitchAndTheProfileSave_ApplyTheSettingsThroughTheSharedCoordinator()
    {
        // The shared ProfileCoordinator applies after its save; the head only hands it the service.
        foreach (var file in new[] { "App/AppController.StudyBoard.cs", "App/AppController.Profile.cs" })
            Assert.Contains("GetRequiredService<DeviceStudySettings>()",
                SourceSlice.From(Source(file), "new ProfileCoordinator("));
        Assert.Contains("GetRequiredService<DeviceStudySettings>()",
            SourceSlice.From(Source("App/AppController.LanguageSettings.cs"), "new LanguageSettingsCoordinator("));
        Assert.Contains("services.AddSingleton<DeviceStudySettings>();", Source("NativeServices.cs"));
        // No head code writes the quiz or voice preferences.
        foreach (var file in Directory.EnumerateFiles(HeadPath, "*.cs", SearchOption.AllDirectories)
                     .Where(path => !path.Contains("/obj/", StringComparison.Ordinal)
                         && !path.Contains("/bin/", StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("SetVoiceForLanguage(", source);
            Assert.DoesNotContain("VocabularyQuizPreferences>()", source.Replace("AddSingleton<VocabularyQuizPreferences>()", ""));
        }
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
