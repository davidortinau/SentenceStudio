using System.Reflection;
using System.Text.RegularExpressions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Compose head's part of settings by language, step 3 (docs/settings-by-language.md,
/// "Native heads: quiz and voice"), as the Captain grouped Settings on 2026-12-17: the list
/// starts with the profile row and has a Languages and a Quiz page; both pages start with the
/// same Language menu; the voices are on the Languages page; Profile has no Target Language;
/// the Study header switches and adds a language. The Compose code needs the Android workload
/// to run, so these read the head's source the way its other contract tests do; what the
/// shared coordinators and views decide is tested in SentenceStudio.Native.Tests.
/// </summary>
public sealed class AndroidQuizSettingsByLanguageContractTests
{
    private const string Pages = "AndroidSliceShell.SettingsPages.Compose.cs";
    private const string Languages = "AndroidSliceShell.LanguageSettings.Compose.cs";
    private const string LanguagesWiring = "AndroidSliceShell.LanguageSettings.cs";
    private const string Quiz = "AndroidSliceShell.Settings.Compose.cs";
    private const string Study = "AndroidSliceShell.StudyLanguage.Compose.cs";

    [Fact]
    public void TheSettingsListStartsWithTheProfileRow_ThenAppearanceLanguagesQuiz()
    {
        var pages = Source(Pages);
        var list = SourceSlice.FromTo(pages,
            "private ComposableNode SettingsList(", "private static ComposableNode SettingsGroup(");
        var order = new[]
        {
            "SettingsProfileRow(palette,", "PageRow(NativeSettingsPage.Appearance,",
            "PageRow(NativeSettingsPage.Languages,", "PageRow(NativeSettingsPage.VoiceQuiz,",
            "PageRow(NativeSettingsPage.LearningMode,", "\"native.settings.row.coach\"", "SyncNowRow(palette)",
            "\"native.settings.row.about\"",
        }.Select(marker => list.IndexOf(marker, StringComparison.Ordinal)).ToArray();
        Assert.All(order, position => Assert.True(position >= 0));
        Assert.Equal(order.Order().ToArray(), order);
        // Nothing is above the profile row: the language cards left the list.
        Assert.DoesNotContain("LanguageSettingsCards(", list);
        Assert.Contains("\"native.settings.row.languages\"", list);
        // The Quiz row keeps the ID it had as Voice and Quiz.
        Assert.Contains("\"native.settings.row.voice-quiz\"", list);

        var titles = SourceSlice.FromTo(pages, "private static string SettingsTitleKey(", "};");
        Assert.Contains("NativeSettingsPage.Languages => LanguageSettingsView.PageTitleKey,", titles);
        Assert.Contains("NativeSettingsPage.VoiceQuiz => QuizSettingsView.PageTitleKey,", titles);
        Assert.Equal("Settings_LanguagesSection", LanguageSettingsView.PageTitleKey);
        Assert.Equal("Settings_QuizSection", QuizSettingsView.PageTitleKey);
        foreach (var file in new[] { Pages, Quiz })
            Assert.DoesNotContain("Settings_VoiceQuizSection", Source(file));
    }

    [Fact]
    public void BothPagesStartWithTheSameLanguageMenu_AndShareItsChoice()
    {
        var languages = Source(Languages);
        var quiz = Source(Quiz);
        // One menu, drawn on both pages; each page tags it with its own shared ID.
        Assert.Contains("LanguageScopeMenu(\"settings.language.scope\", NativeLanguageSettingsAccess.Scope, view.Scopes,",
            languages);
        Assert.Contains("LanguageScopeMenu(\"settings.quiz.scope\", NativeQuizSettingsAccess.Scope, view.Scopes,", quiz);
        Assert.Contains("Caption(view.ScopeHint ?? string.Empty, palette, NativeQuizSettingsAccess.ScopeHint)", quiz);
        // Two or more study languages only: the shared view offers no scopes otherwise.
        Assert.Contains("if (view is { Scopes.Count: > 0 })", quiz);
        // The scope row is the first card of the page's settings, above the quiz controls.
        Assert.True(quiz.IndexOf("NativeQuizSettingsAccess.Scope,", StringComparison.Ordinal)
            < quiz.IndexOf("cards.Add(Card(palette, \"native.settings.quiz\"", StringComparison.Ordinal));
        // A menu, not segments, and its choice is the one scope both pages read.
        var menu = SourceSlice.FromTo(languages, "private ComposableNode LanguageScopeMenu(",
            "private ComposableNode LanguageSettingsChoice(");
        Assert.Contains("MoreDropdown(key, tag, Localize(LanguageSettingsView.ScopeMenuLabelKey),", menu);
        Assert.Contains("selection, SelectLanguageSettingsScope, enabled, palette);", menu);
        Assert.DoesNotContain("MoreSegments(", menu);
        Assert.Contains("QuizSettingsView.From(overview, state.Scope, Localize)", quiz);
        // The Quiz page's settings are the Languages page's coordinator's: one scope.
        var open = SourceSlice.FromTo(Source("AndroidSliceShell.More.cs"),
            "var settings = new SettingsCoordinator(scope,", "settings.Changed += OnMoreChanged;");
        Assert.Contains("_languageSettings, allowVoiceDiscovery: false);", open);
    }

