using System.Collections.Concurrent;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Voice and Quiz page's owner rules, its voices and what it says about a store. The quiz
/// settings are the learner's rows (docs/settings-by-language.md, "Quiz and voice"): a change
/// is stored through DeviceStudySettings, off the caller's thread, so a test waits for
/// <c>WhenStoredAsync</c> before it reads what was stored.
/// </summary>
public sealed class NativeSettingsOwnerTests
{
    private const string OwnerA = "settings-owner-a";
    private const string OwnerB = "settings-owner-b";

#if DEBUG
    [Fact]
    public async Task ValidatedDebugFixtureReadsLocalPreferencesAndStoresOnlyTheAppearance()
    {
        using var fixture = new SettingsSqlite();
        var preview = NativePreviewFixture.FromAttributes(
            PreviewMetadata(), NativeApiEndpoint.Validate(
                "http://127.0.0.1:5081/", true))!;
        var noAuth = new NativeAuthState(
            NativePhase.Loading, NativeDestination.SignIn);
        Assert.Equal(OwnerA, SettingsOwnerAccess.Resolve(
            noAuth, preview: true, debugBuild: true,
            SettingsOwnerAccess.FixtureBundleId, () => preview.Owner,
            fixture.Scope, fixture.Preferences, NullLogger.Instance));

        // A preview has no signed-in learner: no settings by language, no voice discovery.
        using var settings = fixture.CreateLocalSettings();
        var beforeRows = fixture.SqliteChanges();
        Assert.True(settings.Open(preview.Owner));
        Assert.False(settings.State.VoiceLoading);
        Assert.Equal("Korean", settings.State.Quiz?.VoiceLanguage);
        await settings.LoadVoicesAsync(OwnerA, "Korean", CancellationToken.None);
        Assert.Equal(0, fixture.Speech.CallCount);
        Assert.Equal("NativeSettings_VoicesRequireSignIn",
            settings.State.VoiceErrorKey);
        Assert.False(string.IsNullOrWhiteSpace(settings.State.Quiz?.VoiceId));

        var selection = AppearanceSelection.Default.WithMode(ThemeMode.Light);
        Assert.Equal(selection, settings.SaveAppearance(selection)?.Selection);
        Assert.Equal(selection.ToToken(), fixture.Preferences.Get(
            ThemeAppearance.PreferenceKey, ""));

        // The quiz settings are a learner's rows: without one the page takes no change.
        var beforeWrites = fixture.Preferences.WriteCount;
        Assert.True(settings.Edit(draft => draft with {
            AutoplayAudio = false, AutoAdvanceSeconds = 4.5
        }));
        await settings.WhenStoredAsync();
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.True(settings.State.Quiz!.AutoplayAudio);
        Assert.Equal(2, settings.State.Quiz.AutoAdvanceSeconds);
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.Equal(beforeWrites, fixture.Preferences.WriteCount);
        Assert.Equal(0, fixture.Speech.CallCount);

        settings.Close();
        using var reopened = fixture.CreateLocalSettings();
        Assert.True(reopened.Open(OwnerA));
        Assert.True(reopened.State.Quiz!.AutoplayAudio);
        Assert.Equal(selection, ThemeAppearance.Load(
            fixture.Preferences, preview.AppearanceToken,
            preferStoredPreviewAppearance: true).Selection);
        Assert.Equal(preview.AppearanceToken,
            ThemeAppearance.Load(
                fixture.Preferences, preview.AppearanceToken).Selection.ToToken());
        Assert.Equal(beforeRows, fixture.SqliteChanges());
        Assert.Equal(new[] { "Owned A", "Owned B" }, fixture.ProfileNames());
    }

    [Fact]
    public void LocalOnlySettingsShowTheDevicesVoiceOfTheChosenLanguageAndAskForNoVoices()
    {
        using var fixture = new SettingsSqlite();
        using var settings = fixture.CreateLocalSettings();
        Assert.True(settings.Open(OwnerA));
        Assert.False(settings.State.VoiceLoading);
        Assert.Equal("NativeSettings_VoicesRequireSignIn",
            settings.State.VoiceErrorKey);
        var beforeWrites = fixture.Preferences.WriteCount;

        Assert.Equal(OwnerA, settings.SelectVoiceLanguage("English"));
        Assert.False(settings.State.VoiceLoading);
        Assert.Equal("NativeSettings_VoicesRequireSignIn",
            settings.State.VoiceErrorKey);
        Assert.Equal("English", settings.State.Quiz!.VoiceLanguage);
        Assert.Equal(fixture.Quiz.Read(OwnerA, "English")!.VoiceId,
            settings.State.Quiz.VoiceId);

        Assert.Equal(beforeWrites, fixture.Preferences.WriteCount);
        Assert.Equal(string.Empty, fixture.Preferences.Get(
            SpeechVoicePreferences.GetPreferenceKey("English"), ""));
        Assert.Equal(0, fixture.Speech.CallCount);
    }

