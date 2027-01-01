using System.Reflection;
using System.Text.RegularExpressions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Settings;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// W2: Profile, Settings, Skills, Vocabulary and Activity Log (AF-N08, now reached through
/// the tab shell) use the shared coordinators iOS uses, and Settings carries
/// every quiz preference with the approved 1-10 s auto-advance (AF-Q14, AF-Q15).
/// </summary>
public sealed class AndroidMoreScreensContractTests
{
    private static readonly string[] MoreFiles =
    [
        "AndroidSliceShell.More.cs", "AndroidSliceShell.Appearance.cs",
        "AndroidSliceShell.Settings.Compose.cs", "AndroidSliceShell.Profile.Compose.cs",
        "AndroidSliceShell.Skills.Compose.cs", "AndroidSliceShell.Vocabulary.Compose.cs",
        "AndroidSliceShell.ActivityLog.Compose.cs", "AndroidSliceShell.Tabs.cs",
        "AndroidSliceShell.Tabs.Compose.cs", "AndroidSliceShell.SettingsPages.Compose.cs",
        "AndroidSliceShell.LanguageSettings.cs", "AndroidSliceShell.LanguageSettings.Compose.cs",
    ];

    /// <summary>
    /// Tab shell trial (iOS 7a09daaf, 0a8e1b16, 25fef602): every former More menu destination
    /// stays reachable. Study's header opens History; the Library lists Resources, Vocabulary,
    /// Skills and Minimal Pairs, then Quick add in iOS order; Settings starts with the
    /// profile row and ends with Sign out.
    /// </summary>
    [Fact]
    public void TabShellReachesEverySourceDestinationInIosOrder()
    {
        var tabs = Source("AndroidSliceShell.Tabs.Compose.cs");
        var shell = Source("AndroidSliceShell.Tabs.cs");
        AssertInOrder(tabs, "NativeAccess.DashboardTab", "\"native.tab.library\"",
            "\"native.tab.settings\"", "\"native.tab.sam\"");
        AssertInOrder(tabs, "\"native.library.row.resources\"", "\"native.library.row.vocabulary\"",
            "\"native.library.row.skills\"", "\"native.library.row.minimal-pairs\"");
        AssertInOrder(shell, "new(\"resource\"", "new(\"skill\"", "new(\"minimal-pair\"",
            "new(\"import-content\"", "new(\"youtube-import\"");
        Assert.Contains("OpenActivityLog", Source("AndroidSliceShell.Visual.cs"));
        // Settings (2026-11-15, the iOS Settings split view): the list of pages starts with the
        // profile row and ends with About and Sign out; each page opens its section.
        var pages = Source("AndroidSliceShell.SettingsPages.Compose.cs");
        AssertInOrder(pages, "SettingsProfileRow(palette,", "\"native.settings.row.appearance\"",
            "\"native.settings.row.languages\"",
            "\"native.settings.row.voice-quiz\"", "\"native.settings.row.learning-mode\"",
            "\"native.settings.row.coach\"", "SyncNowRow(palette)", "\"native.settings.row.about\"");
        // Settings' Sync now runs the monitor's sync and loads Study again after a confirmed one.
        var syncNow = Source("AndroidSliceShell.SyncNow.cs");
        Assert.Contains("monitor.SyncNowAsync(cancellationToken)", syncNow);
        Assert.Contains("await dashboard.RefreshAsync(cancellationToken)", syncNow);
        // The failure keeps its time, so a sync confirmed after it replaces the line (SyncNowText),
        // and the count of what waits from the same attempt, not the status read afterwards.
        Assert.Contains("(outcome, waiting) = await monitor.SyncNowAsync(cancellationToken);", syncNow);
        Assert.Contains("_settingsSyncFailure = NativeSyncNowText.Failure(outcome, DateTimeOffset.Now, waiting);", syncNow);
        Assert.DoesNotContain("monitor.Status.WaitingChanges", syncNow);
        Assert.DoesNotContain("NativeSyncNowText.FailureKey(", syncNow);
        Assert.Contains("ResetSettingsSyncForAccountBoundary();", Source("AndroidSliceShell.Sam.cs"));
        // Sign out is at the bottom of Profile (Captain 2026-11-15), also when it cannot load;
        // only the Debug preview, which has no Profile, keeps its exit in the list.
        Assert.Equal(2, Source("AndroidSliceShell.Profile.Compose.cs")
            .Split("viewport.Add(SettingsSignOut(palette));", StringSplitOptions.None).Length - 1);
        Assert.Contains("if (_preview)\n            viewport.Add(SettingsSignOut(palette));", pages);
        foreach (var section in new[] { "RenderAppearanceSection(palette)", "LanguageSettingsCards(palette)",
                     "QuizSettingsCards(state, quiz, palette)",
                     "RenderLearningModeSection(palette)", "RenderSamSettings(palette)",
                     "SettingsAbout(palette)", "RenderProfile(palette)" })
            Assert.Contains(section, pages);
        Assert.Contains(".Clickable(() => Publish(() => SelectSettingsPage(NativeSettingsPage.Profile)))", tabs);
        Assert.DoesNotContain("native.dashboard.menu.", Source("AndroidSliceShell.Visual.cs"));
    }

