using System.Runtime.CompilerServices;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Settings by language on the iOS head (docs/settings-by-language.md, "Native heads: quiz and
/// voice"): the Settings menu, the Languages page with its Language row and voices, the Quiz
/// page on the same language, and the Profile page without a target language. What the pages
/// hold is in NativeQuizSettingsByLanguageTests and NativeSettingsOwnerTests.
/// </summary>
public sealed class NativeQuizSettingsByLanguageContractTests
{
    [Fact]
    public void TheSettingsMenu_StartsWithTheProfile_ThenAppearanceLanguagesQuiz()
    {
        var app = Source("App/AppRootComponent.cs");
        var list = SourceSlice.Between(app, "new Form(\"native.settings.sidebar.form\")", "}, \"native.settings.sidebar\")),");
        // The settings by language left the list: the Profile card is its first section.
        Assert.DoesNotContain("LanguageSettingsSections", list);
        var order = new[]
        {
            "new Section(\"native.settings.profile.section\")",
            "NavRow(\"native.settings.row.appearance\"",
            "NavRow(\"native.settings.row.languages\", \"globe\", text(LanguageSettingsView.PageTitleKey), _controller.OpenLanguages",
            // The Quiz row keeps the ID it had as Voice and Quiz.
            "NavRow(\"native.settings.row.voice-quiz\", \"checklist\", text(QuizSettingsView.PageTitleKey), _controller.OpenQuizSettings",
            "NavRow(\"native.settings.row.learning-mode\"",
            ".. CoachSection(),",
            "SyncNowRow()",
            "NavRow(\"native.settings.row.about\"",
        }.Select(marker => (marker, at: list.IndexOf(marker, StringComparison.Ordinal))).ToArray();
        Assert.All(order, row => Assert.True(row.at >= 0, row.marker));
        Assert.Equal(order.Select(row => row.at).Order(), order.Select(row => row.at));
        Assert.StartsWith("new Section(\"native.settings.profile.section\")",
            list[list.IndexOf("new Section(", StringComparison.Ordinal)..]);
        Assert.Contains("selected: SettingsSelected(NativeSettingsPage.Languages)", list);
        Assert.Equal("Settings_LanguagesSection", LanguageSettingsView.PageTitleKey);
        Assert.Equal("Settings_QuizSection", QuizSettingsView.PageTitleKey);
        Assert.DoesNotContain("Settings_VoiceQuizSection", app);
        Assert.DoesNotContain("Settings_VoiceQuizSection", Source("Views/Settings/QuizSettingsComponent.cs"));

        // The page beside the list (iPad) or pushed over it (iPhone), like the other pages.
        Assert.Contains("NativeSettingsPage.Languages => new ComponentHost(\"native.settings.languages.host\", _languages),", app);
        Assert.Contains("case NativeSettingsPage.Languages: _languages.Render(\"languages\"); break;", app);
        var page = SourceSlice.Between(Source("Views/Settings/LanguageSettingsSections.cs"),
            "internal sealed class LanguagesComponent(", "internal static class LanguageSettingsSections");
        Assert.Contains("AppFormPage.Screen(new Form(AppFormPage.FormId)", page);
        Assert.Contains("Title = AppController.Text(LanguageSettingsView.PageTitleKey),", page);
        Assert.Contains("Children = LanguageSettingsSections.Build(controller),", page);
    }

    [Fact]
    public void TheLanguageRow_IsAMenuOnBothPages_OnOneChoice()
    {
        var languages = Source("Views/Settings/LanguageSettingsSections.cs");
        var row = SourceSlice.Between(languages, "internal static Section ScopeSection(", "private static IEnumerable<Element> Voice(");
        var picker = SourceSlice.From(row, "new Picker(pickerId)");
        // The control the voice language had: a menu in a row, which has room for every name.
        Assert.Contains("Style = \"menu\"", picker);
        Assert.DoesNotContain("segmented", row);
        Assert.Contains("Title = text(LanguageSettingsView.ScopeMenuLabelKey)", picker);
        Assert.Contains("Options = Options(LanguageSettingsView.ScopeMenu(scopes, text))", picker);
        Assert.Contains("Selection = selection", picker);
        Assert.Contains("IsEnabled = enabled", picker);
        Assert.Contains("Changed = select", picker);
        Assert.Contains("style.Text(hintId, hint ?? string.Empty", row);

        // The Languages page: only for a learner of two or more languages, first on the page.
        var build = SourceSlice.Between(languages, "internal static Element[] Build(", "internal static Section ScopeSection(");
        Assert.Contains("if (view.Scopes.Count > 0)", build);
        Assert.Contains("ScopeSection(style, Id + \".scope.section\", NativeLanguageSettingsAccess.Scope,", build);
        Assert.Contains("enabled, controller.SelectLanguageSettingsScope));", build);
        Assert.True(build.IndexOf("ScopeSection(", StringComparison.Ordinal)
            < build.IndexOf("Id + \".each.section\"", StringComparison.Ordinal));

        // The Quiz page: the same row with its own IDs, above its first section, on the same choice.
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        var scope = SourceSlice.Between(quiz, "if (view is { Scopes.Count: > 0 })",
            "new Section(\"native.settings.quiz.section.voice\")");
        Assert.Contains("LanguageSettingsSections.ScopeSection(style, \"native.settings.quiz.section.scope\",", scope);
        Assert.Contains("NativeQuizSettingsAccess.Scope, NativeQuizSettingsAccess.ScopeHint,", scope);
        Assert.Contains("view.Scopes, view.ScopeSelection, view.ScopeHint, enabled, selectScope));", scope);
        Assert.NotEqual(NativeLanguageSettingsAccess.Scope, NativeQuizSettingsAccess.Scope);
        var app = Source("App/AppRootComponent.cs");
        var page = SourceSlice.Between(app, "_quiz = new QuizSettingsComponent(", "_appearance = new AppearanceComponent(");
        Assert.Contains("controller.SelectLanguageSettingsScope", page);
        Assert.Contains("controller.ResetQuizSetting", page);
        Assert.Contains("controller.RetryLanguageSettings", page);
        Assert.Contains("() => controller.QuizSettingsEnabled", page);
        var controller = Source("App/AppController.cs");
        var open = SourceSlice.Between(controller, "internal void OpenSettingsPage(", "internal void CloseSettingsPage()");
        Assert.Contains("if (LanguageSettings.Phase == LanguageSettingsPhase.Closed)", open);
        Assert.Contains("_languageSettings, allowVoiceDiscovery: false);", SourceSlice.From(open, "new SettingsCoordinator("));
    }

    [Fact]
    public void TheVoices_AreOnTheLanguagesPage_OneRowForALanguage_AndNotOnTheQuizPage()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        foreach (var gone in new[] { "native.settings.quiz.voice-language", "\"native.settings.quiz.voice\"",
                     "native.settings.quiz.voices", "selectVoiceLanguage", "VoiceOptions", "VoiceLoading", "VoiceErrorKey" })
            Assert.DoesNotContain(gone, quiz);

        var languages = Source("Views/Settings/LanguageSettingsSections.cs");
        var build = SourceSlice.Between(languages, "internal static Element[] Build(", "internal static Section ScopeSection(");
        // After the Study section, with what a failed store says above it.
        var section = SourceSlice.From(build, "var voices = controller.LanguageVoices.Rows.SelectMany(");
        Assert.True(build.IndexOf("Id + \".study.section\"", StringComparison.Ordinal)
            < build.IndexOf("var voices = controller.LanguageVoices.Rows", StringComparison.Ordinal));
        Assert.Contains("AddStatus(LearnerSettings.Voice);", section);
        Assert.Contains("new Section(Id + \".voice.section\") { Children = voices }", section);
        var voice = SourceSlice.From(languages, "private static IEnumerable<Element> Voice(");
        Assert.Contains("new Progress(NativeLanguageVoicesAccess.Loading(row.Language))", voice);
        Assert.Contains("AccessibilityText = text(\"Common_Loading\")", voice);
        var picker = SourceSlice.From(voice, "new Picker(NativeLanguageVoicesAccess.Voice(row.Language))");
        Assert.Contains("Title = row.Title(text),", picker);
        Assert.Contains("Style = \"menu\",", picker);
        Assert.Contains("IsEnabled = enabled,", picker);
        Assert.Contains("Options = Options(row.Choices(text)),", picker);
        Assert.Contains("Selection = row.Selected,", picker);
        Assert.Contains("Changed = voice => controller.SetLanguageVoice(row.Language, voice),", picker);
        Assert.Contains("NativeLanguageVoicesAccess.Error(row.Language), text(error)", voice);
        // No second language picker: the row is the voice of the language shown.
        Assert.DoesNotContain("NativeQuizSettings.Languages", languages);
        Assert.Equal("native.settings.language.voice.korean", NativeLanguageVoicesAccess.Voice("Korean"));
        Assert.Equal("native.settings.language.voice.english.loading", NativeLanguageVoicesAccess.Loading("English"));
        Assert.Equal("native.settings.language.voice.english.error", NativeLanguageVoicesAccess.Error("English"));

        var controller = Source("App/AppController.LanguageSettings.cs");
        Assert.Contains("_languageVoices = new LanguageVoicesCoordinator(_languageSettings,", controller);
        Assert.Contains("SaveLanguageSetting(_ => voices.SetAsync(language, voice, _lifetime.Token));", controller);
        Assert.Contains("voices.Dispose();", SourceSlice.From(controller, "private void CloseLanguageSettings()"));
        var open = SourceSlice.Between(Source("App/AppController.cs"), "internal void OpenSettingsPage(", "internal void CloseSettingsPage()");
        Assert.Contains("if (page == NativeSettingsPage.Languages)\n            _languageVoices?.Open(owner);", open);
    }

    [Fact]
    public void TheProfilePage_HasNoTargetLanguage_AndNativeLanguageIsPersonalInformation()
    {
        var profile = SourceSlice.Between(Source("Views/Settings/SettingsPagesComponents.cs"),
            "internal sealed class ProfileComponent(", "internal sealed class LearningModeComponent(");
        foreach (var gone in new[] { "native.profile.language.target", "SetTargetLanguage", "Profile_TargetLanguage",
                     "\"native.profile.languages\"", "Profile_LanguageSettings" })
            Assert.DoesNotContain(gone, profile);
        var personal = SourceSlice.Between(profile, "new Section(\"native.profile.personal\")", "var changing = controller.IsChangingPassword;");
        Assert.True(personal.IndexOf("\"native.profile.email.readonly\"", StringComparison.Ordinal)
            < personal.IndexOf("Choice(\"native.profile.language.native\", editable, text(\"Profile_NativeLanguage\")", StringComparison.Ordinal));
        Assert.Contains("profile.SetNativeLanguage(value)", personal);
    }

    [Fact]
    public void TheStudySwitch_AddsALanguage_AndTheStartViewKeepsTheSwitch()
    {
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");
        var language = SourceSlice.Between(board, "internal static Element Language(", "// ---- Focus column");
        // A learner of one language has the menu too, when there is a language to add.
        Assert.Contains("if (state.StudyLanguages.Length < 2 && state.AddableLanguages.IsDefaultOrEmpty)\n            return heading;", language);
        var add = SourceSlice.From(language, "new Section(Prefix + \".language.add\")");
        Assert.Contains("Title = Text(NativeStudyStart.AddLanguageKey),", add);
        Assert.Contains("new ActionButton(Prefix + \".language.add.\" + language.ToLowerInvariant())", add);
        Assert.Contains("Title = AppController.LanguageName(language),", add);
        Assert.Contains("Action = () => controller.SwitchStudyLanguage(language),", add);
        Assert.True(language.IndexOf("Changed = controller.SwitchStudyLanguage,", StringComparison.Ordinal)
            < language.IndexOf("new Section(Prefix + \".language.add\")", StringComparison.Ordinal));
        // One path for a switch and an addition: the profile save, which applies the settings.
        var path = SourceSlice.From(Source("App/AppController.StudyBoard.cs"), "internal void SwitchStudyLanguage(string language)");
        Assert.Contains("|| !Dashboard.OffersLanguage(language))", path);
        Assert.Contains("!scope.TryGetUserProfileId(out var active)", path);
        Assert.Contains("&& profile.SetTargetLanguage(language)", path);
        Assert.Contains("GuidedLaunchErrorKey = \"Study_LanguageUnavailable\";", path);
        Assert.Contains("await RefreshProfileSummaryAsync();", path);

        var welcome = SourceSlice.Between(Source("Views/Dashboard/DashboardSections.cs"),
            "private static IEnumerable<Element> Welcome(", "internal static string PlanErrorText(");
        Assert.Contains("if (state.StudyLanguages.Length > 1 || !state.AddableLanguages.IsDefaultOrEmpty)", welcome);
        Assert.Contains("Children = [StudyBoardComponent.Language(controller, style, state)],", welcome);
        Assert.Contains("NativeStudyStart.Title(state, Text)", welcome);
        Assert.Contains("NativeStudyStart.Description(state, Text)", welcome);
        Assert.Contains("controller.CreateDashboardStarter, enabled: !busy && !starterBusy", welcome);
        Assert.Contains("controller.OpenResourceCreateFromStudy, AppButtonRole.Secondary,\n                enabled: !busy && !starterBusy", welcome);
        Assert.Contains("text(NativeStudyStart.PageTitleKey(_controller.Dashboard))", Source("App/AppRootComponent.cs"));
    }

    [Fact]
    public void EveryQuizControl_KeepsItsId_AndDrawsItsMarksUnderIt()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        // The pickers and the slider keep their IDs in the page; the switches take theirs
        // from the setting's name.
        foreach (var id in new[]
                 {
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
        // The two segmented pickers, the slider and the switches; the Language row and Save take it too.
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(quiz, @"IsEnabled = enabled,").Count);
        Assert.Contains("view.Scopes, view.ScopeSelection, view.ScopeHint, enabled, selectScope));", quiz);
        Assert.Contains("enabled, saveQuiz),", quiz);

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