    [Fact]
    public void TheVoicesAreOnTheLanguagesPage_ByTheLanguageShown()
    {
        var languages = Source(Languages);
        // The rows are the shared coordinator's: the language shown, or under All languages the
        // learner's own language ("Voice for English"); a language without voices has no row.
        Assert.Contains("foreach (var row in LanguageVoices.Rows)", languages);
        var voice = SourceSlice.FromTo(languages, "private void AddVoice(", "private ComposableNode LanguageScopeMenu(");
        Assert.Contains("var title = row.Title(Localize);", voice);
        Assert.Contains("NativeLanguageVoicesAccess.Loading(language)", voice);
        Assert.Contains("else if (row.Choices(Localize) is { Count: > 0 } choices)", voice);
        Assert.Contains("NativeLanguageVoicesAccess.Voice(language),", voice);
        Assert.Contains("voice => SetLanguageVoice(language, voice), enabled, palette));", voice);
        Assert.Contains("NativeLanguageVoicesAccess.Error(language)", voice);
        // After the study card, with what a store of a voice says under them.
        Assert.True(languages.IndexOf("LanguageSettingsId + \".study\"", StringComparison.Ordinal)
            < languages.IndexOf("LanguageSettingsId + \".voices\"", StringComparison.Ordinal));
        Assert.Contains("AddStatus(voices, LearnerSettings.Voice);", languages);
        Assert.Equal("LanguageSettings_VoiceFor", LanguageVoiceRow.VoiceForKey);

        var wiring = Source(LanguagesWiring);
        Assert.Contains("_languageVoices = new LanguageVoicesCoordinator(_languageSettings,", wiring);
        Assert.Contains("SaveLanguageSetting(_ => voices.SetAsync(language, voice, _lifetime.Token));", wiring);
        Assert.Contains("if (MoreOwner() is { } owner)\n            _languageVoices?.Open(owner);", wiring);
        Assert.Contains("voices.Dispose();", SourceSlice.From(wiring, "private void ReleaseLanguageSettings()"));
        // The voices are read when the page is shown, and again on a visit that finds it open.
        Assert.Contains("else if (page == NativeSettingsPage.Languages)\n            OpenLanguageVoices();",
            Source(Pages));
        Assert.Contains("if (_settingsPage == NativeSettingsPage.Languages)\n            OpenLanguageVoices();",
            Source("AndroidSliceShell.Tabs.cs"));

        // The Quiz page has no voice, and its coordinator reads none.
        var quiz = Source(Quiz);
        foreach (var gone in new[] { "Voice", "voice" })
            Assert.DoesNotContain(gone, Regex.Replace(quiz, @"^\s*//.*$", string.Empty, RegexOptions.Multiline));
        var more = Source("AndroidSliceShell.More.cs");
        foreach (var gone in new[] { "LoadVoicesAsync(", "SelectVoiceLanguage(", "allowVoiceDiscovery: !_preview" })
            Assert.DoesNotContain(gone, more);
    }