    private static void AssertInOrder(string source, params string[] markers)
    {
        var positions = markers.Select(marker => source.IndexOf(marker, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order().ToArray(), positions);
    }

    [Fact]
    public void MoreScreensUseTheSharedCoordinatorsAndComposeOnly()
    {
        var more = Source("AndroidSliceShell.More.cs");
        Assert.Contains("new SettingsCoordinator(", more);
        Assert.Contains("new ProfileCoordinator(", Source("AndroidSliceShell.SettingsPages.Compose.cs"));
        Assert.Contains("new SkillsCoordinator(", more);
        // One way to make it, also for Add Word and what the mountain opens.
        Assert.Contains("var vocabulary = CreateVocabularyBrowser();", more);
        Assert.Contains("new VocabularyBrowser(", Source("AndroidSliceShell.Library.cs"));
        Assert.Contains("new ActivityLogCoordinator(", more);
        Assert.Contains("new ActivityLogReader(", more);
        foreach (var file in MoreFiles)
        {
            var source = Source(file);
            Assert.DoesNotContain("Android.Widget", source);
            Assert.DoesNotContain("AppCompat", source);
            Assert.DoesNotMatch(new Regex(@"new\s+Switch\("), source);
        }
        // No platform copy of the shared rules: the coordinators are not redefined here.
        Assert.DoesNotMatch(new Regex(@"class\s+(Settings|Profile|Skills|ActivityLog)Coordinator\b"),
            string.Concat(MoreFiles.Select(Source)));
    }

    [Fact]
    public void MoreScreensFailClosedForAnAbsentOrChangedOwner()
    {
        var more = Source("AndroidSliceShell.More.cs");
        var shell = Source("AndroidSliceShell.cs");
        Assert.Contains("return HasDashboardOwner(owner) ? owner : null;", more);
        // Profile is a Settings page: it opens only for the trusted owner.
        Assert.Contains("if (owner is null || _scope is null)", Between(
            Source("AndroidSliceShell.SettingsPages.Compose.cs"),
            "private bool OpenSettingsProfile()", "\n    }"));
        Assert.Contains("case MoreScreen.Skills when owner is not null:", more);
        Assert.Contains("case MoreScreen.Vocabulary when owner is not null:", more);
        Assert.Contains("case MoreScreen.ActivityLog when owner is not null:", more);
        Assert.Contains("NativeSettings_OwnerUnavailable", Source("AndroidSliceShell.SettingsPages.Compose.cs"));
        // Sign-out and every owner change drop the screens and their drafts.
        Assert.True(Regex.Matches(shell, @"ResetMoreScreens\(\);").Count >= 4);
        Assert.Contains("Post(ResetMoreScreens);", shell);
    }

    [Fact]
    public void BackClosesTheInnermostMoreLayerFirst()
    {
        var back = Between(Source("AndroidSliceShell.More.cs"),
            "private bool HandleMoreBack()", "\n    private void CloseMoreScreen()");
        int At(string text) => back.IndexOf(text, StringComparison.Ordinal);
        Assert.True(At("_moreMenu is not null") < At("skills.IsDeleteConfirmationPresented"));
        Assert.True(At("skills.IsDeleteConfirmationPresented") < At("skills.IsFormOpen"));
        // The Settings pages: the menu, the What's New sheet and the delete dialog close before the page.
        var settings = Between(Source("AndroidSliceShell.SettingsPages.Compose.cs"),
            "private bool HandleSettingsBack()", "\n    /// <summary>Opens the owner's profile");
        int SettingsAt(string text) => settings.IndexOf(text, StringComparison.Ordinal);
        Assert.True(SettingsAt("_moreMenu is not null") < SettingsAt("_whatsNewPresented"));
        Assert.True(SettingsAt("_whatsNewPresented") < SettingsAt("ShowDeleteConfirmation"));
        Assert.True(SettingsAt("ShowDeleteConfirmation") < SettingsAt("CloseSettingsPage()"));
        Assert.True(At("vocabulary.IsPhoneFilterPresented") < At("vocabulary.IsFormOpen"));
        Assert.True(At("vocabulary.IsFormOpen") < At("Publish(CloseMoreScreen)"));
        Assert.Contains("if (skills.IsPending)\n                    return true;", back);
        Assert.Contains("if (vocabulary.IsNavigationBlocked)\n                    return true;", back);
    }

    [Fact]
    public void QuizSettingsOfferEveryPreferenceAndTheApproved19Durations()
    {
        var quiz = Source("AndroidSliceShell.Settings.Compose.cs");
        // Each control is tagged by its setting's shared ID (NativeQuizSettingsAccess.Control):
        // the switches through one helper, the direction and the duration by themselves.
        Assert.Contains("rows.Add(SettingSwitch(Localize(QuizSettingsView.TitleKey(name)), "
            + "NativeQuizSettingsAccess.Control(name),", quiz);
        foreach (var (setting, value) in new[]
                 {
                     (nameof(LearnerSettings.QuizAutoplayWord), "quiz.AutoplayAudio"),
                     (nameof(LearnerSettings.QuizMnemonic), "quiz.ShowMnemonics"),
                     (nameof(LearnerSettings.QuizPromptText), "quiz.TextPrompt"),
                     (nameof(LearnerSettings.QuizPromptAudio), "quiz.AudioPrompt"),
                     (nameof(LearnerSettings.QuizPromptPhoto), "quiz.PhotoPrompt"),
                 })
            Assert.Contains($"Switch(LearnerSettings.{setting}, {value},", quiz);
        Assert.Contains("MoreSegments(NativeQuizSettingsAccess.Control(LearnerSettings.QuizDirection),", quiz);
        Assert.Contains(".TestTag(NativeQuizSettingsAccess.Control(LearnerSettings.QuizAdvanceMs))", quiz);
        Assert.Contains("\"native.settings.quiz.save\"", quiz);
        // The IDs the controls had before the settings were by language.
        foreach (var (setting, id) in new[]
                 {
                     (LearnerSettings.QuizDirection, "direction"), (LearnerSettings.QuizAutoplayWord, "autoplay"),
                     (LearnerSettings.QuizMnemonic, "mnemonics"), (LearnerSettings.QuizPromptText, "text"),
                     (LearnerSettings.QuizPromptAudio, "audio"), (LearnerSettings.QuizPromptPhoto, "photo"),
                     (LearnerSettings.QuizAdvanceMs, "duration"),
                 })
            Assert.Equal("native.settings.quiz." + id, NativeQuizSettingsAccess.Control(setting));
        foreach (var direction in new[] { "TargetToNative", "NativeToTarget", "Mixed" })
            Assert.Contains($"(\"{direction}\"", quiz);
        Assert.Contains("ValueRange = new FloatRange(1f, 10f)", quiz);
        Assert.Contains("steps: NativeQuizTiming.ApprovedDurationsMs.Count - 2", quiz);
        Assert.Contains("QuizSettingsDraft.SnapDuration(raw)", quiz);
        Assert.Contains("_settings?.SaveQuiz()", Source("AndroidSliceShell.More.cs"));
        // 1 to 10 s in half-second steps: 19 values, 17 Compose steps between the ends.
        Assert.Equal(19, NativeQuizTiming.ApprovedDurationsMs.Count);
        Assert.Equal(1000, NativeQuizTiming.ApprovedDurationsMs[0]);
        Assert.Equal(10000, NativeQuizTiming.ApprovedDurationsMs[^1]);
        Assert.Contains(7500, NativeQuizTiming.ApprovedDurationsMs);
    }

    [Fact]
    public void ProfileSavesThroughTheSharedCoordinator()
    {
        var profile = Source("AndroidSliceShell.Profile.Compose.cs");
        var more = Source("AndroidSliceShell.More.cs");
        // Save (decision 8d) runs the shared owner-checked save off the UI thread and is
        // disabled while a save is in flight; the result shows under the button.
        Assert.Contains("\"native.profile.save\",\n            () => RunMore(async () =>", profile);
        // The profile row and the settings by language follow a save, and Save waits while a
        // setting by language is being stored (both send the profile).
        Assert.Contains("if (await profile.SaveAsync(_lifetime.Token))\n                {\n"
            + "                    await RefreshProfileSummaryAsync();\n"
            + "                    Publish(OpenLanguageSettings);\n                }", profile);
        Assert.Contains("enabled: state.CanSave && !IsLanguageSettingSaving));", profile);
        Assert.Contains("\"native.profile.save.status\"", profile);
        Assert.Contains("NativeProfile_Saving", profile);
        Assert.Contains("provider.GetRequiredService<INativeProfileRemoteStore>()",
            Source("AndroidSliceShell.SettingsPages.Compose.cs"));
        // Email is not part of the save, so it is read-only with an explanation.
        Assert.Contains("\"native.profile.email\", profile.SetEmail, enabled: false", profile);
        Assert.Contains("NativeProfile_EmailReadOnly", profile);
        Assert.DoesNotContain("NativeProfile_SaveUnavailable", profile);
        // Change Password and Delete My Account: AndroidProfileAccountContractTests.
        Assert.DoesNotContain("NativeProfile_AccountActionUnavailable", profile);
    }

    [Fact]
    public void ListsUseNativeVirtualization()
    {
        Assert.Contains("new LazyVerticalGrid<SkillProfile>(", Source("AndroidSliceShell.Skills.Compose.cs"));
        Assert.Contains("new LazyColumn<ActivityLogRow>(", Source("AndroidSliceShell.ActivityLog.Compose.cs"));
        var vocabulary = Source("AndroidSliceShell.Vocabulary.Compose.cs");
        Assert.Contains("new LazyColumn<VocabularyRow>(", vocabulary);
        Assert.Contains("new LazyVerticalGrid<NativeVocabularyEntry>(", vocabulary);
        // Practice history: one lazy row per event.
        Assert.Contains("Add($\"history.{entry.Id}\"", vocabulary);
    }

    /// <summary>
    /// Captain 2026-11-10 (as iOS): every editor has one Save, a plain text app-bar action at
    /// every width, with no Save in the overflow menu and no Save or Cancel under the form; the
    /// word editor lists only the word's resources (Remove, Add to Resource) and has the
    /// source's Reference Sentences on the shared browser.
    /// </summary>
    [Fact]
    public void Editors_HaveOnePlainAppBarSave_AndTheWordEditorHasItsSourceSections()
    {
        var actions = Source("AndroidSliceShell.VocabularyDuplicates.Compose.cs");
        var word = Between(actions, "private ComposableNode VocabularyWordActions(",
            "private DropdownMenuItem VocabularyMenuItem(");
        Assert.Contains("new TextButton(state.Creating ? SaveNewWord : () => RunMoreOnUi(vocabulary.SaveAsync), enabled: state.CanSave)", word);
        Assert.DoesNotContain("WindowWidthDp", word);
        Assert.DoesNotContain("save.menu", word);
        Assert.DoesNotContain("save.toolbar", word);

        var vocabulary = Source("AndroidSliceShell.Vocabulary.Compose.cs");
        Assert.DoesNotContain("native.vocabulary.edit.actions", vocabulary);
        Assert.Contains("Add(\"examples\", () => VocabularyExamplesCard(vocabulary, state, palette));", vocabulary);
        var resources = Between(vocabulary, "private ComposableNode VocabularyResourcesCard(",
            "return Card(palette, \"native.vocabulary.edit.resources\"");
        Assert.DoesNotContain("SettingSwitch(", resources);
        Assert.Contains("vocabulary.ToggleResource(id, false)", resources);
        Assert.Contains("vocabulary.ToggleResource(id, true)", resources);
        // The rules are the shared browser's, not a copy per head.
        Assert.Contains("state.SelectedResources", resources);
        Assert.Contains("state.AddableResources", resources);

        var examples = Source("AndroidSliceShell.VocabularyExamples.Compose.cs");
        foreach (var call in new[] { "vocabulary.GenerateExamplesAsync", "vocabulary.AddExampleAsync",
                     "vocabulary.KeepSuggestionAsync(key)", "vocabulary.DiscardSuggestion(key)",
                     "vocabulary.ToggleExampleCoreAsync(sentenceId)", "vocabulary.StartEditExample(sentenceId)",
                     "vocabulary.ToggleExampleFlagAsync(sentenceId)", "vocabulary.DeleteExampleAsync(sentenceId)",
                     "vocabulary.SaveEditedExampleAsync", "vocabulary.CancelEditExample" })
            Assert.Contains(call, examples);
        // Typing keeps IME composition: the field redraws at once, through the shared draft.
        Assert.Contains("RenderMoreNow();", examples);
        // Labels come from the shared keys, not a copy of the switches.
        Assert.Contains("VocabularyExampleText.RegisterKey(", examples);
        Assert.Contains("VocabularyExampleText.SourceKey(", examples);

        var skills = Source("AndroidSliceShell.Skills.Compose.cs");
        Assert.Contains(".TestTag(\"native.skills.form.save\")", skills);
        Assert.DoesNotContain("native.skills.form.save.bottom", skills);
        Assert.DoesNotContain("native.skills.form.cancel", skills);
        var resourceForm = Source("AndroidSliceShell.ResourceForm.Compose.cs");
        Assert.DoesNotContain("native.resources.add.save.bottom", resourceForm);
        Assert.Contains("var save = new TextButton(resources.Save, enabled: canSave)", resourceForm);
    }

    /// <summary>
    /// Issue 507: the Compose word editor has Check Translation, as iOS does (issue 495), and
    /// draws only what the shared VocabularyBrowser decides.
    /// </summary>
    [Fact]
    public void WordEditor_HasCheckTranslation_OnTheSharedBrowser()
    {
        var vocabulary = Source("AndroidSliceShell.Vocabulary.Compose.cs");
        Assert.Contains("VocabularyTranslationCheckRows(vocabulary, state, palette)", vocabulary);

        var check = Source("AndroidSliceShell.VocabularyTranslationCheck.Compose.cs");
        foreach (var call in new[] { "vocabulary.CheckTranslationAsync", "vocabulary.UseSuggestedTranslation",
                     "state.CanCheckTranslation", "state.CanUseSuggestedTranslation",
                     "result.Message(Localize)", "result.Explanation", "result.Checking" })
            Assert.Contains(call, check);
        foreach (var key in new[] { "VocabWordEdit_CheckTranslation", "VocabWordEdit_CheckingTranslation",
                     "VocabWordEdit_UseSuggestedTranslation" })
            Assert.Contains($"\"{key}\"", check);
        foreach (var tag in new[] { "native.vocabulary.edit.translation.check",
                     "native.vocabulary.edit.translation.result",
                     "native.vocabulary.edit.translation.explanation",
                     "native.vocabulary.edit.translation.use" })
            Assert.Contains($"\"{tag}\"", check);
        Assert.Contains("new CircularProgressIndicator", check);
    }

    [Fact]
    public void VoiceQuizToast_GoesWhenItsNoticeEnds()
    {
        // Issue 615 review: a successful retry, Back or another settings page ends the notice;
        // Offer(null) would leave "Could not save" over them until the timer, Follow clears it.
        var messages = Source("AndroidSliceShell.Messages.Compose.cs");
        var host = Between(messages, "private ComposableNode WithSettingsToast",
            "private ComposableNode WithToast(");
        Assert.Contains("_settingsToasts.Follow(", host);
        Assert.Contains("_settingsPage == NativeSettingsPage.VoiceQuiz", host);
        Assert.Contains("WithToast(composer, screen, _settingsToasts, null)", host);
    }

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, start);
        var to = text.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to > from, end);
        return text[from..to];
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidMoreScreensContractTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }
}
