using System.Collections.Concurrent;
using System.Globalization;
using System.Resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The Voice and Quiz page by language on the native heads (docs/settings-by-language.md, "Quiz
/// and voice"): the page shows the scope's values from the learner's rows, each change is one
/// row through DeviceStudySettings, and the device's preferences hold what is in effect for the
/// language being studied. On real SQLite, with two owners.
/// </summary>
public sealed class NativeQuizSettingsByLanguageTests
{
    private const string OwnerA = "quiz-settings-a";
    private const string OwnerB = "quiz-settings-b";

    private static readonly ResourceManager Resources = new(
        "SentenceStudio.Resources.Strings.AppResources", typeof(LocalizationManager).Assembly);

    private static string English(string key) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo("en")) ?? throw new InvalidOperationException(key);

    private static string Korean(string key) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo("ko")) ?? throw new InvalidOperationException(key);

    [Fact]
    public async Task ALanguagesOwnValue_IsMarkedOnlyForIt_AndItsResetGoesBackToAllLanguages()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        Assert.Null(page.State.Scope);
        Assert.True(fixture.Language.SelectScope("Korean"));
        Assert.Equal("Korean", page.State.Scope);
        Assert.True(page.State.Quiz!.AutoplayAudio);

        Assert.True(page.Edit(draft => draft with { AutoplayAudio = false }));
        await page.WhenStoredAsync();

        var row = Assert.Single(await fixture.RowsAsync(OwnerA));
        Assert.Equal(("Korean", LearnerSettings.QuizAutoplayWord, LearnerSettings.No), (row.Language, row.Name, row.Value));
        var state = page.State;
        Assert.False(state.Quiz!.AutoplayAudio);
        Assert.Null(state.FeedbackKey);
        Assert.Null(state.Notice);
        var korean = QuizSettingsView.From(state.Overview!, state.Scope, English);
        Assert.Equal("Korean", korean.ScopeSelection);
        Assert.Equal("Changes here apply to Korean only.", korean.ScopeHint);
        var mark = korean.Mark(LearnerSettings.QuizAutoplayWord);
        Assert.Equal("Only for Korean", mark!.OnlyFor);
        Assert.Equal("Reset to All languages", mark.ResetTitle);
        Assert.Equal("Reset Autoplay Audio to the All languages setting", mark.ResetAccessibilityText);
        Assert.Null(korean.Mark(LearnerSettings.QuizMnemonic));
        // Korean is the language being studied: the quiz reads its value.
        Assert.False(fixture.Reader.Read(OwnerA)!.AutoPlayAudio);

        // All languages keeps its value and says which language has its own.
        Assert.True(fixture.Language.SelectScope(null));
        state = page.State;
        Assert.True(state.Quiz!.AutoplayAudio);
        var all = QuizSettingsView.From(state.Overview!, state.Scope, English);
        Assert.Equal("Korean uses its own setting.", all.Mark(LearnerSettings.QuizAutoplayWord)!.Note);
        Assert.Null(all.Mark(LearnerSettings.QuizAutoplayWord)!.OnlyFor);
        Assert.False(page.Reset(LearnerSettings.QuizAutoplayWord));

        Assert.True(fixture.Language.SelectScope("Spanish"));
        Assert.True(page.State.Quiz!.AutoplayAudio);
        Assert.Null(QuizSettingsView.From(page.State.Overview!, "Spanish", English).Mark(LearnerSettings.QuizAutoplayWord));

        Assert.True(fixture.Language.SelectScope("Korean"));
        Assert.True(page.Reset(LearnerSettings.QuizAutoplayWord));
        await page.WhenStoredAsync();

        state = page.State;
        Assert.True(state.Quiz!.AutoplayAudio);
        Assert.Null(state.FeedbackKey);
        Assert.Null(QuizSettingsView.From(state.Overview!, state.Scope, English).Mark(LearnerSettings.QuizAutoplayWord));
        Assert.Null(state.Overview!.Own.Own("Korean", LearnerSettings.QuizAutoplayWord));
        Assert.True(fixture.Reader.Read(OwnerA)!.AutoPlayAudio);
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task InAllLanguages_AChangeIsTheAllLanguagesRow_AndEveryLanguageWithoutItsOwnShowsIt()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        Assert.Null(page.State.Scope);

        Assert.True(page.Edit(draft => draft with { Direction = "Mixed" }));
        await page.WhenStoredAsync();

        var row = Assert.Single(await fixture.RowsAsync(OwnerA));
        Assert.Equal((LearnerSettings.AllLanguages, LearnerSettings.QuizDirection, "Mixed"),
            (row.Language, row.Name, row.Value));
        Assert.Equal("Mixed", page.State.Quiz!.Direction);
        Assert.Equal("Mixed", fixture.Reader.Read(OwnerA)!.Direction);
        Assert.True(fixture.Language.SelectScope("Korean"));
        Assert.Equal("Mixed", page.State.Quiz!.Direction);
        Assert.Null(QuizSettingsView.From(page.State.Overview!, "Korean", English).Mark(LearnerSettings.QuizDirection));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task OneStudyLanguage_HasNoPicker_AndAChangeIsTheAllLanguagesRow()
    {
        using var fixture = await Fixture.CreateAsync("Korean");
        using var page = await fixture.OpenPageAsync();
        var state = page.State;
        Assert.Equal("Korean", state.Scope);
        var view = QuizSettingsView.From(state.Overview!, state.Scope, English);
        Assert.Empty(view.Scopes);
        Assert.Null(view.ScopeHint);

        Assert.True(page.Edit(draft => draft with { ShowMnemonics = false, AutoAdvanceSeconds = 4.5 }));
        await page.WhenStoredAsync();

        var rows = await fixture.RowsAsync(OwnerA);
        Assert.Equal(
            [(LearnerSettings.AllLanguages, LearnerSettings.QuizAdvanceMs, "4500"),
                (LearnerSettings.AllLanguages, LearnerSettings.QuizMnemonic, LearnerSettings.No)],
            rows.Select(row => (row.Language, row.Name, row.Value!)).OrderBy(row => row.Name));
        state = page.State;
        Assert.False(state.Quiz!.ShowMnemonics);
        Assert.Equal(4.5, state.Quiz.AutoAdvanceSeconds);
        view = QuizSettingsView.From(state.Overview!, state.Scope, English);
        Assert.Null(view.Mark(LearnerSettings.QuizMnemonic));
        // One language has nothing to go back to.
        Assert.False(page.Reset(LearnerSettings.QuizMnemonic));
        Assert.Equal(4500, fixture.Reader.Read(OwnerA)!.AutoAdvanceDurationMs);
    }

    [Fact]
    public async Task TheValueAlreadyShown_StoresNothing()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        Assert.True(fixture.Language.SelectScope("Korean"));

        // A menu or a segment reports a tap on the choice it already shows.
        Assert.True(page.Edit(draft => draft with { Direction = draft.Direction, AutoplayAudio = true }));
        await page.WhenStoredAsync();
        var asked = await fixture.Language.SetQuizAsync(LearnerSettings.QuizDirection, "TargetToNative");

        Assert.True(asked.AlreadyShown);
        Assert.False(asked.Saved);
        Assert.Empty(await fixture.RowsAsync(OwnerA));
        Assert.Null(page.State.FeedbackKey);
        Assert.Null(page.State.Notice);
        Assert.Null(QuizSettingsView.From(page.State.Overview!, "Korean", English).Mark(LearnerSettings.QuizDirection));
    }

    [Fact]
    public async Task ARefusedValue_LeavesTheStoredValueOnScreen_AndSaysSoBesideItsControl()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        Assert.True(page.Edit(draft => draft with { HideChoices = true, HideChoicesRevealDelayMs = 3000 }));
        await page.WhenStoredAsync();
        Assert.Equal(3000, page.State.Quiz!.HideChoicesRevealDelayMs);

        // Not one of the delays the setting takes.
        Assert.True(page.Edit(draft => draft with { HideChoicesRevealDelayMs = 1234 }));
        await page.WhenStoredAsync();

        var state = page.State;
        Assert.Equal(3000, state.Quiz!.HideChoicesRevealDelayMs);
        Assert.Equal(NativeText.SaveFailed, state.FeedbackKey);
        Assert.Equal(SettingsFeedbackPlace.Toggles, state.FeedbackPlace);
        Assert.Equal(NativeMessageKind.Error, state.Notice!.Kind);
        Assert.Equal("3000", Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.QuizChoicesRevealMs)).Value);
        Assert.Equal(3000, fixture.Reader.Read(OwnerA)!.HideChoicesRevealDelayMs);

        // The next change that is stored takes the failure away.
        Assert.True(page.Edit(draft => draft with { HideChoicesRevealDelayMs = 5000 }));
        await page.WhenStoredAsync();
        Assert.Null(page.State.FeedbackKey);
        Assert.Null(page.State.Notice);
        Assert.Equal(5000, page.State.Quiz!.HideChoicesRevealDelayMs);
    }

    [Fact]
    public async Task AStoreThatFails_LeavesTheStoredValueOnScreen_AndWhatWasAskedAfterItIsNotStored()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        await fixture.MakeSettingWritesFailAsync();

        Assert.True(page.Edit(draft => draft with { Direction = "Mixed", AutoplayAudio = false }));
        await page.WhenStoredAsync();

        var state = page.State;
        Assert.Equal("TargetToNative", state.Quiz!.Direction);
        Assert.True(state.Quiz.AutoplayAudio);
        Assert.Equal(NativeText.SaveFailed, state.FeedbackKey);
        Assert.Equal(NativeMessageKind.Error, state.Notice!.Kind);
        Assert.Empty(await fixture.RowsAsync(OwnerA));
        Assert.Equal("TargetToNative", fixture.Reader.Read(OwnerA)!.Direction);
    }

    [Fact]
    public async Task ADeviceThatDoesNotTakeTheValue_IsNotReportedAsStored()
    {
        using var fixture = await Fixture.CreateAsync("Korean");
        using var page = await fixture.OpenPageAsync();
        // The device's storage drops the quiz's own keys.
        fixture.Preferences.Drop = key => key.StartsWith("vocab_quiz_auto_advance", StringComparison.Ordinal);

        Assert.True(page.Edit(draft => draft with { AutoAdvanceSeconds = 5.5 }));
        await page.WhenStoredAsync();

        Assert.Equal(2000, fixture.Reader.Read(OwnerA)!.AutoAdvanceDurationMs);
        Assert.Equal(NativeText.SaveFailed, page.State.FeedbackKey);
        Assert.Equal(SettingsFeedbackPlace.Save, page.State.FeedbackPlace);
    }

    [Fact]
    public async Task AtLeastOnePromptTypeStaysOn_IsJudgedOnTheValuesInEffectForTheScope()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        static (bool, bool, bool) Prompts(SettingsCoordinator page) =>
            (page.State.Quiz!.TextPrompt, page.State.Quiz.AudioPrompt, page.State.Quiz.PhotoPrompt);
        Assert.Equal((true, true, false), Prompts(page));

        // Korean asks by sound alone, with values of its own.
        Assert.True(fixture.Language.SelectScope("Korean"));
        Assert.True(page.Edit(draft => draft with { AudioPrompt = false }));
        await page.WhenStoredAsync();
        Assert.True(page.Edit(draft => draft with { AudioPrompt = true }));
        Assert.True(page.Edit(draft => draft with { TextPrompt = false }));
        await page.WhenStoredAsync();
        Assert.Equal((false, true, false), Prompts(page));
        Assert.Null(page.State.FeedbackKey);
        Assert.Equal(LearnerSettings.Yes,
            Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.QuizPromptAudio, "Korean")).Value);

        // All languages is left with the written prompt alone: it stays on, whatever Korean holds.
        Assert.True(fixture.Language.SelectScope(null));
        Assert.Equal((true, true, false), Prompts(page));
        Assert.True(page.Edit(draft => draft with { AudioPrompt = false }));
        await page.WhenStoredAsync();
        Assert.Equal((true, false, false), Prompts(page));
        Assert.Null(page.State.FeedbackKey);
        Assert.True(page.Edit(draft => draft with { TextPrompt = false }));
        await page.WhenStoredAsync();

        var state = page.State;
        Assert.Equal((true, false, false), Prompts(page));
        Assert.Equal("Settings_ModalityRequired", state.FeedbackKey);
        Assert.Equal(SettingsFeedbackPlace.Modalities, state.FeedbackPlace);
        Assert.Equal(NativeMessageKind.Warning, state.Notice!.Kind);
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.QuizPromptText, LearnerSettings.AllLanguages));

        // Korean's last prompt type going off puts the written prompt back on, for Korean.
        Assert.True(fixture.Language.SelectScope("Korean"));
        Assert.Equal((false, true, false), Prompts(page));
        Assert.True(page.Edit(draft => draft with { AudioPrompt = false }));
        await page.WhenStoredAsync();
        Assert.Equal((true, false, false), Prompts(page));
        Assert.Equal("Settings_ModalityRequired", page.State.FeedbackKey);
        Assert.Equal(LearnerSettings.Yes,
            Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.QuizPromptText, "Korean")).Value);
        Assert.Equal(LearnerSettings.No,
            Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.QuizPromptAudio, "Korean")).Value);
        Assert.True(fixture.Reader.Read(OwnerA)!.UseTextPrompt);
        Assert.False(fixture.Reader.Read(OwnerA)!.UseAudioPrompt);
    }

    [Fact]
    public async Task AVoiceBelongsToOneLanguage_AndTheScopeChoosesWhoseVoiceIsShown()
    {
        using var fixture = await Fixture.CreateAsync("Spanish", "Korean");
        using var page = await fixture.OpenPageAsync();

        // All languages opens on the language being studied, with the language picker.
        await page.LoadVoicesAsync(CancellationToken.None);
        var state = page.State;
        Assert.Null(state.Scope);
        Assert.Equal("Spanish", state.Quiz!.VoiceLanguage);
        Assert.Equal(["es-one", "es-two"], state.Quiz.VoiceOptions.Select(option => option.Id));
        Assert.False(state.VoiceLoading);
        // The device's default voice is not offered: the list's first voice is shown, not stored.
        Assert.Equal("es-one", state.Quiz.VoiceId);
        Assert.Empty(await fixture.RowsAsync(OwnerA));

        Assert.Equal(OwnerA, page.SelectVoiceLanguage("French"));
        await page.LoadVoicesAsync(OwnerA, "French", CancellationToken.None);
        Assert.Equal("French", page.State.Quiz!.VoiceLanguage);
        Assert.Equal(["fr-one"], page.State.Quiz.VoiceOptions.Select(option => option.Id));

        // A language shown by itself has its own voice only; the voices follow the scope.
        Assert.True(fixture.Language.SelectScope("Korean"));
        await fixture.Speech.Settled(page);
        state = page.State;
        Assert.Equal("Korean", state.Quiz!.VoiceLanguage);
        Assert.Equal(["ko-one", "ko-two"], state.Quiz.VoiceOptions.Select(option => option.Id));
        Assert.Null(page.SelectVoiceLanguage("French"));
        Assert.Equal("Korean", page.State.Quiz!.VoiceLanguage);

        Assert.True(page.Edit(draft => draft with { VoiceId = "ko-two" }));
        await page.WhenStoredAsync();

        var row = Assert.Single(await fixture.RowsAsync(OwnerA));
        Assert.Equal(("Korean", LearnerSettings.Voice, "ko-two"), (row.Language, row.Name, row.Value));
        Assert.Equal("ko-two", page.State.Quiz!.VoiceId);
        Assert.Equal("ko-two", fixture.Voices.GetVoiceForLanguage("Korean"));
        Assert.Null(page.State.FeedbackKey);

        // Spanish keeps its default: no row, and the device's default voice.
        Assert.True(fixture.Language.SelectScope("Spanish"));
        await fixture.Speech.Settled(page);
        Assert.Equal("Spanish", page.State.Quiz!.VoiceLanguage);
        Assert.Null(page.State.Overview!.Own.Own("Spanish", LearnerSettings.Voice));
        Assert.Equal(fixture.DefaultVoice("Spanish"), fixture.Voices.GetVoiceForLanguage("Spanish"));

        // Back in All languages the learner's own choice of language is kept.
        Assert.True(fixture.Language.SelectScope(null));
        await fixture.Speech.Settled(page);
        Assert.Equal("French", page.State.Quiz!.VoiceLanguage);
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task SavePreferences_StoresTheVoiceTheListChose_AndSaysSaved()
    {
        using var fixture = await Fixture.CreateAsync("Korean");
        using var page = await fixture.OpenPageAsync();
        await page.LoadVoicesAsync(CancellationToken.None);
        Assert.Equal("ko-one", page.State.Quiz!.VoiceId);
        Assert.Empty(await fixture.RowsAsync(OwnerA));

        page.SaveQuiz();
        await page.WhenStoredAsync();

        var state = page.State;
        Assert.Equal("Settings_PreferencesSaved", state.FeedbackKey);
        Assert.Equal(SettingsFeedbackPlace.Save, state.FeedbackPlace);
        var row = Assert.Single(await fixture.RowsAsync(OwnerA));
        Assert.Equal(("Korean", LearnerSettings.Voice, "ko-one"), (row.Language, row.Name, row.Value));
        Assert.Equal("ko-one", fixture.Voices.GetVoiceForLanguage("Korean"));

        // A change after it takes "saved" away.
        Assert.True(page.Edit(draft => draft with { ShowMnemonics = false }));
        await page.WhenStoredAsync();
        Assert.Null(page.State.FeedbackKey);
    }

    [Fact]
    public async Task ASliderDrag_StoresItsLastValue_AndShowsEachStepWhileItIsStored()
    {
        using var fixture = await Fixture.CreateAsync("Korean");
        using var page = await fixture.OpenPageAsync();

        foreach (var seconds in new[] { 2.5, 3, 3.5, 4, 4.5, 5 })
        {
            Assert.True(page.Edit(draft => draft with { AutoAdvanceSeconds = seconds }));
            // The thumb stays where the learner put it while earlier steps are stored.
            Assert.Equal(seconds, page.State.Quiz!.AutoAdvanceSeconds);
        }
        await page.WhenStoredAsync();

        Assert.Equal(5, page.State.Quiz!.AutoAdvanceSeconds);
        Assert.Equal("5000", Assert.Single(await fixture.RowsAsync(OwnerA)).Value);
        Assert.Equal(5000, fixture.Reader.Read(OwnerA)!.AutoAdvanceDurationMs);
        Assert.Null(page.State.FeedbackKey);
    }

    [Fact]
    public async Task AnOwnerChangeDuringAStore_WritesNothingForTheNextOwner_AndShowsNothingOfTheEarlierOne()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        // Owner B signs in as A's change reaches the device's preferences.
        fixture.Preferences.BeforeSet = key =>
        {
            if (key.StartsWith("vocab_quiz_display_direction", StringComparison.Ordinal))
                fixture.Activate(OwnerB);
        };

        Assert.True(page.Edit(draft => draft with { Direction = "Mixed", AutoplayAudio = false }));
        await page.WhenStoredAsync();
        fixture.Preferences.BeforeSet = null;

        // A asked for the direction while signed in: that row is A's. Nothing after it is stored.
        Assert.Equal([LearnerSettings.QuizDirection], (await fixture.RowsAsync(OwnerA)).Select(row => row.Name));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
        var state = page.State;
        Assert.True(state.OwnerBlocked);
        Assert.Null(state.Quiz);
        Assert.Null(state.Overview);
        Assert.False(page.Edit(draft => draft with { ShowMnemonics = false }));
        Assert.Equal(LanguageSettingsPhase.Closed, fixture.Language.State.Phase);

        // B's sign-in applies B's settings: the quiz reads none of A's.
        Assert.True(await fixture.Device.ApplyAsync(OwnerB));
        Assert.Equal("TargetToNative", fixture.Reader.Read(OwnerB)!.Direction);
        Assert.Null(fixture.Reader.Read(OwnerA));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task AnAbsentOwner_SeesNothing_AndWritesNothing()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        fixture.Activate(null);
        using var page = fixture.Page();

        Assert.False(await fixture.Language.OpenAsync(OwnerA));
        Assert.False(page.Open(OwnerA));
        Assert.False(page.Open(null));
        Assert.Null(page.State.Quiz);
        Assert.False(page.Edit(draft => draft with { Direction = "Mixed" }));
        Assert.False(page.Reset(LearnerSettings.QuizDirection));
        Assert.Null(page.SelectVoiceLanguage("French"));
        page.SaveQuiz();
        await page.WhenStoredAsync();
        Assert.False((await fixture.Language.SetQuizAsync(LearnerSettings.QuizDirection, "Mixed")).Saved);
        Assert.False((await fixture.Language.SetVoiceAsync("Korean", "ko-two")).Saved);
        Assert.False(await fixture.Device.SetAsync(null, null, LearnerSettings.QuizDirection, "Mixed"));
        Assert.False(await fixture.Device.SetVoiceAsync(" ", "Korean", "ko-two"));
        Assert.False(await fixture.Device.ApplyAsync(null));

        Assert.Empty(await fixture.RowsAsync(OwnerA));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
        Assert.Equal("TargetToNative", fixture.QuizPreferences.DisplayDirection);
    }

    [Fact]
    public async Task WithoutTheLearnersSettings_ThePageShowsWhatTheDeviceHolds_AndTakesNoChange()
    {
        using var fixture = await Fixture.CreateAsync("Korean");
        // A Debug preview has no profile: no language coordinator.
        using var page = new SettingsCoordinator(fixture.Scope, fixture.Preferences, fixture.Reader,
            NullLogger<SettingsCoordinator>.Instance, languageSettings: null);
        Assert.True(page.Open(OwnerA));
        Assert.NotNull(page.State.Quiz);
        Assert.Null(page.State.Overview);

        Assert.True(page.Edit(draft => draft with { Direction = "Mixed" }));
        await page.WhenStoredAsync();

        Assert.Equal("TargetToNative", page.State.Quiz!.Direction);
        Assert.Equal(NativeText.SaveFailed, page.State.FeedbackKey);
        Assert.Empty(await fixture.RowsAsync(OwnerA));
        Assert.Equal("TargetToNative", fixture.QuizPreferences.DisplayDirection);
    }

    [Fact]
    public async Task AStudyLanguageSwitch_GivesTheQuizThatLanguagesValues()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using (var page = await fixture.OpenPageAsync())
        {
            Assert.True(fixture.Language.SelectScope("Spanish"));
            Assert.True(page.Edit(draft => draft with { Direction = "NativeToTarget", HideChoices = true }));
            await page.WhenStoredAsync();
            Assert.Null(page.State.FeedbackKey);
        }
        // Korean is studied: Spanish's own values are stored, and not what the quiz reads.
        var korean = fixture.Reader.Read(OwnerA)!;
        Assert.Equal("TargetToNative", korean.Direction);
        Assert.False(korean.HideChoicesUntilRevealed);

        // The Study header's switch and the Profile page's save are this coordinator's save.
        using var profile = new ProfileCoordinator(fixture.Repository, fixture.Scope,
            NullLogger<ProfileCoordinator>.Instance, fixture.Device, new AcceptingRemote());
        Assert.True(await profile.OpenAsync(OwnerA));
        Assert.True(profile.SetTargetLanguage("Spanish"));
        Assert.True(await profile.SaveAsync());

        var spanish = fixture.Reader.Read(OwnerA)!;
        Assert.Equal("NativeToTarget", spanish.Direction);
        Assert.True(spanish.HideChoicesUntilRevealed);

        Assert.True(profile.SetTargetLanguage("Korean"));
        Assert.True(await profile.SaveAsync());
        Assert.Equal("TargetToNative", fixture.Reader.Read(OwnerA)!.Direction);
        Assert.False(fixture.Reader.Read(OwnerA)!.HideChoicesUntilRevealed);
    }

    [Fact]
    public async Task TheFirstApply_MovesWhatTheDeviceHeldIntoRows_OnceAndOnlyWhereTheLearnerHasNone()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish", apply: false);
        // What this device held before the settings were rows.
        fixture.QuizPreferences.DisplayDirection = "Mixed";
        fixture.QuizPreferences.AutoAdvanceDuration = 6500;
        fixture.Voices.SetVoiceForLanguage("Korean", "ko-two");
        // Another device's choice arrived with the first sync.
        await fixture.Repository.SetLanguageSettingAsync(
            OwnerA, LearnerSettings.AllLanguages, LearnerSettings.QuizAdvanceMs, "3000");

        // The owner is known: the sign-in's apply.
        Assert.True(await fixture.Device.ApplyAsync(OwnerA));
        using var page = await fixture.OpenPageAsync();

        async Task<(string, string, string)[]> RowsAsync() => (await fixture.RowsAsync(OwnerA))
            .Select(row => (row.Language, row.Name, row.Value!)).OrderBy(row => row.Name).ToArray();
        (string, string, string)[] moved =
            [(LearnerSettings.AllLanguages, LearnerSettings.QuizAdvanceMs, "3000"),
                (LearnerSettings.AllLanguages, LearnerSettings.QuizDirection, "Mixed"),
                ("Korean", LearnerSettings.Voice, "ko-two")];
        Assert.Equal(moved, await RowsAsync());
        // Once: a later apply copies the rows onto the device and moves nothing.
        fixture.Preferences.Set("vocab_quiz_show_mnemonic", false);
        Assert.True(await fixture.Device.ApplyAsync(OwnerA));
        Assert.Equal(moved, await RowsAsync());
        Assert.True(fixture.QuizPreferences.ShowMnemonicImage);
        Assert.Equal("Mixed", page.State.Quiz!.Direction);
        Assert.Equal(3, page.State.Quiz.AutoAdvanceSeconds);
        Assert.Equal(3000, fixture.Reader.Read(OwnerA)!.AutoAdvanceDurationMs);
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public void TheQuizControlsKeepTheirIds_AndTheirMarksFollowTheSettingsListsScheme()
    {
        Assert.Equal("native.settings.quiz.scope", NativeQuizSettingsAccess.Scope);
        Assert.NotEqual(NativeLanguageSettingsAccess.Scope, NativeQuizSettingsAccess.Scope);
        var controls = LearnerSettings.QuizNames.ToDictionary(name => name, NativeQuizSettingsAccess.Control);
        Assert.Equal(new Dictionary<string, string>
        {
            [LearnerSettings.QuizDirection] = "native.settings.quiz.direction",
            [LearnerSettings.QuizAutoplayWord] = "native.settings.quiz.autoplay",
            [LearnerSettings.QuizMnemonic] = "native.settings.quiz.mnemonics",
            [LearnerSettings.QuizAdvanceMs] = "native.settings.quiz.duration",
            [LearnerSettings.QuizPromptText] = "native.settings.quiz.text",
            [LearnerSettings.QuizPromptAudio] = "native.settings.quiz.audio",
            [LearnerSettings.QuizPromptPhoto] = "native.settings.quiz.photo",
            [LearnerSettings.QuizChoicesHidden] = "native.settings.quiz.hide-choices",
            [LearnerSettings.QuizChoicesRevealMs] = "native.settings.quiz.hide-choices-delay",
            [LearnerSettings.ReferenceTranslationsHidden] = "native.settings.quiz.hide-reference-translations",
        }, controls);
        Assert.Equal("native.settings.quiz.autoplay.own",
            NativeLanguageSettingsAccess.Own(controls[LearnerSettings.QuizAutoplayWord]));
        Assert.Equal("native.settings.quiz.autoplay.reset",
            NativeLanguageSettingsAccess.Reset(controls[LearnerSettings.QuizAutoplayWord]));
        Assert.Equal("native.settings.quiz.autoplay.note",
            NativeLanguageSettingsAccess.Note(controls[LearnerSettings.QuizAutoplayWord]));
        // Every setting has a title in both languages, which names it in its reset.
        foreach (var name in LearnerSettings.QuizNames)
        {
            Assert.False(string.IsNullOrWhiteSpace(English(QuizSettingsView.TitleKey(name))));
            Assert.False(string.IsNullOrWhiteSpace(Korean(QuizSettingsView.TitleKey(name))));
        }
    }

    [Fact]
    public async Task TheMarksAreInKoreanToo()
    {
        using var fixture = await Fixture.CreateAsync("Korean", "Spanish");
        using var page = await fixture.OpenPageAsync();
        Assert.True(fixture.Language.SelectScope("Korean"));
        Assert.True(page.Edit(draft => draft with { AutoAdvanceSeconds = 7 }));
        await page.WhenStoredAsync();

        var korean = QuizSettingsView.From(page.State.Overview!, "Korean", Korean);
        var mark = korean.Mark(LearnerSettings.QuizAdvanceMs)!;
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, Korean("LanguageSettings_OnlyFor"),
            Korean(LearnerProfileOptions.LanguageNameKey("Korean")!)), mark.OnlyFor);
        Assert.Equal(Korean("LanguageSettings_ResetToAll"), mark.ResetTitle);
        Assert.Contains(Korean("Settings_AutoAdvanceDurationTitle"), mark.ResetAccessibilityText);
        Assert.DoesNotContain("{0}", mark.ResetAccessibilityText);
        var all = QuizSettingsView.From(page.State.Overview!, null, Korean);
        Assert.Contains(Korean(LearnerProfileOptions.LanguageNameKey("Korean")!),
            all.Mark(LearnerSettings.QuizAdvanceMs)!.Note);
    }

    private sealed class AcceptingRemote : INativeProfileRemoteStore
    {
        public Task<NativeProfileRemoteOutcome> SaveOnboardingAsync(
            string owner, NativeOnboardingDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<NativeProfileSaveResult> SaveProfileAsync(
            string owner, NativeProfileFields fields, CancellationToken cancellationToken) =>
            Task.FromResult(new NativeProfileSaveResult(NativeProfileRemoteOutcome.Saved, fields));

        public Task<NativeProfileRemoteOutcome> SaveStudySettingAsync(
            string owner, int? preferredSessionMinutes, string? displayLanguage, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>The voices the speech API offers, per language.</summary>
    private sealed class OfferedVoices : INativeQuizSpeechSource
    {
        private static readonly Dictionary<string, string[]> Offered = new(StringComparer.Ordinal)
        {
            ["Korean"] = ["ko-one", "ko-two"],
            ["Spanish"] = ["es-one", "es-two"],
            ["French"] = ["fr-one"],
        };

        public Task<IReadOnlyList<NativeQuizVoice>> GetVoicesAsync(
            string owner, string language, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NativeQuizVoice>>(
                [.. Offered.GetValueOrDefault(language, []).Select(id => new NativeQuizVoice(id, id, language))]);

        public Task<Stream?> SynthesizeAsync(
            string owner, string promptText, string voiceId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        /// <summary>The voices that follow a scope change are loaded by the page itself.</summary>
        internal async Task Settled(SettingsCoordinator page)
        {
            for (var attempt = 0; attempt < 400 && page.State.VoiceLoading; attempt++)
                await Task.Delay(5);
            Assert.False(page.State.VoiceLoading);
        }
    }

    /// <summary>Device preferences a test can watch and make drop a key.</summary>
    private sealed class DevicePreferences : IPreferencesService
    {
        private readonly ConcurrentDictionary<string, object> _values = new(StringComparer.Ordinal);

        internal Func<string, bool>? Drop { get; set; }
        internal Action<string>? BeforeSet { get; set; }

        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;

        public void Set<T>(string key, T value)
        {
            BeforeSet?.Invoke(key);
            if (Drop?.Invoke(key) != true)
                _values[key] = value!;
        }

        public void Remove(string key) => _values.TryRemove(key, out _);

        public void Clear() => _values.Clear();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly ServiceProvider _services;
        private readonly QueryGuardFindings _queryGuardFindings = new();
        private LanguageSettingsCoordinator? _language;

        internal DeviceUserScopeProvider Scope { get; } = new();
        internal DevicePreferences Preferences { get; } = new();
        internal OfferedVoices Speech { get; } = new();
        internal UserProfileRepository Repository => _services.GetRequiredService<UserProfileRepository>();
        internal VocabularyQuizPreferences QuizPreferences => _services.GetRequiredService<VocabularyQuizPreferences>();
        internal SpeechVoicePreferences Voices => _services.GetRequiredService<SpeechVoicePreferences>();
        internal DeviceStudySettings Device => _services.GetRequiredService<DeviceStudySettings>();
        internal NativeQuizSettings Reader => _services.GetRequiredService<NativeQuizSettings>();

        /// <summary>The Settings list's coordinator, whose scope the page shares.</summary>
        internal LanguageSettingsCoordinator Language => _language ??= new LanguageSettingsCoordinator(
            Repository, Scope, NullLogger<LanguageSettingsCoordinator>.Instance, Device, new AcceptingRemote());

        private Fixture()
        {
            _connection.Open();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            DeviceInterpreterQueryGuard.Register(services, _queryGuardFindings);
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton(Scope);
            services.AddSingleton<IPreferencesService>(Preferences);
            services.AddSingleton<INativeQuizSpeechSource>(Speech);
            services.AddSingleton<UserProfileRepository>();
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
            services.AddSingleton<DeviceStudySettings>();
            services.AddSingleton<NativeQuizSettings>();
            _services = services.BuildServiceProvider();
        }

        /// <summary>
        /// Owner A studies the given languages, the first one now; owner B studies Korean alone.
        /// A is signed in, and their settings were applied as a sign-in does unless
        /// <paramref name="apply"/> is false.
        /// </summary>
        internal static async Task<Fixture> CreateAsync(string studied, string? alsoStudied = null, bool apply = true)
        {
            var fixture = new Fixture();
            using (var scope = fixture._services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                db.UserProfiles.AddRange(
                    Seed(OwnerA, studied, alsoStudied is null ? null : studied + "," + alsoStudied),
                    Seed(OwnerB, "Korean", null));
                await db.SaveChangesAsync();
            }
            fixture.Activate(OwnerA);
            if (apply)
                Assert.True(await fixture.Device.ApplyAsync(OwnerA));
            return fixture;
        }

        internal void Activate(string? owner)
        {
            if (owner is null)
                Preferences.Remove(UserProfileRepository.ActiveProfileIdKey);
            else
                Preferences.Set(UserProfileRepository.ActiveProfileIdKey, owner);
            Scope.SetActiveUser(owner);
        }

        internal SettingsCoordinator Page() => new(Scope, Preferences, Reader,
            NullLogger<SettingsCoordinator>.Instance, Language);

        /// <summary>Settings opened, then the Voice and Quiz page, as a head does.</summary>
        internal async Task<SettingsCoordinator> OpenPageAsync()
        {
            Assert.True(await Language.OpenAsync(OwnerA));
            var page = Page();
            Assert.True(page.Open(OwnerA));
            return page;
        }

        internal string DefaultVoice(string language) =>
            new SpeechVoicePreferences(NullLogger<SpeechVoicePreferences>.Instance, new DevicePreferences())
                .GetVoiceForLanguage(language);

        internal async Task<List<LearnerSetting>> RowsAsync(string owner, string? name = null, string? language = null)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.LearnerSettings.AsNoTracking()
                .Where(row => row.UserProfileId == owner && (name == null || row.Name == name)
                    && (language == null || row.Language == language)).ToListAsync();
        }

        internal async Task MakeSettingWritesFailAsync()
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                """CREATE TRIGGER setting_writes_fail BEFORE INSERT ON "LearnerSetting" BEGIN SELECT RAISE(ABORT, 'no write'); END;""");
        }

        private static UserProfile Seed(string id, string target, string? targets) => new()
        {
            Id = id, Name = id, Email = id + "@example.invalid", NativeLanguage = "English",
            TargetLanguage = target, TargetLanguages = targets, DisplayLanguage = "English",
            PreferredSessionMinutes = 20, CreatedAt = DateTime.UtcNow,
        };

        public void Dispose()
        {
            try
            {
                _language?.Dispose();
                _services.Dispose();
                _connection.Dispose();
            }
            finally
            {
                var findings = _queryGuardFindings.Drain();
                if (findings.Count > 0)
                    throw new InvalidOperationException(
                        "A query evaluates a virtual or interface member on the client (see "
                        + "DeviceInterpreterQueryGuard): " + string.Join("; ", findings));
            }
        }
    }
}