    [Fact]
    public void EveryQuizSettingStoresAsItChanges_WithItsMarkAndReset()
    {
        var quiz = Source(Quiz);
        // Each control is followed by its marks: "Only for Korean" with its reset, or the note.
        Assert.Contains("void Marks(string name) => AddMarks(rows, NativeQuizSettingsAccess.Control(name), "
            + "view?.Mark(name),\n            enabled, palette, () => ResetQuizSetting(name));", quiz);
        var toggle = SourceSlice.FromTo(quiz, "void Switch(string name,", "if (state.HasFeedbackAt(SettingsFeedbackPlace.Top))");
        Assert.Contains("Marks(name);", toggle);
        Assert.Contains("Marks(LearnerSettings.QuizDirection);", quiz);
        Assert.Contains("Marks(LearnerSettings.QuizAdvanceMs);", quiz);
        foreach (var setting in new[]
                 {
                     nameof(LearnerSettings.QuizAutoplayWord), nameof(LearnerSettings.QuizMnemonic),
                     nameof(LearnerSettings.QuizChoicesHidden), nameof(LearnerSettings.ReferenceTranslationsHidden),
                     nameof(LearnerSettings.QuizPromptText), nameof(LearnerSettings.QuizPromptAudio),
                     nameof(LearnerSettings.QuizPromptPhoto),
                 })
            Assert.Contains($"Switch(LearnerSettings.{setting}, quiz.", quiz);
        // The reveal delay (issue 789) is a segmented control, marked like the others.
        Assert.Contains("Marks(LearnerSettings.QuizChoicesRevealMs);", quiz);

        // The marks are the ones the Languages page draws: the same IDs under the control's.
        var marks = SourceSlice.FromTo(Source(Languages), "private static void AddMarks(",
            "private ComposableNode LanguageSettingsLanguageRow(");
        Assert.Contains("if (mark?.OnlyFor is { } onlyFor)", marks);
        Assert.Contains("Modifier.TestTag(NativeLanguageSettingsAccess.Own(id))", marks);
        Assert.Contains("new OutlinedButton(resetSetting, enabled: enabled)", marks);
        Assert.Contains("NativeLanguageSettingsAccess.Reset(id)", marks);
        Assert.Contains("if (mark?.Note is { } note)", marks);
        Assert.Contains("NativeLanguageSettingsAccess.Note(id)", marks);

        // A change and a reset go to the shared coordinator, which stores each as it is made.
        var more = Source("AndroidSliceShell.More.cs");
        Assert.Contains("if (QuizSettingsEnabled && _settings?.Edit(change) == true)", more);
        Assert.Contains("if (!QuizSettingsEnabled || _settings?.Reset(name) != true)", more);
        Assert.Contains(
            "private bool QuizSettingsEnabled => !Busy.Value && !IsSettingsPageBlocked && !IsLanguageSettingSaving;",
            more);
    }

    [Fact]
    public void TheQuizPageTakesNoChangeUntilTheLearnersSettingsAreRead()
    {
        var quiz = Source(Quiz);
        Assert.Contains("var enabled = view is not null && QuizSettingsEnabled;", quiz);
        Assert.Contains("if (state.IsLoading)", quiz);
        Assert.Contains("else if (state.LoadFailed)", quiz);
        Assert.Contains("automationId: NativeQuizSettingsAccess.Status", quiz);
        Assert.Contains("Action(Localize(NativeText.Retry), NativeQuizSettingsAccess.Retry,\n"
            + "                    () => Publish(OpenLanguageSettings), enabled: true, primary: false)", quiz);
        // Every control waits on that flag: the page reads the shell's busy state nowhere else.
        Assert.DoesNotContain("Busy.Value", SourceSlice.FromTo(quiz, "private IReadOnlyList<ComposableNode> QuizSettingsCards(",
            "private ComposableNode? RenderLearningModeSection("));
    }

