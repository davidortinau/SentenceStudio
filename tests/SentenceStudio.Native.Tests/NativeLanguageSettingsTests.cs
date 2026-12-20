using System.Globalization;
using System.Resources;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Native.Features.Settings;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Settings by language on the native heads (docs/settings-by-language.md): the scope, where
/// each change is written (a language's own row on the device, or the value for all languages
/// through the profile API first), what a failure leaves on screen, and the text every head
/// shows, on real SQLite.
/// </summary>
public sealed class NativeLanguageSettingsTests
{
    private const string OwnerA = "language-settings-a";
    private const string OwnerB = "language-settings-b";

    private static readonly ResourceManager Resources = new(
        "SentenceStudio.Resources.Strings.AppResources", typeof(LocalizationManager).Assembly);

    private static string English(string key) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo("en")) ?? throw new InvalidOperationException(key);

    private static string Korean(string key) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo("ko")) ?? throw new InvalidOperationException(key);

    [Fact]
    public async Task OneLanguage_ShowsThatLanguageWithoutAPicker_AndAChangeIsTheValueForAllLanguages()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);

        Assert.True(await coordinator.OpenAsync(OwnerA));

        var state = coordinator.State;
        Assert.Equal(LanguageSettingsPhase.Ready, state.Phase);
        Assert.Equal("Korean", state.Scope);
        var view = LanguageSettingsView.From(state.Overview!, state.Scope, English);
        Assert.Empty(view.Scopes);
        Assert.Null(view.ScopeHint);
        Assert.Equal("Korean", view.LanguageTitle);
        Assert.False(coordinator.SelectScope(null));

        var result = await coordinator.SetSessionMinutesAsync(30);

        Assert.True(result.Saved);
        // The one setting goes to the server alone: nothing else of the profile is sent.
        Assert.Equal((OwnerA, (int?)30, (string?)null), Assert.Single(remote.Settings));
        Assert.Empty(remote.Requests);
        Assert.Equal(30, (await fixture.GetAsync(OwnerA)).PreferredSessionMinutes);
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.SessionMinutes));
        view = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("30", view.SessionLength.Selected);
        Assert.Null(view.SessionLength.OnlyFor);
        fixture.AssertUntouched(await fixture.GetAsync(OwnerB), "Owner B");
    }

    [Fact]
    public async Task TwoLanguages_StartOnAllLanguages_AndALanguageHoldsItsOwnValueUntilItIsReset()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var all = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Null(coordinator.State.Scope);
        Assert.Equal(["", "Korean", "Spanish"], all.Scopes.Select(option => option.Value));
        Assert.Equal(["All", "Korean", "Spanish"], all.Scopes.Select(option => option.Title));
        Assert.Equal("Applies to every language, unless a language has its own setting.", all.ScopeHint);
        Assert.Equal(["5 min", "10 min", "15 min", "20 min", "30 min", "45 min"],
            all.SessionLength.Options.Select(option => option.Title));
        Assert.Equal("20", all.SessionLength.Selected);
        Assert.Null(all.SessionLength.Note);
        Assert.Null(all.CurrentLevel);

        Assert.True(coordinator.SelectScope("Korean"));
        Assert.True((await coordinator.SetSessionMinutesAsync(45)).Saved);

        // A language's own value is a row on the device; the profile and the API are not touched.
        Assert.Empty(remote.Requests);
        Assert.Equal(20, (await fixture.GetAsync(OwnerA)).PreferredSessionMinutes);
        Assert.Equal("45", Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.SessionMinutes)).Value);
        var korean = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("Changes here apply to Korean only.", korean.ScopeHint);
        Assert.Equal("45", korean.SessionLength.Selected);
        Assert.Equal("Only for Korean", korean.SessionLength.OnlyFor);
        Assert.Equal("Reset to All languages", korean.SessionLength.ResetTitle);
        Assert.Equal("Reset Session length to the All languages setting", korean.SessionLength.ResetAccessibilityText);

        Assert.True(coordinator.SelectScope("Spanish"));
        var spanish = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("20", spanish.SessionLength.Selected);
        Assert.Null(spanish.SessionLength.OnlyFor);

        Assert.True(coordinator.SelectScope(null));
        all = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("20", all.SessionLength.Selected);
        Assert.Equal("Korean uses its own setting.", all.SessionLength.Note);

        Assert.True(coordinator.SelectScope("Korean"));
        Assert.True((await coordinator.ResetAsync(LearnerSettings.SessionMinutes)).Saved);

        // The row stays, with no value, so the reset reaches the learner's other devices.
        Assert.Null(Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.SessionMinutes)).Value);
        korean = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("20", korean.SessionLength.Selected);
        Assert.Null(korean.SessionLength.OnlyFor);
        Assert.Empty(remote.Requests);
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task ALevelIsChosenOnTheLanguagesScale_AndAlwaysBelongsToOneLanguage()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        // All languages has no level to set.
        Assert.False((await coordinator.SetLevelAsync(LearnerSettings.CurrentLevel, "topik:4")).Saved);
        Assert.Empty(await fixture.RowsAsync(OwnerA));

        Assert.True(coordinator.SelectScope("Korean"));
        var korean = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal(["Not set", "TOPIK 1", "TOPIK 2", "TOPIK 3", "TOPIK 4", "TOPIK 5", "TOPIK 6"],
            korean.CurrentLevel!.Options.Select(option => option.Title));
        Assert.Equal(["None", "TOPIK 1", "TOPIK 2", "TOPIK 3", "TOPIK 4", "TOPIK 5", "TOPIK 6"],
            korean.GoalLevel!.Options.Select(option => option.Title));
        Assert.Equal("", korean.CurrentLevel.Selected);

        Assert.True((await coordinator.SetLevelAsync(LearnerSettings.CurrentLevel, "topik:4")).Saved);
        Assert.True((await coordinator.SetLevelAsync(LearnerSettings.GoalLevel, "topik:6")).Saved);
        Assert.False((await coordinator.SetLevelAsync(LearnerSettings.GoalLevel, "topik:9")).Saved);
        Assert.Equal(LanguageSettingsCoordinator.SaveFailedKey, coordinator.State.ErrorKey);
        Assert.Equal(LearnerSettings.GoalLevel, coordinator.State.ErrorSetting);

        korean = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("topik:4", korean.CurrentLevel!.Selected);
        Assert.Equal("topik:6", korean.GoalLevel!.Selected);
        Assert.Equal("TOPIK 4급", LanguageSettingsView.From(coordinator.State.Overview!, "Korean", Korean)
            .CurrentLevel!.Options[4].Title);

        Assert.True(coordinator.SelectScope("Spanish"));
        Assert.Null(coordinator.State.ErrorKey);
        var spanish = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal(["Not set", "A1", "A2", "B1", "B2", "C1", "C2"],
            spanish.CurrentLevel!.Options.Select(option => option.Title));
        Assert.Equal("", spanish.CurrentLevel.Selected);
        Assert.True((await coordinator.SetLevelAsync(LearnerSettings.CurrentLevel, "cefr:B1")).Saved);

        Assert.True(coordinator.SelectScope(null));
        var all = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal([("Korean", "Korean", "TOPIK 4"), ("Spanish", "Spanish", "B1")],
            all.EachLanguage.Select(row => (row.Language, row.Title, row.Level)));

        // "Not set" takes the level away.
        Assert.True(coordinator.SelectScope("Spanish"));
        Assert.True((await coordinator.SetLevelAsync(LearnerSettings.CurrentLevel, "")).Saved);
        Assert.True(coordinator.SelectScope(null));
        all = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Equal("Not set", all.EachLanguage[1].Level);
        Assert.Empty(remote.Requests);
    }

    [Fact]
    public async Task ALevelStoredOnAnotherScaleIsShownOnTheLanguagesOwn()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        await fixture.Repository.SetLanguageSettingAsync(OwnerA, "Korean", LearnerSettings.CurrentLevel, "cefr:B1");
        using var coordinator = fixture.Coordinator(new FakeRemote());
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var all = LanguageSettingsView.From(coordinator.State.Overview!, null, English);
        Assert.Equal("TOPIK 3", all.EachLanguage[0].Level);
        Assert.Equal("topik:3", LanguageSettingsView.From(coordinator.State.Overview!, "Korean", English)
            .CurrentLevel!.Selected);
    }

    [Fact]
    public async Task TheValueForAllLanguagesGoesToTheServerFirst_ThenTheDevicesRow()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var result = await coordinator.SetSessionMinutesAsync(10);

        Assert.True(result.Saved);
        Assert.False(result.AppLanguageMoved);
        Assert.Equal((OwnerA, (int?)10, (string?)null), Assert.Single(remote.Settings));
        var stored = await fixture.GetAsync(OwnerA);
        Assert.Equal(10, stored.PreferredSessionMinutes);
        Assert.Equal("Owner A", stored.Name);
        Assert.Equal("English", stored.DisplayLanguage);
        Assert.Equal("a@example.invalid", stored.Email);
        Assert.Equal(10, coordinator.State.Overview!.ProfileSessionMinutes);
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.SessionMinutes));
        fixture.AssertUntouched(await fixture.GetAsync(OwnerB), "Owner B");
    }

    [Theory]
    [InlineData(NativeProfileRemoteOutcome.Rejected)]
    [InlineData(NativeProfileRemoteOutcome.TransportFailure)]
    [InlineData(NativeProfileRemoteOutcome.Unavailable)]
    public async Task AServerThatDoesNotTakeTheChange_ShowsTheError_AndTheStoredValueStays(
        NativeProfileRemoteOutcome outcome)
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote { RespondSetting = () => outcome };
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var result = await coordinator.SetSessionMinutesAsync(45);

        Assert.False(result.Saved);
        var state = coordinator.State;
        Assert.Equal(LanguageSettingsPhase.Ready, state.Phase);
        Assert.False(state.IsSaving);
        Assert.Equal("LanguageSettings_SaveFailed", state.ErrorKey);
        Assert.Equal(LearnerSettings.SessionMinutes, state.ErrorSetting);
        Assert.Equal("20", LanguageSettingsView.From(state.Overview!, state.Scope, English).SessionLength.Selected);
        fixture.AssertUntouched(await fixture.GetAsync(OwnerA), "Owner A");

        // Looking at another scope takes the message away.
        Assert.True(coordinator.SelectScope("Korean"));
        Assert.Null(coordinator.State.ErrorKey);
    }

    [Fact]
    public async Task AFailedRequestOrNoApi_IsAnHonestFailureWithoutALocalWrite()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote { RespondSetting = () => throw new HttpRequestException("offline") };
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        Assert.False((await coordinator.SetAppLanguageAsync(LearnerSettings.DisplayTarget)).Saved);

        Assert.Equal("LanguageSettings_SaveFailed", coordinator.State.ErrorKey);
        Assert.Equal(LearnerSettings.DisplayLanguage, coordinator.State.ErrorSetting);
        fixture.AssertUntouched(await fixture.GetAsync(OwnerA), "Owner A");

        using var offline = fixture.Coordinator(remote: null);
        Assert.True(await offline.OpenAsync(OwnerA));
        Assert.False((await offline.SetSessionMinutesAsync(45)).Saved);
        Assert.Equal("LanguageSettings_SaveFailed", offline.State.ErrorKey);
        fixture.AssertUntouched(await fixture.GetAsync(OwnerA), "Owner A");
    }

    [Fact]
    public async Task TheAppLanguage_ForAllLanguagesIsTheProfiles_AndALanguagesOwnMovesTheAppAtOnce()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));
        Assert.Equal("en", coordinator.State.Overview!.InterfaceCulture);

        var all = LanguageSettingsView.From(coordinator.State.Overview!, null, English);
        Assert.Equal([("native", "English"), ("target", "Language I study")],
            all.AppLanguage!.Options.Select(option => (option.Value, option.Title)));
        Assert.Equal("native", all.AppLanguage.Selected);
        Assert.Null(all.AppLanguageFixed);
        Assert.Equal("The app shows a studied language only where it has that translation.", all.AppLanguageFooter);

        // Korean alone: its own row, and the app is in Korean at once, as Korean is being studied.
        Assert.True(coordinator.SelectScope("Korean"));
        var korean = LanguageSettingsView.From(coordinator.State.Overview!, "Korean", English);
        Assert.Equal([("native", "English"), ("target", "Korean")],
            korean.AppLanguage!.Options.Select(option => (option.Value, option.Title)));
        Assert.Null(korean.AppLanguageFooter);
        Assert.Null(korean.AppLanguageNotTranslated);
        var result = await coordinator.SetAppLanguageAsync(LearnerSettings.DisplayTarget);
        Assert.True(result.Saved);
        Assert.True(result.AppLanguageMoved);
        Assert.Empty(remote.Requests);
        Assert.Equal("ko", coordinator.State.Overview!.InterfaceCulture);
        korean = LanguageSettingsView.From(coordinator.State.Overview!, "Korean", Korean);
        Assert.Equal("target", korean.AppLanguage!.Selected);
        Assert.Equal("한국어에만 적용", korean.AppLanguage.OnlyFor);
        all = LanguageSettingsView.From(coordinator.State.Overview!, null, English);
        Assert.Equal("Korean uses its own setting.", all.AppLanguage!.Note);

        result = await coordinator.ResetAsync(LearnerSettings.DisplayLanguage);
        Assert.True(result.Saved);
        Assert.True(result.AppLanguageMoved);
        Assert.Equal("en", coordinator.State.Overview!.InterfaceCulture);

        // For all languages: the profile's display language, through the API.
        Assert.True(coordinator.SelectScope(null));
        result = await coordinator.SetAppLanguageAsync(LearnerSettings.DisplayTarget);
        Assert.True(result.Saved);
        Assert.True(result.AppLanguageMoved);
        Assert.Equal((OwnerA, (int?)null, (string?)"Target"), Assert.Single(remote.Settings));
        Assert.Equal("Target", (await fixture.GetAsync(OwnerA)).DisplayLanguage);
        Assert.Equal("target",
            LanguageSettingsView.From(coordinator.State.Overview!, null, English).AppLanguage!.Selected);
        result = await coordinator.SetAppLanguageAsync(LearnerSettings.DisplayNative);
        Assert.True(result.Saved);
        Assert.Equal("English", (await fixture.GetAsync(OwnerA)).DisplayLanguage);
        Assert.False((await coordinator.SetAppLanguageAsync("Japanese")).Saved);
        Assert.Equal(2, remote.Settings.Count);
        Assert.Empty(remote.Requests);
    }

    [Fact]
    public async Task ALanguageTheAppIsNotTranslatedInto_ShowsTheAppLanguageAsFixed_AndTakesNoChoice()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Chinese");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));
        Assert.True(coordinator.SelectScope("Chinese"));

        var chinese = LanguageSettingsView.From(coordinator.State.Overview!, coordinator.State.Scope, English);
        Assert.Null(chinese.AppLanguage);
        Assert.Equal("English", chinese.AppLanguageFixed);
        Assert.Equal("The app is not translated into Chinese yet.", chinese.AppLanguageNotTranslated);

        Assert.False((await coordinator.SetAppLanguageAsync(LearnerSettings.DisplayTarget)).Saved);
        Assert.Empty(await fixture.RowsAsync(OwnerA));
        Assert.Empty(remote.Requests);
    }

    [Fact]
    public async Task ADoubleTapSharesOneStore_AndAnotherChangeMeanwhileIsNotTaken()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote { Hold = true };
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var first = coordinator.SetSessionMinutesAsync(30);
        await remote.Started.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(coordinator.State.IsSaving);
        // A change at the server can take seconds, so the head says it is saving.
        Assert.Equal(LearnerSettings.SessionMinutes, coordinator.State.SavingAtServer);
        var second = coordinator.SetSessionMinutesAsync(30);
        var other = await coordinator.SetSessionMinutesAsync(45).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(coordinator.SelectScope("Korean"));
        remote.Release();

        Assert.True((await first.WaitAsync(TimeSpan.FromSeconds(5))).Saved);
        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(5))).Saved);
        Assert.False(other.Saved);
        Assert.Single(remote.Settings);
        Assert.False(coordinator.State.IsSaving);
        Assert.Null(coordinator.State.SavingAtServer);
        Assert.Null(coordinator.State.ErrorKey);
        Assert.Equal(30, (await fixture.GetAsync(OwnerA)).PreferredSessionMinutes);
        Assert.Equal(30, coordinator.State.Overview!.ProfileSessionMinutes);
    }

    [Fact]
    public async Task AnOwnerChangeDuringTheRequest_WritesNothingHere_AndClosesTheSettings()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote { Hold = true };
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));
        var notified = 0;
        coordinator.Changed += () => Interlocked.Increment(ref notified);

        var save = coordinator.SetSessionMinutesAsync(30);
        await remote.Started.WaitAsync(TimeSpan.FromSeconds(5));
        fixture.Scope.SetActiveUser(OwnerB);
        remote.Release();

        Assert.False((await save.WaitAsync(TimeSpan.FromSeconds(5))).Saved);
        Assert.True(notified > 0);
        Assert.Equal(LanguageSettingsState.Closed, coordinator.State);
        fixture.AssertUntouched(await fixture.GetAsync(OwnerA), "Owner A");
        fixture.AssertUntouched(await fixture.GetAsync(OwnerB), "Owner B");
        Assert.False((await coordinator.SetSessionMinutesAsync(45)).Saved);
        Assert.False(coordinator.SelectScope("Korean"));
    }

    [Fact]
    public async Task AnAbsentOrForeignOwnerReadsNothingAndWritesNothing()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);

        Assert.False(await coordinator.OpenAsync(null));
        Assert.False(await coordinator.OpenAsync(OwnerB));
        Assert.Equal(LanguageSettingsState.Closed, coordinator.State);
        Assert.False((await coordinator.SetSessionMinutesAsync(45)).Saved);

        Assert.True(await coordinator.OpenAsync(OwnerA));
        Assert.True(coordinator.SelectScope("Korean"));
        fixture.Scope.SetActiveUser(null);
        Assert.Equal(LanguageSettingsState.Closed, coordinator.State);
        Assert.False((await coordinator.SetSessionMinutesAsync(45)).Saved);
        Assert.False((await coordinator.SetLevelAsync(LearnerSettings.CurrentLevel, "topik:1")).Saved);

        // The next owner starts from their own settings, never the earlier owner's scope.
        fixture.Scope.SetActiveUser(OwnerB);
        Assert.True(await coordinator.OpenAsync(OwnerB));
        Assert.Equal("Korean", coordinator.State.Scope);
        Assert.Single(coordinator.State.Overview!.Languages);
        Assert.Empty(remote.Requests);
        Assert.Empty(await fixture.RowsAsync(OwnerA));
        Assert.Empty(await fixture.RowsAsync(OwnerB));
    }

    [Fact]
    public async Task EachVisitReadsAgain_AndKeepsTheScopeTheLearnerChose()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        using var coordinator = fixture.Coordinator(new FakeRemote());
        Assert.True(await coordinator.OpenAsync(OwnerA));
        Assert.True(coordinator.SelectScope("Spanish"));

        // Another device's change arrived with a sync.
        await fixture.Repository.SetLanguageSettingAsync(OwnerA, "Spanish", LearnerSettings.SessionMinutes, "5");
        Assert.True(await coordinator.OpenAsync(OwnerA));

        Assert.Equal("Spanish", coordinator.State.Scope);
        Assert.Equal(5, coordinator.State.Overview!.For("Spanish").SessionMinutes);
    }

    [Fact]
    public async Task AProfileSaveDoesNotSendTheStudySettingsItsFormDidNotChange()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var profile = new ProfileCoordinator(fixture.Repository, fixture.Scope,
            NullLogger<ProfileCoordinator>.Instance, TestStudySettings.Create(fixture.Repository), remote);
        using var settings = fixture.Coordinator(remote);
        Assert.True(await profile.OpenAsync(OwnerA));
        Assert.True(await settings.OpenAsync(OwnerA));

        // The Profile page is open beside the Settings list while the list changes the values.
        Assert.True((await settings.SetSessionMinutesAsync(45)).Saved);
        Assert.True((await settings.SetAppLanguageAsync(LearnerSettings.DisplayTarget)).Saved);
        Assert.True(profile.SetName("Renamed"));
        Assert.True(await profile.SaveAsync());

        // The profile request has no study settings, so the server keeps what it holds by now.
        Assert.Equal(new NativeProfileFields("Renamed", "English", "Korean"),
            Assert.Single(remote.Requests).Fields);
        var stored = await fixture.GetAsync(OwnerA);
        Assert.Equal("Renamed", stored.Name);
        Assert.Equal(45, stored.PreferredSessionMinutes);
        Assert.Equal("Target", stored.DisplayLanguage);
        Assert.Equal("B1", stored.TargetCEFRLevel);
    }

    [Fact]
    public async Task ALearnerWhoNeverChoseALevelOrAnAppLanguage_IsNotGivenOneBySavingSomethingElse()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        await fixture.ClearChoicesAsync(OwnerA);
        var remote = new FakeRemote();
        using var profile = new ProfileCoordinator(fixture.Repository, fixture.Scope,
            NullLogger<ProfileCoordinator>.Instance, TestStudySettings.Create(fixture.Repository), remote);
        using var settings = fixture.Coordinator(remote);
        Assert.True(await profile.OpenAsync(OwnerA));
        Assert.True(await settings.OpenAsync(OwnerA));

        Assert.True((await settings.SetSessionMinutesAsync(45)).Saved);
        Assert.True(profile.SetName("Renamed"));
        Assert.True(await profile.SaveAsync());

        Assert.Equal((OwnerA, (int?)45, (string?)null), Assert.Single(remote.Settings));
        Assert.Equal(new NativeProfileFields("Renamed", "English", "Korean"),
            Assert.Single(remote.Requests).Fields);
        var stored = await fixture.GetAsync(OwnerA);
        Assert.Null(stored.DisplayLanguage);
        Assert.Null(stored.TargetCEFRLevel);
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.CurrentLevel));
    }

    [Fact]
    public async Task SavedAtTheServerButNotOnThisDevice_SaysSo_NotThatTheSaveFailed()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        // The server takes the change; this device then has no row to put it in.
        var remote = new FakeRemote { BeforeAnswer = () => fixture.RemoveProfileAsync(OwnerA) };
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var result = await coordinator.SetSessionMinutesAsync(45);

        Assert.False(result.Saved);
        Assert.Equal(LanguageSettingsCoordinator.SavedNotHereKey, coordinator.State.ErrorKey);
        Assert.Equal("LanguageSettings_SavedNotHere", coordinator.State.ErrorKey);
        Assert.Equal(LearnerSettings.SessionMinutes, coordinator.State.ErrorSetting);
    }

    [Fact]
    public async Task AskingForTheValueAlreadyShown_StoresNothing_AndGivesTheLanguageNoValueOfItsOwn()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        var remote = new FakeRemote();
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));
        var allLanguages = coordinator.State.Overview!;

        // A menu reports a tap on its checked choice. For all languages nothing is sent.
        Assert.False((await coordinator.SetSessionMinutesAsync(allLanguages.ProfileSessionMinutes)).Saved);
        Assert.False((await coordinator.SetAppLanguageAsync(allLanguages.AllLanguagesDisplayChoice)).Saved);
        Assert.Empty(remote.Settings);

        // For Korean, which follows All languages, the same tap writes no row.
        Assert.True(coordinator.SelectScope("Korean"));
        var korean = allLanguages.For("Korean");
        Assert.False((await coordinator.SetSessionMinutesAsync(korean.SessionMinutes)).Saved);
        Assert.False((await coordinator.SetAppLanguageAsync(korean.DisplayLanguage)).Saved);
        Assert.False((await coordinator.SetLevelAsync(LearnerSettings.GoalLevel, null)).Saved);
        Assert.Null(coordinator.State.ErrorKey);
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.SessionMinutes));
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.DisplayLanguage));
        Assert.Empty(await fixture.RowsAsync(OwnerA, LearnerSettings.GoalLevel));
        Assert.Empty(remote.Settings);

        // Another value is still a change, and so is the reset that follows it.
        var other = korean.SessionMinutes == 45 ? 30 : 45;
        Assert.True((await coordinator.SetSessionMinutesAsync(other)).Saved);
        Assert.False((await coordinator.SetSessionMinutesAsync(other)).Saved);
        Assert.Single(await fixture.RowsAsync(OwnerA, LearnerSettings.SessionMinutes));
        Assert.True((await coordinator.ResetAsync(LearnerSettings.SessionMinutes)).Saved);
    }

    [Fact]
    public async Task SavedAtTheServer_WhenTheDevicesWriteFails_SaysSoToo()
    {
        using var fixture = await Fixture.CreateAsync(studied: "Korean", alsoStudied: "Spanish");
        // The server takes the change; this device's database then refuses the write.
        var remote = new FakeRemote { BeforeAnswer = () => fixture.MakeProfileWritesFailAsync() };
        using var coordinator = fixture.Coordinator(remote);
        Assert.True(await coordinator.OpenAsync(OwnerA));

        var result = await coordinator.SetAppLanguageAsync(LearnerSettings.DisplayTarget);

        Assert.False(result.Saved);
        Assert.Equal((OwnerA, (int?)null, (string?)"Target"), Assert.Single(remote.Settings));
        Assert.Equal("LanguageSettings_SavedNotHere", coordinator.State.ErrorKey);
        Assert.Equal(LearnerSettings.DisplayLanguage, coordinator.State.ErrorSetting);
    }

    private sealed class FakeRemote : INativeProfileRemoteStore
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool Hold { get; init; }
        internal Func<string, NativeProfileFields, NativeProfileSaveResult> Respond { get; init; } =
            (_, fields) => new(NativeProfileRemoteOutcome.Saved, fields);
        internal Func<NativeProfileRemoteOutcome> RespondSetting { get; init; } = () => NativeProfileRemoteOutcome.Saved;
        internal Func<Task>? BeforeAnswer { get; init; }
        internal List<(string Owner, NativeProfileFields Fields)> Requests { get; } = [];
        internal List<(string Owner, int? Minutes, string? DisplayLanguage)> Settings { get; } = [];
        internal Task Started => _started.Task;
        internal void Release() => _release.TrySetResult();

        public Task<NativeProfileRemoteOutcome> SaveOnboardingAsync(
            string owner, NativeOnboardingDraft draft, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async Task<NativeProfileSaveResult> SaveProfileAsync(
            string owner, NativeProfileFields fields, CancellationToken cancellationToken)
        {
            lock (Requests)
                Requests.Add((owner, fields));
            _started.TrySetResult();
            if (Hold)
                await _release.Task.WaitAsync(cancellationToken);
            return Respond(owner, fields);
        }

        public async Task<NativeProfileRemoteOutcome> SaveStudySettingAsync(
            string owner, int? preferredSessionMinutes, string? displayLanguage, CancellationToken cancellationToken)
        {
            lock (Settings)
                Settings.Add((owner, preferredSessionMinutes, displayLanguage));
            _started.TrySetResult();
            if (Hold)
                await _release.Task.WaitAsync(cancellationToken);
            if (BeforeAnswer is not null)
                await BeforeAnswer();
            return RespondSetting();
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly ServiceProvider _services;
        private readonly QueryGuardFindings _queryGuardFindings = new();
        internal DeviceUserScopeProvider Scope { get; } = new();
        internal UserProfileRepository Repository => _services.GetRequiredService<UserProfileRepository>();

        private Fixture()
        {
            _connection.Open();
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            DeviceShapedDbContext.Replace(services);
            DeviceInterpreterQueryGuard.Register(services, _queryGuardFindings);
            services.AddSingleton(Scope);
            services.AddSingleton<ILogger<UserProfileRepository>>(NullLogger<UserProfileRepository>.Instance);
            services.AddSingleton<UserProfileRepository>();
            _services = services.BuildServiceProvider();
        }

        /// <summary>Owner A studies the given languages; owner B studies Korean alone.</summary>
        internal static async Task<Fixture> CreateAsync(string studied, string? alsoStudied = null)
        {
            var fixture = new Fixture();
            using var scope = fixture._services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.UserProfiles.AddRange(
                Seed(OwnerA, "Owner A", "a@example.invalid", studied,
                    alsoStudied is null ? null : studied + "," + alsoStudied),
                Seed(OwnerB, "Owner B", "b@example.invalid", "Korean", null));
            await db.SaveChangesAsync();
            fixture.Scope.SetActiveUser(OwnerA);
            return fixture;
        }

        internal LanguageSettingsCoordinator Coordinator(INativeProfileRemoteStore? remote) =>
            new(Repository, Scope, NullLogger<LanguageSettingsCoordinator>.Instance,
                TestStudySettings.Create(Repository), remote);

        internal async Task<UserProfile> GetAsync(string id)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.UserProfiles.AsNoTracking().SingleAsync(profile => profile.Id == id);
        }

        internal async Task<List<LearnerSetting>> RowsAsync(string owner, string? name = null)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.LearnerSettings.AsNoTracking()
                .Where(row => row.UserProfileId == owner && (name == null || row.Name == name)).ToListAsync();
        }

        /// <summary>A learner who never chose an app language or a level.</summary>
        internal async Task ClearChoicesAsync(string owner)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = await db.UserProfiles.SingleAsync(row => row.Id == owner);
            profile.DisplayLanguage = null;
            profile.TargetCEFRLevel = null;
            await db.SaveChangesAsync();
        }

        internal async Task MakeProfileWritesFailAsync()
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                """CREATE TRIGGER profile_writes_fail BEFORE UPDATE ON "UserProfile" BEGIN SELECT RAISE(ABORT, 'no write'); END;""");
        }

        internal async Task RemoveProfileAsync(string owner)
        {
            using var scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Remove(await db.UserProfiles.SingleAsync(row => row.Id == owner));
            await db.SaveChangesAsync();
        }

        internal void AssertUntouched(UserProfile stored, string name)
        {
            Assert.Equal(name, stored.Name);
            Assert.Equal("English", stored.NativeLanguage);
            Assert.Equal("Korean", stored.TargetLanguage);
            Assert.Equal("English", stored.DisplayLanguage);
            Assert.Equal(20, stored.PreferredSessionMinutes);
            Assert.Equal("B1", stored.TargetCEFRLevel);
        }

        private static UserProfile Seed(string id, string name, string email, string target, string? targets) => new()
        {
            Id = id, Name = name, Email = email, NativeLanguage = "English", TargetLanguage = target,
            TargetLanguages = targets, DisplayLanguage = "English", PreferredSessionMinutes = 20,
            TargetCEFRLevel = "B1", CreatedAt = DateTime.UtcNow,
        };

        public void Dispose()
        {
            try
            {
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