    [Fact]
    public void NonFixtureReleaseAndInvalidPreviewMetadataCannotBorrowActiveOwner()
    {
        using var fixture = new SettingsSqlite();
        var apparentlyAuthenticated = new NativeAuthState(
            NativePhase.Ready, NativeDestination.Dashboard, OwnerA);
        var previewCalls = 0;
        string? PreviewOwner()
        {
            previewCalls++;
            return OwnerA;
        }
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: true,
            "com.simplyprofound.sentencestudio.native.review",
            PreviewOwner, fixture.Scope, fixture.Preferences, NullLogger.Instance));
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: false,
            SettingsOwnerAccess.FixtureBundleId, PreviewOwner,
            fixture.Scope, fixture.Preferences, NullLogger.Instance));
        Assert.Equal(0, previewCalls);

        var endpoint = NativeApiEndpoint.Validate(
            "http://127.0.0.1:5081/", true);
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: true,
            SettingsOwnerAccess.FixtureBundleId,
            () => NativePreviewFixture.FromAttributes([], endpoint)?.Owner,
            fixture.Scope, fixture.Preferences, NullLogger.Instance));
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: true,
            SettingsOwnerAccess.FixtureBundleId,
            () => NativePreviewFixture.FromAttributes(
                PreviewMetadata().Where(item =>
                    item.Key != "SentenceStudio.Native.PreviewSchema"),
                endpoint)?.Owner,
            fixture.Scope, fixture.Preferences, NullLogger.Instance));
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: true,
            SettingsOwnerAccess.FixtureBundleId,
            () => NativePreviewFixture.FromAttributes(
                PreviewMetadata().Where(item =>
                    item.Key != "SentenceStudio.Native.PreviewOwnerId"),
                endpoint)?.Owner,
            fixture.Scope, fixture.Preferences, NullLogger.Instance));
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: true,
            SettingsOwnerAccess.FixtureBundleId,
            () => NativePreviewFixture.FromAttributes(
                PreviewMetadata(), NativeApiEndpoint.Validate(
                    "https://api.example.invalid/", false))?.Owner,
            fixture.Scope, fixture.Preferences, NullLogger.Instance));
        var foreign = NativePreviewFixture.FromAttributes(
            PreviewMetadata().Select(item =>
                item.Key == "SentenceStudio.Native.PreviewOwnerId"
                    ? new AssemblyMetadataAttribute(item.Key, OwnerB)
                    : item), endpoint)!;
        Assert.Null(SettingsOwnerAccess.Resolve(apparentlyAuthenticated,
            preview: true, debugBuild: true,
            SettingsOwnerAccess.FixtureBundleId,
            () => foreign.Owner, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));
    }

    private static AssemblyMetadataAttribute[] PreviewMetadata() =>
    [
        new("SentenceStudio.Native.PreviewSurface", "dashboard"),
        new("SentenceStudio.Native.PreviewSchema", "true"),
        new("SentenceStudio.Native.PreviewOwnerId", OwnerA),
        new("SentenceStudio.Native.PreviewEmail", "preview@example.invalid"),
        new("SentenceStudio.Native.PreviewAppearance", "v1.seoul-pop.dark.100")
    ];