    [Fact]
    public void ProfileHasNoTargetLanguage_AndNativeLanguageIsUnderEmail()
    {
        var profile = Source("AndroidSliceShell.Profile.Compose.cs");
        foreach (var gone in new[]
                 {
                     "SetTargetLanguage(", "Profile_TargetLanguage", "native.profile.language.target",
                     "native.profile.languages", "Profile_LanguageSettings", "draft.TargetLanguage",
                 })
            Assert.DoesNotContain(gone, profile);
        var personal = SourceSlice.FromTo(profile, "Card(palette, \"native.profile.personal\",",
            "viewport.Add(Action(Localize(\"Profile_SaveProfile\")");
        var email = personal.IndexOf("\"native.profile.email.readonly\"", StringComparison.Ordinal);
        var native = personal.IndexOf("\"native.profile.language.native\"", StringComparison.Ordinal);
        Assert.True(email >= 0 && native > email);
        Assert.Contains("value => ProfileEdit(profile.SetNativeLanguage(value)), editable, palette)));", personal);
    }

    [Fact]
    public void TheStudyHeaderIsTheLanguage_AndItsMenuSwitchesAndAdds()
    {
        var study = Source(Study);
        var heading = SourceSlice.FromTo(study, "private ComposableNode StudyLanguageHeading(",
            "private static string StudyLanguageTag(");
        // The header is the language being studied.
        // It heads the Study board; the app bar carries the page's title, as on iOS.
        Assert.Contains("StudyLanguageHeading(palette, 28),", Source("AndroidSliceShell.StudyBoard.Compose.cs"));
        Assert.DoesNotContain("StudyLanguageHeading(", Source("AndroidSliceShell.Visual.cs"));
        Assert.Contains("var name = LanguageName(current);", heading);
        // With nothing to switch to or add it is a plain heading.
        Assert.Contains("if (!OffersStudyLanguageSwitch)\n            return Heading(name, palette, size,", heading);
        // A learner of one language has the menu too when there is a language to add.
        Assert.Contains("&& (Dashboard.StudyLanguages.Length > 1 || !Dashboard.AddableLanguages.IsDefaultOrEmpty);",
            study);
        // The languages studied, the current one marked by a check and as selected.
        Assert.Contains("foreach (var language in state.StudyLanguages)", heading);
        Assert.Contains("semantics.Selected(studied);", heading);
        Assert.Contains("TrailingIcon = studied\n                    ? new Icon(Icons.Default.Check, null)", heading);
        // Then "Add a language" and the languages that can be added.
        var add = SourceSlice.From(heading, "if (!state.AddableLanguages.IsDefaultOrEmpty)");
        Assert.Contains("Localize(NativeStudyStart.AddLanguageKey)", add);
        Assert.Contains("foreach (var language in state.AddableLanguages)", add);
        Assert.True(heading.IndexOf("foreach (var language in state.StudyLanguages)", StringComparison.Ordinal)
            < heading.IndexOf("if (!state.AddableLanguages.IsDefaultOrEmpty)", StringComparison.Ordinal));
        Assert.Equal("Study_AddLanguage", NativeStudyStart.AddLanguageKey);
        // Either choice takes the one path; the menu waits while an action runs.
        Assert.Equal(2, Regex.Count(heading, @"CloseMoreMenu\(\);\s+SwitchStudyLanguage\(language\);"));
        Assert.Contains("new TextButton(() => ToggleMoreMenu(StudyLanguageMenuKey), enabled: !Busy.Value)", heading);
        Assert.Contains("var spoken = $\"{name}, {Localize(\"Study_SwitchLanguage\")}\";", heading);
    }

