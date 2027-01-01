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

    /// <summary>Begun here, finished on another device: neither the route nor the old steps may undo that.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_chosen_elsewhere_stands(bool whileOpen)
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
        if (whileOpen)
        {
            Assert.Equal(NativeOnboardingOutcome.Success,
                (await auth.SaveOnboardingProfileAsync(new NativeOnboardingDraft("Here", "English", "Korean"))).Outcome);
            Assert.Equal(NativeOnboardingOutcome.Success, (await auth.FinishOnboardingAsync(createStarter: true)).Outcome);
            Assert.Equal(NativeDestination.Dashboard, auth.State.Destination);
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

    private static readonly NativeOnboardingDraft Mine = new("Here", "English", "Korean", 15, "A2");

    private static async Task SetAsync(NativeSliceFixture fixture, NativeOnboardingDraft draft)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = db.UserProfiles.Single(row => row.Id == A);
        (profile.Name, profile.NativeLanguage, profile.TargetLanguage, profile.PreferredSessionMinutes, profile.TargetCEFRLevel) =
            (draft.Name, draft.NativeLanguage, draft.TargetLanguage, draft.PreferredSessionMinutes, draft.TargetCefrLevel);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Closed_after_the_first_saved_step_the_onboarding_goes_on_until_it_is_finished()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true, knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        Assert.Equal(NativeOnboardingOutcome.Success, (await auth.SaveOnboardingProfileAsync(Mine)).Outcome);
        fixture.Restart();
        auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.RestoreAsync()).Destination);
        Assert.Equal(NativeOnboardingOutcome.Success, (await auth.SaveOnboardingProfileAsync(Mine with { TargetCefrLevel = "B1" })).Outcome);
        Assert.Equal(3, (await auth.FinishOnboardingAsync(createStarter: true)).ContentStepsDone);
        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
        using var check = fixture.Scope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal("B1", db.UserProfiles.Single(row => row.Id == A).TargetCEFRLevel);
        Assert.Equal(1, db.LearningResources.Count());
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
        Assert.Equal(NativeOnboardingOutcome.Success, (await auth.SaveOnboardingProfileAsync(Mine)).Outcome);
        if (withStart)
            fixture.Preferences.Set(SentenceStudio.Services.Starting.StartDraft.StorageKey, (SentenceStudio.Services.Starting.StartDraft
                .New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, SettingUp = true }).ToStored());
        await UsedElsewhereAsync(fixture, what);
        fixture.Restart();
        Assert.Equal(NativeDestination.Dashboard, (await fixture.Auth.RestoreAsync()).Destination);
    }

    [Theory]
    [InlineData("a word")]
    [InlineData("a skill")]
    [InlineData("a diary entry")]
    public async Task An_account_used_while_the_onboarding_is_open_gets_no_starter_words_and_keeps_its_profile(string what)
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true, knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        await auth.SaveOnboardingProfileAsync(Mine);
        await UsedElsewhereAsync(fixture, what);
        await auth.SaveOnboardingProfileAsync(Mine with { TargetLanguage = "Spanish" });
        Assert.Equal(NativeOnboardingOutcome.Success, (await auth.FinishOnboardingAsync(createStarter: true)).Outcome);
        using var check = fixture.Scope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal("Korean", db.UserProfiles.Single(row => row.Id == A).TargetLanguage);
        Assert.Equal(0, db.LearningResources.Count(row => !row.IsSmartResource));
        Assert.Equal(what == "a skill" ? 1 : 0, db.SkillProfiles.Count());
    }

    [Fact]
    public async Task Closed_after_its_starter_words_the_onboarding_goes_on_and_makes_them_once()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true, knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        await auth.SaveOnboardingProfileAsync(Mine);
        Assert.Equal(3, (await auth.FinishOnboardingAsync(createStarter: true)).ContentStepsDone);
        // As it was before the skill and the end.
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SkillProfiles.RemoveRange(db.SkillProfiles);
            await db.SaveChangesAsync();
        }
        fixture.Preferences.Set("onboarding_pending:" + A, true);
        fixture.Preferences.Set("onboarding_starter:" + A, true);
        fixture.Preferences.Set("onboarding_sent:" + A, NativeAuthPresenter.OnboardingAnswer("Here", "English", "Korean", 15, "A2"));
        fixture.Restart();
        auth = fixture.Auth;
        Assert.Equal(NativeDestination.Onboarding, (await auth.RestoreAsync()).Destination);
        Assert.Equal(3, (await auth.FinishOnboardingAsync(createStarter: true)).ContentStepsDone);
        using var check = fixture.Scope();
        var after = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal((1, 1), (after.LearningResources.Count(row => !row.IsSmartResource), after.SkillProfiles.Count()));
    }

    [Fact]
    public async Task A_lost_answer_is_the_learners_own_save_and_the_later_answers_and_starter_words_count()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true, knowsTheStart: true);
        await NewAsync(fixture);
        var auth = fixture.Auth;
        await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        fixture.SetRemoteProfileStatus(System.Net.HttpStatusCode.InternalServerError);
        Assert.Equal(NativeOnboardingOutcome.Failed, (await auth.SaveOnboardingProfileAsync(Mine)).Outcome);
        // It had arrived, and comes down with the next sync.
        await SetAsync(fixture, Mine);
        Assert.Equal(NativeOnboardingOutcome.Failed, (await auth.SaveOnboardingProfileAsync(Mine with { TargetLanguage = "Spanish" })).Outcome);
        fixture.SetRemoteProfileStatus(null);
        Assert.Equal(NativeOnboardingOutcome.Success, (await auth.SaveOnboardingProfileAsync(Mine with { TargetLanguage = "German" })).Outcome);
        Assert.Equal(3, (await auth.FinishOnboardingAsync(createStarter: true)).ContentStepsDone);
        using var check = fixture.Scope();
        Assert.Equal("German", check.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles.Single(row => row.Id == A).TargetLanguage);
    }

    [Fact]
    public async Task The_start_goes_on_after_it_has_set_the_account_up_and_its_words_are_still_missing()
    {
        using var fixture = new NativeSliceFixture(knowsTheStart: true);
        await NewAsync(fixture);
        await SetAsync(fixture, Mine);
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
