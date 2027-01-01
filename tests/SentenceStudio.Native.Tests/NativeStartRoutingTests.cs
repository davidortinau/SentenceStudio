using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Where a sign-in leads an account that only looks set up, since registering gives every profile English and Korean
/// (docs/moeum.md, "Milestone 7").
/// </summary>
public sealed class NativeStartRoutingTests
{
    private const string A = NativeSliceFixture.UserA;

    private static async Task NewAsync(NativeSliceFixture fixture)
    {
        await fixture.SeedProfileAsync(A);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.UserProfiles.Single(row => row.Id == A).CreatedAt = SentenceStudio.Services.Starting.StartDefaults.NewAccountsFrom.AddDays(1);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task An_account_confirmed_later_gets_the_start_also_after_a_restart_without_a_connection()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
        Assert.True(auth.AccountConfirmed);

        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.RestoreAsync()).Destination);
        Assert.False(auth.AccountConfirmed);

        Assert.True(await auth.CompleteStartAsync());
        Assert.Equal((NativePhase.Ready, NativeDestination.Dashboard), (auth.State.Phase, auth.State.Destination));
        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
    }

    [Theory]
    [InlineData("A2", NativeSyncOutcome.Confirmed)]
    [InlineData(null, NativeSyncOutcome.Offline)]
    public async Task An_account_somebody_set_up_or_one_not_confirmed_opens_Study(string? level, NativeSyncOutcome outcome)
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await fixture.SeedProfileAsync(A);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.UserProfiles.Single(profile => profile.Id == A).TargetCEFRLevel = level;
            await db.SaveChangesAsync();
        }
        fixture.Sync.Outcome = outcome;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
    }

    /// <summary>Begun here, finished on another device: the route may not undo that.</summary>
    [Fact]
    public async Task What_was_chosen_elsewhere_stands()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = db.UserProfiles.Single(row => row.Id == A);
            (profile.Name, profile.TargetLanguage, profile.TargetCEFRLevel) = ("Elsewhere", "German", "B2");
            await db.SaveChangesAsync();
        }
        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        using var check = fixture.Scope();
        var stored = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(("Elsewhere", "German", "B2", 0), (stored.UserProfiles.Single(row => row.Id == A).Name, stored.UserProfiles.Single(row => row.Id == A).TargetLanguage,
            stored.UserProfiles.Single(row => row.Id == A).TargetCEFRLevel, stored.LearningResources.Count()));
    }

    // What the onboarding of the version before asked, with what it took for granted.
    private static async Task AnswerAsync(NativeSliceFixture fixture)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = db.UserProfiles.Single(row => row.Id == A);
        (profile.Name, profile.NativeLanguage, profile.TargetLanguage, profile.DisplayLanguage, profile.PreferredSessionMinutes, profile.TargetCEFRLevel) =
            ("Here", "English", "Korean", "English", 15, "A2");
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// The version before left only its marker and, once the last page was answered, the profile. Nothing answered is a new
    /// account; what was answered stands, and the start is asked either way.
    /// </summary>
    [Theory]
    [InlineData(false, NativeSyncOutcome.Confirmed, NativeDestination.Onboarding)]
    [InlineData(false, NativeSyncOutcome.Offline, NativeDestination.Onboarding)]
    [InlineData(true, NativeSyncOutcome.Confirmed, NativeDestination.Dashboard)]
    [InlineData(true, NativeSyncOutcome.Offline, NativeDestination.Onboarding)]
    public async Task An_onboarding_the_version_before_left_open_comes_through(bool answered, NativeSyncOutcome outcome, NativeDestination destination)
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        if (answered)
            await AnswerAsync(fixture);
        await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        fixture.Preferences.Set("onboarding_pending:" + A, true);
        fixture.Restart();
        fixture.Sync.Outcome = outcome;
        var auth = fixture.Auth;
        Assert.Equal(destination, (await auth.RestoreAsync()).Destination);
        Assert.True(await auth.CompleteStartAsync());
        fixture.Restart();
        fixture.Sync.Outcome = NativeSyncOutcome.Offline;
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        using var check = fixture.Scope();
        Assert.Equal(answered ? "A2" : null, check.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles.Single(row => row.Id == A).TargetCEFRLevel);
    }

    private static async Task UsedElsewhereAsync(NativeSliceFixture fixture, string what)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (what == "a word")
            db.VocabularyWords.Add(new() { Id = "elsewhere", UserProfileId = A, TargetLanguageTerm = "친구", NativeLanguageTerm = "friend", Language = "Korean" });
        else if (what == "a skill")
            db.SkillProfiles.Add(new() { Id = "elsewhere", UserProfileId = A, Title = "Talking", Language = "Korean" });
        else
            db.DiaryEntries.Add(new() { Id = "elsewhere", UserProfileId = A, Content = "Day one", Language = "Korean" });
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("a word", false)]
    [InlineData("a skill", false)]
    [InlineData("a diary entry", false)]
    // The start on this device had begun to set the account up.
    [InlineData("a word", true)]
    [InlineData("a diary entry", true)]
    public async Task An_account_used_since_goes_to_Study_though_its_profile_is_still_what_was_answered_here(string what, bool withStart)
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true, knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        await AnswerAsync(fixture);
        if (withStart)
            fixture.Preferences.Set(SentenceStudio.Services.Starting.StartDraft.StorageKey, (SentenceStudio.Services.Starting.StartDraft
                .New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, SettingUp = true }).ToStored());
        await UsedElsewhereAsync(fixture, what);
        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
    }

    [Fact]
    public async Task The_start_goes_on_after_it_has_set_the_account_up_and_its_words_are_still_missing()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        await AnswerAsync(fixture);
        var draft = SentenceStudio.Services.Starting.StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, SettingUp = true };
        fixture.Preferences.Set(SentenceStudio.Services.Starting.StartDraft.StorageKey, draft.ToStored());
        Assert.Equal(NativeDestination.Onboarding, (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Destination);
        fixture.Preferences.Remove(SentenceStudio.Services.Starting.StartDraft.StorageKey);
        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
    }

    [Fact]
    public async Task Nobody_signed_in_completes_no_start()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        Assert.False(await fixture.Auth.CompleteStartAsync());
    }
}