    [Fact]
    public void SwitchingTheStudyLanguageIsAnOwnerCheckedProfileSave_ThenStudyIsReadAgain()
    {
        var path = SourceSlice.FromTo(Source(Study), "private void SwitchStudyLanguage(string language)",
            "private async Task FollowStudyLanguageOnProfilePageAsync(");
        // Not while busy, not the language already studied, not a language the switch does not offer.
        Assert.Contains("|| _preview || Busy.Value ||", path);
        Assert.Contains("string.Equals(Dashboard.TargetLanguage, language, StringComparison.OrdinalIgnoreCase)", path);
        Assert.Contains("|| !Dashboard.OffersLanguage(language))\n            return;", path);
        // The trusted owner, who is the device's active one; otherwise nothing is written.
        Assert.Contains("if (MoreOwner() is not { } owner || !scope.TryGetUserProfileId(out var active)\n"
            + "            || !string.Equals(owner, active, StringComparison.Ordinal))", path);
        // The shared save: the server first, then the device, then the settings applied.
        Assert.Contains("using var profile = new ProfileCoordinator(", path);
        Assert.Contains("provider.GetRequiredService<DeviceStudySettings>(),", path);
        Assert.Contains("provider.GetRequiredService<INativeProfileRemoteStore>());", path);
        Assert.Contains("return await profile.OpenAsync(owner, cancellationToken)\n"
            + "                    && profile.SetTargetLanguage(language)\n"
            + "                    && await profile.SaveAsync(cancellationToken);", path);
        // A save that did not take says so and reads nothing again: the stored language stays.
        Assert.Contains("if (!saved)\n            {\n                ShowError(Localize(\"Study_LanguageUnavailable\"));\n"
            + "                return;\n            }", path);
        var saved = SourceSlice.From(path, "if (!saved)");
        Assert.True(saved.IndexOf("await RefreshProfileSummaryAsync();", StringComparison.Ordinal)
            < saved.IndexOf("await dashboard.LoadAsync(cancellationToken);", StringComparison.Ordinal));
        Assert.Contains("if (ReferenceEquals(dashboard, _dashboard) && HasDashboardOwner(owner))", saved);
        // One action at a time, with the shell's busy state.
        Assert.Contains("Execute(async cancellationToken =>", path);
        // No copy of the save on this head.
        foreach (var direct in new[] { "SaveAsync(profile", "UserProfileRepository>().Save", "PutAsync(", "TargetLanguage =" })
            Assert.DoesNotContain(direct, path);
    }

    // A Profile page left open would send the language it was read with on its next Save.
    [Fact]
    public void AnOpenProfilePageFollowsTheSwitch()
    {
        var study = Source(Study);
        Assert.Contains("await FollowStudyLanguageOnProfilePageAsync(language, cancellationToken);", study);
        var follow = SourceSlice.From(study, "private async Task FollowStudyLanguageOnProfilePageAsync(");
        Assert.Contains("if (_profile is not { IsOpen: true } open)\n            return;", follow);
        Assert.Contains("if (open.HasUnsavedChanges)\n            open.SetTargetLanguage(language);", follow);
        Assert.Contains("open.ReloadAsync(cancellationToken)", follow);
    }

    [Fact]
    public void TheStartViewNamesTheLanguage_AndKeepsTheSwitchInReach()
    {
        var welcome = SourceSlice.FromTo(Source("AndroidSliceShell.Compose.cs"),
            "private ComposableNode RenderNewLearner(", "private ComposableNode RenderQuiz(");
        Assert.Contains("NativeStudyStart.Title(state, Localize)", welcome);
        Assert.Contains("NativeStudyStart.Description(state, Localize)", welcome);
        Assert.Contains("if (OffersStudyLanguageSwitch)", welcome);
        Assert.Contains("StudyLanguageHeading(palette, 24),", welcome);
        // The switch is above the title; the two offers are below.
        var marks = new[]
        {
            "\"native.dashboard.newuser.language\"", "\"native.dashboard.newuser.title\"",
            "\"native.dashboard.newuser.description\"", "\"native.dashboard.newuser.starter\"",
            "\"native.dashboard.newuser.add\"",
        }.Select(mark => welcome.IndexOf(mark, StringComparison.Ordinal)).ToArray();
        Assert.All(marks, position => Assert.True(position >= 0));
        Assert.Equal(marks.Order().ToArray(), marks);
        Assert.Contains("Localize(NativeStudyStart.PageTitleKey(Dashboard))", Source("AndroidSliceShell.Visual.cs"));
        // Quick Start makes the language's Basics skill through the shared presenter.
        var starter = SourceSlice.From(Source("AndroidSliceShell.Resources.cs"), "public void CreateDashboardStarter()");
        Assert.Contains("_dashboard.EnsureStarterSkillAsync(cancellationToken)", starter);
    }