#endif

    [Fact]
    public void NormalSettingsRequireReadyAuthenticatedOwnerAndMatchingLocalScope()
    {
        using var fixture = new SettingsSqlite();
        var ready = new NativeAuthState(
            NativePhase.Ready, NativeDestination.Dashboard, OwnerA);
        string? PreviewMustNotRun() =>
            throw new InvalidOperationException("Normal auth never calls preview.");
        Assert.Equal(OwnerA, SettingsOwnerAccess.Resolve(
            ready, preview: false, debugBuild: false, null,
            PreviewMustNotRun, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));
        Assert.Null(SettingsOwnerAccess.Resolve(
            new NativeAuthState(NativePhase.Loading, NativeDestination.SignIn),
            preview: false, debugBuild: true, null,
            PreviewMustNotRun, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));
        Assert.Null(SettingsOwnerAccess.Resolve(
            ready with { UserId = OwnerB },
            preview: false, debugBuild: true, null,
            PreviewMustNotRun, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));

        using var settings = fixture.CreateSettings();
        fixture.Preferences.Set(UserProfileRepository.ActiveProfileIdKey, OwnerB);
        Assert.Null(SettingsOwnerAccess.Resolve(
            ready, preview: false, debugBuild: true, null,
            PreviewMustNotRun, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));
        Assert.False(settings.Open(OwnerA));
        Assert.Null(settings.State.Quiz);
        fixture.Preferences.Remove(UserProfileRepository.ActiveProfileIdKey);
        Assert.Null(SettingsOwnerAccess.Resolve(
            ready, preview: false, debugBuild: true, null,
            PreviewMustNotRun, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));
        Assert.False(settings.Open(OwnerA));
        fixture.Preferences.Set(UserProfileRepository.ActiveProfileIdKey, OwnerA);
        fixture.Scope.SetActiveUser(null);
        Assert.Null(SettingsOwnerAccess.Resolve(
            ready, preview: false, debugBuild: true, null,
            PreviewMustNotRun, fixture.Scope, fixture.Preferences,
            NullLogger.Instance));
        Assert.False(settings.Open(OwnerA));
    }

    [Theory]
    [InlineData(OwnerB)]
    [InlineData(null)]
    [InlineData(OwnerA)]
    public async Task ScopeRevocationClearsDraftBeforeAnyFurtherSettingsAction(
        string? nextOwner)
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = false }));
        await settings.WhenStoredAsync();
        Assert.False(settings.State.Quiz!.AutoplayAudio);
        var beforeRows = fixture.SqliteChanges();
        var beforeWrites = fixture.Preferences.WriteCount;
        var beforeVersion = settings.ViewVersion;
        var notifications = new List<SettingsState>();
        settings.Changed += () => notifications.Add(settings.State);

        fixture.Scope.SetActiveUser(nextOwner);

        var blocked = Assert.Single(notifications);
        Assert.True(blocked.IsOpen);
        Assert.True(blocked.OwnerBlocked);
        Assert.Null(blocked.Quiz);
        Assert.Null(blocked.Overview);
        Assert.Null(blocked.FeedbackKey);
        Assert.False(blocked.VoiceLoading);
        Assert.True(settings.ViewVersion > beforeVersion);
        Assert.False(settings.Edit(draft => draft with { Direction = "Mixed" }));
        Assert.False(settings.Reset(LearnerSettings.QuizAutoplayWord));
        Assert.Null(settings.SelectVoiceLanguage("French"));
        Assert.Null(settings.SaveAppearance(
            AppearanceSelection.Default.WithMode(ThemeMode.Light)));
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Equal(beforeWrites, fixture.Preferences.WriteCount);
        Assert.Equal(beforeRows, fixture.SqliteChanges());
        Assert.Single(notifications);
    }

    [Fact]
    public async Task OldLanguageAndSameOwnerGenerationCannotPublishLateVoices()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync();
        var korean = fixture.Speech.Enqueue();
        var oldLoad = settings.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        Assert.Equal(1, fixture.Speech.CallCount);
        Assert.Equal(OwnerA, settings.SelectVoiceLanguage("English"));
        var english = fixture.Speech.Enqueue();
        var currentLoad = settings.LoadVoicesAsync(
            OwnerA, "English", CancellationToken.None);
        Assert.Equal(2, fixture.Speech.CallCount);

        korean.SetResult([
            new NativeQuizVoice("stale-korean", "Old owner option", "Korean")
        ]);
        await oldLoad.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("English", settings.State.Quiz?.VoiceLanguage);
        Assert.DoesNotContain(settings.State.Quiz!.VoiceOptions,
            option => option.Id == "stale-korean");
        Assert.True(settings.State.VoiceLoading);

        fixture.Scope.SetActiveUser(OwnerA);
        Assert.True(settings.State.OwnerBlocked);
        english.SetResult([
            new NativeQuizVoice("stale-english", "Late option", "English")
        ]);
        await currentLoad.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(settings.State.Quiz);
        Assert.False(settings.State.VoiceLoading);
        Assert.Null(settings.State.VoiceErrorKey);
    }

    [Fact]
    public async Task SaveDuringVoiceDiscoveryWaitsForAStableVoiceSelection()
    {
        using var fixture = new SettingsSqlite();
        var voiceKey = SpeechVoicePreferences.GetPreferenceKey("Korean");
        // The voice this device held before voices were the learner's rows.
        fixture.Preferences.Set(voiceKey, "voice-v1");
        using var settings = await fixture.OpenSettingsAsync();
        Assert.True(settings.State.VoiceLoading);
        Assert.Equal("voice-v1", settings.State.Quiz!.VoiceId);
        Assert.Equal("voice-v1", settings.State.Overview!.Own.Own("Korean", LearnerSettings.Voice));
        var voices = fixture.Speech.Enqueue();
        var pending = settings.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        Assert.Equal(1, fixture.Speech.CallCount);
        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = false }));
        await settings.WhenStoredAsync();
        var appearance = AppearanceSelection.Default.WithMode(ThemeMode.Light);
        Assert.Equal(appearance,
            settings.SaveAppearance(appearance)?.Selection);
        Assert.Equal(appearance.ToToken(), fixture.Preferences.Get(
            ThemeAppearance.PreferenceKey, ""));
        var beforeWrites = fixture.Preferences.WriteCount;

        settings.SaveQuiz();
        await settings.WhenStoredAsync();

        Assert.Equal(beforeWrites, fixture.Preferences.WriteCount);
        Assert.Null(settings.State.FeedbackKey);
        Assert.Equal("voice-v1", fixture.Quiz.Read(OwnerA)!.VoiceId);
        // The switch was stored as it was changed (issue 581), with the stored voice kept;
        // only Save Preferences waits for the voices.
        Assert.False(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);

        voices.SetResult([
            new NativeQuizVoice("voice-v2", "Available voice", "Korean")
        ]);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(settings.State.VoiceLoading);
        Assert.Equal("voice-v2", settings.State.Quiz!.VoiceId);
        Assert.Equal("voice-v1", fixture.Preferences.Get(voiceKey, ""));
        Assert.Null(settings.State.FeedbackKey);

        settings.Close();
        using var reopened = fixture.CreateSettings();
        Assert.True(reopened.Open(OwnerA));
        Assert.Equal("voice-v1", reopened.State.Quiz!.VoiceId);
        Assert.False(reopened.State.Quiz.AutoplayAudio);
        Assert.Null(reopened.State.FeedbackKey);

        var renewedVoices = fixture.Speech.Enqueue();
        var renewed = reopened.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        renewedVoices.SetResult([
            new NativeQuizVoice("voice-v2", "Available voice", "Korean")
        ]);
        await renewed.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("voice-v2", reopened.State.Quiz!.VoiceId);
        Assert.True(reopened.Edit(draft => draft with { AutoplayAudio = false }));
        reopened.SaveQuiz();
        await reopened.WhenStoredAsync();
        Assert.Equal("Settings_PreferencesSaved", reopened.State.FeedbackKey);
        Assert.Equal("voice-v2", fixture.Preferences.Get(voiceKey, ""));
        Assert.Equal("voice-v2", Assert.Single(fixture.Rows(OwnerA, LearnerSettings.Voice)).Value);
        Assert.False(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);

        reopened.Close();
        using var saved = fixture.CreateSettings();
        Assert.True(saved.Open(OwnerA));
        Assert.Equal("voice-v2", saved.State.Quiz!.VoiceId);
        Assert.False(saved.State.Quiz.AutoplayAudio);
        Assert.Null(saved.State.FeedbackKey);
    }

    [Fact]
    public async Task VoiceReplacementAfterSaveClearsSavedFeedbackUntilResaved()
    {
        using var fixture = new SettingsSqlite();
        var voiceKey = SpeechVoicePreferences.GetPreferenceKey("Korean");
        fixture.Preferences.Set(voiceKey, "voice-v1");
        using var settings = await fixture.OpenSettingsAsync();
        var currentVoices = fixture.Speech.Enqueue();
        var firstLoad = settings.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        currentVoices.SetResult([
            new NativeQuizVoice("voice-v1", "Current voice", "Korean")
        ]);
        await firstLoad.WaitAsync(TimeSpan.FromSeconds(5));
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Equal("Settings_PreferencesSaved", settings.State.FeedbackKey);
        Assert.Equal("voice-v1", fixture.Preferences.Get(voiceKey, ""));

        var replacement = fixture.Speech.Enqueue();
        var refresh = settings.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        Assert.True(settings.State.VoiceLoading);
        var beforeRefreshSave = fixture.Preferences.WriteCount;
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Equal(beforeRefreshSave, fixture.Preferences.WriteCount);
        replacement.SetResult([
            new NativeQuizVoice("voice-v2", "New voice", "Korean")
        ]);
        await refresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("voice-v2", settings.State.Quiz!.VoiceId);
        Assert.Equal("voice-v1", fixture.Preferences.Get(voiceKey, ""));
        Assert.Null(settings.State.FeedbackKey);
    }

    [Fact]
    public async Task CloseAndDisposeIgnoreCapturedCallbacksAndVoiceCompletions()
    {
        using var fixture = new SettingsSqlite();
        var settings = await fixture.OpenSettingsAsync();
        var voices = fixture.Speech.Enqueue();
        var pending = settings.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        var notifications = 0;
        settings.Changed += () => notifications++;
        settings.Close();
        var afterClose = settings.ViewVersion;
        fixture.Scope.SetActiveUser(OwnerB);
        Assert.Equal(afterClose, settings.ViewVersion);
        Assert.Equal(0, notifications);
        Assert.False(settings.Edit(draft => draft with { VoiceId = "closed" }));
        Assert.Null(settings.SaveAppearance(AppearanceSelection.Default));
        settings.SaveQuiz();
        voices.SetResult([
            new NativeQuizVoice("late", "After Back", "Korean")
        ]);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(settings.State.Quiz);
        Assert.Equal(0, notifications);

        fixture.Preferences.Set(UserProfileRepository.ActiveProfileIdKey, OwnerB);
        Assert.True(settings.Open(OwnerB));
        settings.Dispose();
        var afterDispose = settings.ViewVersion;
        fixture.Scope.SetActiveUser(null);
        Assert.Equal(afterDispose, settings.ViewVersion);
        Assert.Equal(0, notifications);
        Assert.Null(settings.State.Quiz);
        Assert.Empty(fixture.Rows(OwnerB));
    }

    // Issue 581: Autoplay Audio was switched off, Save Preferences (the form's last row) was
    // not tapped, and the quiz still autoplayed: it reads the stored preference.
    [Fact]
    public async Task AChangedQuizSettingIsStoredWithoutSavePreferences()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);
        Assert.True(fixture.Quiz.Read(OwnerA)!.UseAudioPrompt);

        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = false }));
        // The switch shows what was asked for while it is stored.
        Assert.False(settings.State.Quiz!.AutoplayAudio);
        await settings.WhenStoredAsync();

        // What the quiz reads at its next turn (VocabularyQuizPreferences' own key).
        Assert.False(fixture.Preferences.Get("vocab_quiz_autoplay_vocab", true));
        Assert.False(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);
        Assert.False(settings.State.Quiz!.AutoplayAudio);
        Assert.Null(settings.State.FeedbackKey);
        Assert.Equal(LearnerSettings.No,
            Assert.Single(fixture.Rows(OwnerA, LearnerSettings.QuizAutoplayWord)).Value);

        Assert.True(settings.Edit(draft => draft with {
            AudioPrompt = false, Direction = "Mixed", AutoAdvanceSeconds = 4.5
        }));
        await settings.WhenStoredAsync();
        var stored = fixture.Quiz.Read(OwnerA)!;
        Assert.False(stored.UseAudioPrompt);
        Assert.Equal("Mixed", stored.Direction);
        Assert.Equal(4500, stored.AutoAdvanceDurationMs);

        settings.Close();
        using var reopened = fixture.CreateSettings(allowVoiceDiscovery: false);
        Assert.True(reopened.Open(OwnerA));
        Assert.False(reopened.State.Quiz!.AutoplayAudio);
        Assert.False(reopened.State.Quiz.AudioPrompt);
        Assert.Empty(fixture.Rows(OwnerB));
    }

    // Review of pull request #583: a change is stored while the voices still load, so a store
    // that did not take can be followed by the list replacing the voice. The switch then shows
    // the stored row while the quiz still reads the device's value, and the failure is the
    // only thing that says so: it stays until a store succeeds.
    [Fact]
    public async Task AChangedQuizSettingThatTheDeviceDidNotTakeStaysSaidWhenTheVoicesArrive()
    {
        using var fixture = new SettingsSqlite();
        var voiceKey = SpeechVoicePreferences.GetPreferenceKey("Korean");
        fixture.Preferences.Set(voiceKey, "voice-v1");
        using var settings = await fixture.OpenSettingsAsync();
        var voices = fixture.Speech.Enqueue();
        var pending = settings.LoadVoicesAsync(
            OwnerA, "Korean", CancellationToken.None);
        Assert.True(settings.State.VoiceLoading);
        fixture.Preferences.DropKey = "vocab_quiz_autoplay_vocab";

        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = false }));
        await settings.WhenStoredAsync();
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);

        voices.SetResult([
            new NativeQuizVoice("voice-v2", "Available voice", "Korean")
        ]);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(settings.State.VoiceLoading);
        Assert.Equal("voice-v2", settings.State.Quiz!.VoiceId);
        Assert.False(settings.State.Quiz.AutoplayAudio);
        Assert.True(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);

        // A change that leaves the page as it was stores nothing, and the failure stays.
        var seconds = settings.State.Quiz.AutoAdvanceSeconds;
        Assert.True(settings.Edit(draft => draft with { AutoAdvanceSeconds = seconds }));
        await settings.WhenStoredAsync();
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.True(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);

        // Choosing another voice language starts the voices again; the failure stays.
        Assert.Equal(OwnerA, settings.SelectVoiceLanguage("English"));
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.False(settings.State.Quiz!.AutoplayAudio);

        // The device takes values again: the next change brings it in step and the failure goes.
        fixture.Preferences.DropKey = null;
        Assert.True(settings.Edit(draft => draft with { AutoAdvanceSeconds = seconds + 1 }));
        await settings.WhenStoredAsync();
        Assert.Null(settings.State.FeedbackKey);
        Assert.Null(settings.State.Notice);
        Assert.False(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);
        Assert.False(fixture.Preferences.Get("vocab_quiz_autoplay_vocab", true));
    }

    [Fact]
    public async Task AChangeThatLeavesThePageAsItWasWritesNothing()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        var seconds = settings.State.Quiz!.AutoAdvanceSeconds;
        var beforeWrites = fixture.Preferences.WriteCount;
        var beforeRows = fixture.SqliteChanges();
        var version = settings.ViewVersion;

        Assert.True(settings.Edit(draft => draft with { AutoAdvanceSeconds = seconds }));
        await settings.WhenStoredAsync();

        Assert.Equal(beforeWrites, fixture.Preferences.WriteCount);
        Assert.Equal(beforeRows, fixture.SqliteChanges());
        Assert.Equal(version, settings.ViewVersion);
        Assert.Empty(fixture.Rows(OwnerA));
    }

    [Fact]
    public async Task TurningTheLastModalityOffRestoresTextAtOnceAndSaysSo()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(settings.Edit(draft => draft with { AudioPrompt = false }));
        await settings.WhenStoredAsync();
        Assert.Null(settings.State.FeedbackKey);
        var version = settings.ViewVersion;

        Assert.True(settings.Edit(draft => draft with { TextPrompt = false }));

        Assert.Equal("Settings_ModalityRequired", settings.State.FeedbackKey);
        Assert.True(settings.State.Quiz!.TextPrompt);
        Assert.NotEqual(version, settings.ViewVersion);
        await settings.WhenStoredAsync();
        Assert.True(fixture.Quiz.Read(OwnerA)!.UseTextPrompt);
        Assert.Empty(fixture.Rows(OwnerA, LearnerSettings.QuizPromptText));
    }

    [Fact]
    public async Task UnpersistedAppearanceOrQuizPreferenceNeverShowsSavedFeedback()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        fixture.Preferences.DropKey = ThemeAppearance.PreferenceKey;
        Assert.Null(settings.SaveAppearance(
            AppearanceSelection.Default.WithMode(ThemeMode.Light)));
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        fixture.Preferences.DropKey = "vocab_quiz_autoplay_vocab";
        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = false }));
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.False(settings.State.Quiz!.AutoplayAudio);
        Assert.True(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);
    }

    [Theory]
    [InlineData("vocab_quiz_autoplay_vocab", "Toggles")]
    [InlineData("vocab_quiz_hide_choices_until_revealed", "Toggles")]
    [InlineData("vocab_quiz_use_audio_prompt", "Modalities")]
    [InlineData("vocab_quiz_auto_advance_duration", "Save")]
    public async Task AFailedStoreIsShownInTheSectionOfTheControlThatChanged(string key, string placeName)
    {
        // Issue 615: the page is long, so the failure belongs beside the control the learner is on.
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        fixture.Preferences.DropKey = key;

        Assert.True(settings.Edit(draft => key switch
        {
            "vocab_quiz_autoplay_vocab" => draft with { AutoplayAudio = !draft.AutoplayAudio },
            "vocab_quiz_hide_choices_until_revealed" => draft with { HideChoices = !draft.HideChoices },
            "vocab_quiz_use_audio_prompt" => draft with { AudioPrompt = !draft.AudioPrompt },
            _ => draft with { AutoAdvanceSeconds = draft.AutoAdvanceSeconds == 4 ? 6 : 4 },
        }));
        await settings.WhenStoredAsync();

        var place = Enum.Parse<SettingsFeedbackPlace>(placeName);
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        foreach (var each in Enum.GetValues<SettingsFeedbackPlace>())
            Assert.Equal(each == place, settings.State.HasFeedbackAt(each));
    }

    [Fact]
    public async Task AFailedSavePreferencesIsShownBesideTheSaveButtonNotAtThePagesTop()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        fixture.Preferences.DropKey = "vocab_quiz_autoplay_vocab";
        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = false }));
        await settings.WhenStoredAsync();
        Assert.True(settings.State.HasFeedbackAt(SettingsFeedbackPlace.Toggles));

        settings.SaveQuiz();
        await settings.WhenStoredAsync();

        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.True(settings.State.HasFeedbackAt(SettingsFeedbackPlace.Save));
        Assert.False(settings.State.HasFeedbackAt(SettingsFeedbackPlace.Toggles));
    }

    [Fact]
    public async Task TheRestoredTextPromptAndTheSavedNoticeAreShownWhereTheLearnerActed()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(settings.Edit(draft => draft with {
            TextPrompt = false, AudioPrompt = false, PhotoPrompt = false
        }));
        Assert.Equal("Settings_ModalityRequired", settings.State.FeedbackKey);
        Assert.True(settings.State.HasFeedbackAt(SettingsFeedbackPlace.Modalities));

        settings.SaveQuiz();
        await settings.WhenStoredAsync();

        Assert.Equal("Settings_PreferencesSaved", settings.State.FeedbackKey);
        Assert.True(settings.State.HasFeedbackAt(SettingsFeedbackPlace.Save));
    }

    [Fact]
    public async Task AFailedStoreIsAlsoSaidOverThePageTop_UntilARetryWorksOrItIsClosed()
    {
        // Issue 615: at large text sizes the row beside the control can be below the screen's
        // edge, so the failure is also a notice over the top that the page always shows.
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.Null(settings.State.Notice);
        fixture.Preferences.DropKey = "vocab_quiz_autoplay_vocab";

        Assert.True(settings.Edit(draft => draft with { AutoplayAudio = !draft.AutoplayAudio }));
        await settings.WhenStoredAsync();
        var first = settings.State.Notice;
        Assert.NotNull(first);
        Assert.Equal(NativeMessageKind.Error, first.Kind);
        Assert.Equal(NativeText.SaveFailed, first.Key);

        // A retry that fails again says it again, as a new notice.
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        var second = settings.State.Notice;
        Assert.NotNull(second);
        Assert.NotEqual(first.Id, second.Id);
        settings.DismissNotice(first.Id);
        Assert.Same(second, settings.State.Notice);
        settings.DismissNotice(second.Id);
        Assert.Null(settings.State.Notice);
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);

        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.NotNull(settings.State.Notice);
        // Save Preferences copies the learner's settings onto the device again.
        fixture.Preferences.DropKey = null;
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Null(settings.State.Notice);
        Assert.Equal("Settings_PreferencesSaved", settings.State.FeedbackKey);
        Assert.False(fixture.Quiz.Read(OwnerA)!.AutoPlayAudio);
    }

    [Fact]
    public async Task ASwitchFailure_StaysBesideTheSwitches_AfterItsToastIsClosed()
    {
        // Issue 615 review: the toast goes after a few seconds; the switch still shows a value the
        // device does not hold, so the row beside the switches must still say why.
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        fixture.Preferences.DropKey = "vocab_quiz_hide_choices_until_revealed";
        Assert.True(settings.Edit(draft => draft with { HideChoices = !draft.HideChoices }));
        await settings.WhenStoredAsync();

        settings.DismissNotice(settings.State.Notice!.Id);

        Assert.Null(settings.State.Notice);
        Assert.Equal(NativeText.SaveFailed, settings.State.FeedbackKey);
        Assert.True(settings.State.HasFeedbackAt(SettingsFeedbackPlace.Toggles));
    }

    [Fact]
    public async Task TextOffWithAudioOnStaysOffWhenSettingsIsOpenedAgain()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(settings.State.Quiz!.AudioPrompt);
        Assert.True(settings.Edit(draft => draft with { TextPrompt = false }));
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Equal("Settings_PreferencesSaved", settings.State.FeedbackKey);
        Assert.False(settings.State.Quiz!.TextPrompt);
        Assert.False(fixture.Quiz.Read(OwnerA)!.UseTextPrompt);

        settings.Close();
        Assert.True(settings.Open(OwnerA));

        Assert.False(settings.State.Quiz!.TextPrompt);
        Assert.True(settings.State.Quiz.AudioPrompt);
    }

    [Fact]
    public async Task TheRestoredTextPromptIsAlsoSaidOverThePageTop_AndASavedNoticeIsNot()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(settings.Edit(draft => draft with {
            TextPrompt = false, AudioPrompt = false, PhotoPrompt = false
        }));

        Assert.Equal(NativeMessageKind.Warning, settings.State.Notice?.Kind);
        Assert.Equal("Settings_ModalityRequired", settings.State.Notice?.Key);
        await settings.WhenStoredAsync();
        // The stores of the other switches leave the reason on screen.
        Assert.Equal("Settings_ModalityRequired", settings.State.Notice?.Key);
        settings.SaveQuiz();
        await settings.WhenStoredAsync();
        Assert.Null(settings.State.Notice);
    }

    [Fact]
    public async Task ExistingAllOffSafeguardSavesTextInsteadOfAValuelessPrompt()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        Assert.True(settings.Edit(draft => draft with {
            TextPrompt = false, AudioPrompt = false, PhotoPrompt = false
        }));

        // The change is stored as it is made (issue 581), so the safeguard answers at once.
        Assert.Equal("Settings_ModalityRequired", settings.State.FeedbackKey);
        Assert.True(settings.State.Quiz!.TextPrompt);
        settings.SaveQuiz();
        await settings.WhenStoredAsync();

        Assert.Equal("Settings_PreferencesSaved", settings.State.FeedbackKey);
        var saved = fixture.Quiz.Read(OwnerA)!;
        Assert.True(saved.UseTextPrompt);
        Assert.False(saved.UseAudioPrompt);
        Assert.False(saved.UsePhotoPrompt);
    }

    [Fact]
    public async Task SameOwnerRepublishDuringAStoreStopsFurtherStores()
    {
        using var fixture = new SettingsSqlite();
        using var settings = await fixture.OpenSettingsAsync(allowVoiceDiscovery: false);
        var beforeWrites = fixture.Preferences.WriteCount;
        fixture.Preferences.AfterWrite = key =>
        {
            if (key == "vocab_quiz_display_direction")
                fixture.Scope.SetActiveUser(OwnerA);
        };
        // The change is the store (issue 581): the republish arrives during its first setting.
        Assert.True(settings.Edit(draft => draft with {
            Direction = "Mixed", AutoplayAudio = false
        }));
        await settings.WhenStoredAsync();

        Assert.True(settings.State.OwnerBlocked);
        Assert.Null(settings.State.Quiz);
        Assert.Null(settings.State.FeedbackKey);
        Assert.Equal(beforeWrites + 1, fixture.Preferences.WriteCount);
        Assert.True(fixture.Preferences.Get("vocab_quiz_autoplay_vocab", true));
        Assert.Empty(fixture.Rows(OwnerA, LearnerSettings.QuizAutoplayWord));
    }

    [Theory]
    [InlineData("AppResources.resx")]
    [InlineData("AppResources.ko.resx")]
    public void OwnerAndUnauthenticatedVoiceFeedbackAreLocalized(string file)
    {
        var root = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!,
            "../../src/SentenceStudio.Shared/Resources/Strings"));
        var entries = XDocument.Load(Path.Combine(root, file))
            .Descendants("data").ToArray();
        foreach (var key in new[]
        {
            "NativeSettings_OwnerUnavailable",
            "NativeSettings_CurrentVoice",
            "NativeSettings_VoicesRequireSignIn",
            "Settings_PreferencesSaved",
            "Settings_ModalityRequired"
        })
            Assert.Contains(entries, entry =>
                entry.Attribute("name")?.Value == key
                && !string.IsNullOrWhiteSpace(entry.Element("value")?.Value));
    }

    private static string CurrentFile(
        [System.Runtime.CompilerServices.CallerFilePath] string file = "") => file;

    private sealed class SettingsSqlite : IDisposable
    {
        private readonly SqliteConnection _connection =
            new("Data Source=:memory:");
        private readonly ServiceProvider _services;
        private LanguageSettingsCoordinator? _language;

        internal SettingsSqlite()
        {
            _connection.Open();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton(Scope);
            services.AddSingleton<IPreferencesService>(Preferences);
            services.AddSingleton<INativeQuizSpeechSource>(Speech);
            services.AddSingleton<UserProfileRepository>();
            SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Singleton);
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
            services.AddSingleton<DeviceStudySettings>();
            services.AddSingleton<NativeQuizSettings>();
            _services = services.BuildServiceProvider();
            using (var scope = _services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Database.EnsureCreated();
                // Owner A studies two languages, so Settings opens on All languages.
                db.UserProfiles.AddRange(
                    new UserProfile
                    {
                        Id = OwnerA, Name = "Owned A", NativeLanguage = "English",
                        TargetLanguage = "Korean", TargetLanguages = "Korean,Spanish",
                    },
                    new UserProfile
                    {
                        Id = OwnerB, Name = "Owned B", NativeLanguage = "English", TargetLanguage = "Korean",
                    });
                db.SaveChanges();
            }
            Preferences.Set(UserProfileRepository.ActiveProfileIdKey, OwnerA);
            Scope.SetActiveUser(OwnerA);
        }

        internal DeviceUserScopeProvider Scope { get; } = new();
        internal MemoryPreferences Preferences { get; } = new();
        internal HeldVoices Speech { get; } = new();
        internal NativeQuizSettings Quiz => _services.GetRequiredService<NativeQuizSettings>();

        /// <summary>The Settings list's coordinator, whose scope and rows the page shows.</summary>
        internal LanguageSettingsCoordinator Language => _language ??= new LanguageSettingsCoordinator(
            _services.GetRequiredService<UserProfileRepository>(), Scope,
            NullLogger<LanguageSettingsCoordinator>.Instance,
            _services.GetRequiredService<DeviceStudySettings>());

        internal SettingsCoordinator CreateSettings(
            bool allowVoiceDiscovery = true) =>
            new(Scope, Preferences, Quiz,
                NullLogger<SettingsCoordinator>.Instance,
                Language, allowVoiceDiscovery);

        /// <summary>A Debug preview's page: no signed-in learner, so no settings by language.</summary>
        internal SettingsCoordinator CreateLocalSettings() =>
            new(Scope, Preferences, Quiz,
                NullLogger<SettingsCoordinator>.Instance,
                languageSettings: null, allowVoiceDiscovery: false);

        /// <summary>
        /// Owner A signed in (their settings applied to the device), Settings opened, then the
        /// Voice and Quiz page.
        /// </summary>
        internal async Task<SettingsCoordinator> OpenSettingsAsync(bool allowVoiceDiscovery = true)
        {
            Assert.True(await _services.GetRequiredService<DeviceStudySettings>().ApplyAsync(OwnerA));
            Assert.True(await Language.OpenAsync(OwnerA));
            var settings = CreateSettings(allowVoiceDiscovery);
            Assert.True(settings.Open(OwnerA));
            return settings;
        }

        internal long SqliteChanges()
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT total_changes()";
            return Convert.ToInt64(command.ExecuteScalar());
        }

        internal string[] ProfileNames()
        {
            using var scope = _services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .UserProfiles.AsNoTracking().OrderBy(row => row.Name)
                .Select(row => row.Name!).ToArray();
        }

        internal LearnerSetting[] Rows(string owner, string? name = null)
        {
            using var scope = _services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .LearnerSettings.AsNoTracking()
                .Where(row => row.UserProfileId == owner && (name == null || row.Name == name))
                .ToArray();
        }

        public void Dispose()
        {
            _language?.Dispose();
            _services.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class MemoryPreferences : IPreferencesService
    {
        private readonly ConcurrentDictionary<string, object> _values = new();
        private int _writes;

        internal string? DropKey { get; set; }
        internal Action<string>? AfterWrite { get; set; }
        internal int WriteCount => Volatile.Read(ref _writes);

        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed
                ? typed : defaultValue;

        public void Set<T>(string key, T value)
        {
            if (key == DropKey)
                return;
            _values[key] = value!;
            Interlocked.Increment(ref _writes);
            AfterWrite?.Invoke(key);
        }

        public void Remove(string key) => _values.TryRemove(key, out _);
        public void Clear() => throw new NotSupportedException();
    }

    private sealed class HeldVoices : INativeQuizSpeechSource
    {
        private readonly Queue<TaskCompletionSource<IReadOnlyList<NativeQuizVoice>>>
            _queued = new();
        internal int CallCount { get; private set; }

        internal TaskCompletionSource<IReadOnlyList<NativeQuizVoice>> Enqueue()
        {
            var next = new TaskCompletionSource<IReadOnlyList<NativeQuizVoice>>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _queued.Enqueue(next);
            return next;
        }

        public Task<IReadOnlyList<NativeQuizVoice>> GetVoicesAsync(
            string owner, string language, CancellationToken cancellationToken)
        {
            CallCount++;
            return _queued.Dequeue().Task;
        }

        public Task<Stream?> SynthesizeAsync(
            string owner, string promptText, string voiceId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

file static class AppearanceSave
{
    // Same call as AppController.Appearance.cs.
    internal static SentenceStudio.Native.iOS.Styling.ThemeAppearance? SaveAppearance(
        this SettingsCoordinator settings, AppearanceSelection selection) =>
        settings.SaveAppearance(selection, SentenceStudio.Native.iOS.Styling.ThemeAppearance.Save);
}