    [Fact]
    public void EveryNewControlHasItsStableTag()
    {
        var study = Source(Study);
        Assert.Contains("private const string StudyLanguageId = \"native.study.language\";", study);
        foreach (var tag in new[]
                 {
                     "Modifier.TestTag(StudyLanguageId)", "TestTag(StudyLanguageId + \".menu\")",
                     "Modifier.TestTag(StudyLanguageId + \".picker\")",
                     "Modifier.TestTag($\"{StudyLanguageId}.option.{StudyLanguageTag(language)}\")",
                     "Modifier.TestTag(StudyLanguageId + \".add\")",
                     "Modifier.TestTag($\"{StudyLanguageId}.add.{StudyLanguageTag(language)}\")",
                 })
            Assert.Contains(tag, study);
        var quiz = Source(Quiz);
        foreach (var id in new[] { "Scope", "ScopeHint", "Status", "Retry", "Control(name)" })
            Assert.Contains($"NativeQuizSettingsAccess.{id}", quiz);
        foreach (var tag in new[]
                 {
                     "\"native.settings.quiz.loading\"", "\"native.settings.quiz.unavailable\"",
                     "\"native.settings.quiz.scope.group\"", "\"native.settings.quiz\"",
                 })
            Assert.Contains(tag, quiz);
        var languages = Source(Languages);
        foreach (var id in new[] { "Voice(language)", "Loading(language)", "Error(language)" })
            Assert.Contains($"NativeLanguageVoicesAccess.{id}", languages);
        Assert.Contains("LanguageSettingsId + \".voices\"", languages);
        Assert.Contains("\"native.settings.row.languages\"", Source(Pages));
        // The row's icons are in the head's resources.
        foreach (var icon in new[] { "ic_translate", "ic_checklist" })
        {
            Assert.Contains($"Resource.Drawable.{icon}", Source(Pages));
            Assert.True(File.Exists(Path.Combine(HeadRoot, "Resources", "drawable", icon + ".xml")), icon);
        }
    }

    [Fact]
    public void OnlyDeviceStudySettingsWritesTheQuizAndVoicePreferences()
    {
        // The shared sign-in, sync and profile-save paths apply the settings: they are handed
        // the service by the container, or by the code that builds them.
        var host = Source("AndroidServiceHost.cs");
        Assert.Contains("AndroidPlanServiceRegistrations.AddStudySettings(services, deviceData);", host);
        foreach (var file in new[] { Study, Pages })
            Assert.Contains("GetRequiredService<DeviceStudySettings>()",
                SourceSlice.From(Source(file), "new ProfileCoordinator("));
        Assert.Contains("GetRequiredService<DeviceStudySettings>()",
            SourceSlice.From(Source(LanguagesWiring), "new LanguageSettingsCoordinator("));
        // How Do You Say stores its voice through the shared presenter.
        Assert.Contains("presenter.SelectVoiceAsync(voice.Id, token)", Source("AndroidSliceShell.HowDoYouSay.Compose.cs"));
        // The Debug preview's quiz settings are rows too.
        var preview = Source("DebugPreviewFixture.cs");
        Assert.Contains("services.GetRequiredService<DeviceStudySettings>();", preview);
        Assert.Contains("await study.SetAsync(OwnerId, scope: null, name, value, cancellationToken)", preview);

        // No head code writes the quiz or voice preferences.
        var setter = new Regex(@"\.(DisplayDirection|AutoPlayVocabAudio|AutoPlaySampleAudio|ShowMnemonicImage"
            + @"|AutoAdvanceDuration|UseTextPrompt|UseAudioPrompt|UsePhotoPrompt|HideChoicesUntilRevealed"
            + @"|HideChoicesRevealDelayMs|HideReferenceTranslationsUntilTapped|VoiceId)\s*=[^=>]");
        var files = Directory.EnumerateFiles(HeadRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal)
                && !path.Contains("/bin/", StringComparison.Ordinal))
            .ToArray();
        Assert.True(files.Length > 50);
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("SetVoiceForLanguage(", source);
            // The registration and what it hands to DeviceStudySettings are the only mentions.
            Assert.DoesNotContain("VocabularyQuizPreferences", source
                .Replace("services.AddSingleton<VocabularyQuizPreferences>();", string.Empty)
                .Replace("provider.GetRequiredService<VocabularyQuizPreferences>(),", string.Empty));
            Assert.False(setter.IsMatch(source), Path.GetFileName(file));
        }
    }

    private static string HeadRoot => Path.GetFullPath(typeof(AndroidQuizSettingsByLanguageContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);

    private static string Source(string name) => File.ReadAllText(Path.Combine(HeadRoot, name));
}
