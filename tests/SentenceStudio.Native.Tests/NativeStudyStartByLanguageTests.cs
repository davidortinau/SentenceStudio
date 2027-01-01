using System.Globalization;
using System.Resources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The Study page of a language with nothing to study yet, and the languages its header's
/// switch can add (docs/settings-by-language.md, "Native heads: quiz and voice"). On the real
/// device database with two learners: what one of them has never counts for the other.
/// </summary>
public sealed class NativeStudyStartByLanguageTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string B = NativeSliceFixture.UserB;

    private static readonly ResourceManager Resources = new(
        "SentenceStudio.Resources.Strings.AppResources", typeof(LocalizationManager).Assembly);

    private static string English(string key) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo("en")) ?? throw new InvalidOperationException(key);

    private static string Korean(string key) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo("ko")) ?? throw new InvalidOperationException(key);

    [Fact]
    public async Task ALanguageWithNothingToStudy_GetsItsStartView_AndALanguageLeftEmptyDropsOutOfTheSwitch()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, db =>
        {
            db.LearningResources.Add(Resource("korean-a", A, "Korean"));
            // The other learner's German never counts for this one.
            db.LearningResources.Add(Resource("german-b", B, "German"));
            db.SkillProfiles.Add(new SkillProfile { Id = "skill-german-b", UserProfileId = B, Title = "German", Language = "German" });
            db.VocabularyWords.Add(Word("word-german-b", B, "German"));
        });
        fixture.Activate(A);

        var korean = await fixture.Dashboard.LoadAsync();
        Assert.False(korean.IsNewUser);
        Assert.Null(korean.StartLanguage);
        Assert.Equal("Nav_Study", NativeStudyStart.PageTitleKey(korean));
        Assert.Equal(new[] { "Korean" }, korean.StudyLanguages.ToArray());
        Assert.Equal(LearnerProfileOptions.TargetLanguages.Except(["Korean", "English"]).ToArray(), korean.AddableLanguages.ToArray());
        Assert.Contains("German", korean.AddableLanguages);
        Assert.True(korean.OffersLanguage("German"));
        Assert.False(korean.OffersLanguage("English"));

        await SwitchAsync(fixture, "German");
        var german = await fixture.Dashboard.LoadAsync();
        Assert.Equal(NativePhase.Empty, german.Phase);
        Assert.True(german.IsNewUser);
        Assert.Equal("German", german.StartLanguage);
        Assert.Equal("German", german.TargetLanguage);
        // The switch stays in reach: back to Korean, or on to another language.
        Assert.Equal(new[] { "Korean", "German" }, german.StudyLanguages.ToArray());
        Assert.DoesNotContain("German", german.AddableLanguages);
        Assert.NotEmpty(german.AddableLanguages);
        // The Study title, and text that names the language, in English and in Korean.
        Assert.Equal("Nav_Study", NativeStudyStart.PageTitleKey(german));
        Assert.Equal("Start studying German", NativeStudyStart.Title(german, English));
        Assert.Contains("German", NativeStudyStart.Description(german, English));
        var germanInKorean = Korean(LearnerProfileOptions.LanguageNameKey("German")!);
        Assert.Contains(germanInKorean, NativeStudyStart.Title(german, Korean));
        Assert.Contains(germanInKorean, NativeStudyStart.Description(german, Korean));
        Assert.DoesNotContain("{0}", NativeStudyStart.Description(german, Korean));
        // Nothing of the Korean board stays in the state.
        Assert.True(german.Cards.IsDefaultOrEmpty);
        Assert.Null(german.VocabSummary);

        await SwitchAsync(fixture, "Korean");
        var back = await fixture.Dashboard.LoadAsync();
        Assert.False(back.IsNewUser);
        Assert.Null(back.StartLanguage);
        // German was picked and left with nothing in it: it is no longer a study language.
        Assert.Equal(new[] { "Korean" }, back.StudyLanguages.ToArray());
        Assert.Contains("German", back.AddableLanguages);

        // The other learner, who has German content and studies Korean with none, sees their own.
        fixture.Activate(B);
        var other = await fixture.Dashboard.LoadAsync();
        Assert.Equal("Korean", other.StartLanguage);
        Assert.Equal(new[] { "Korean", "German" }, other.StudyLanguages.ToArray());
    }

    [Theory]
    [InlineData("resource", false)]
    [InlineData("skill", false)]
    [InlineData("word", false)]
    // The app's own smart lists are not something the learner has to study.
    [InlineData("smart list", true)]
    public async Task OneThingInTheLanguage_IsEnoughForTheBoard(string content, bool startView)
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, db =>
        {
            db.LearningResources.Add(Resource("korean-a", A, "Korean"));
            switch (content)
            {
                case "resource":
                    db.LearningResources.Add(Resource("german-a", A, "German"));
                    break;
                case "skill":
                    db.SkillProfiles.Add(new SkillProfile { Id = "skill-german-a", UserProfileId = A, Title = "German", Language = "German" });
                    break;
                case "word":
                    db.VocabularyWords.Add(Word("word-german-a", A, "German"));
                    break;
                default:
                    db.LearningResources.Add(new LearningResource
                    {
                        Id = "smart-german-a", UserProfileId = A, Title = "Daily Review", Language = "German",
                        MediaType = "Smart Vocabulary List", IsSmartResource = true, SmartResourceType = "DailyReview",
                    });
                    break;
            }
        });
        fixture.Activate(A);
        await SwitchAsync(fixture, "German");

        var german = await fixture.Dashboard.LoadAsync();

        Assert.Equal(startView, german.IsNewUser);
        Assert.Equal(startView ? "German" : null, german.StartLanguage);
        Assert.Equal("German", german.TargetLanguage);
    }

    [Fact]
    public async Task AfterTheStarterSetIsMade_TheBoardShows_WithAGermanBasicsSkill_AndTheKoreanSkillsUntouched()
    {
        using var fixture = new NativeSliceFixture(resourceAiEnabled: true);
        await SeedAsync(fixture, db =>
        {
            db.LearningResources.Add(Resource("korean-a", A, "Korean"));
            db.SkillProfiles.Add(new SkillProfile { Id = "skill-korean-a", UserProfileId = A, Title = "Korean Daily", Language = "Korean" });
            db.SkillProfiles.Add(new SkillProfile { Id = "skill-korean-b", UserProfileId = B, Title = "Korean B", Language = "Korean" });
        });
        fixture.Activate(A);
        await SwitchAsync(fixture, "German");
        Assert.Equal("German", (await fixture.Dashboard.LoadAsync()).StartLanguage);

        // The head's Quick Start: the starter resource, then the language's skill.
        var created = await fixture.Resources.CreateStarterAsync();
        Assert.Equal(NativeResourceMutationResult.Success, created.Result);
        Assert.Contains("learning German", fixture.ResourceAi.LastPrompt);
        Assert.True(await fixture.Dashboard.EnsureStarterSkillAsync());
        // Asked again, it makes no second one.
        Assert.True(await fixture.Dashboard.EnsureStarterSkillAsync());

        var german = await fixture.Dashboard.LoadAsync();
        Assert.False(german.IsNewUser);
        Assert.Null(german.StartLanguage);
        Assert.Equal("German", german.TargetLanguage);
        using var scope = fixture.Scope();
        var skills = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .SkillProfiles.AsNoTracking().OrderBy(skill => skill.Title).ToListAsync();
        Assert.Equal(
            [("German Basics", "German", A), ("Korean B", "Korean", B), ("Korean Daily", "Korean", A)],
            skills.Select(skill => (skill.Title, skill.Language, skill.UserProfileId!)));
    }

    [Fact]
    public async Task ALearnerWithNothingAtAll_KeepsTheWelcome_WithTheSwitchInReach()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, db => db.LearningResources.Add(Resource("korean-b", B, "Korean")));
        fixture.Activate(A);

        var welcome = await fixture.Dashboard.LoadAsync();

        Assert.True(welcome.IsNewUser);
        Assert.Null(welcome.StartLanguage);
        Assert.Equal("Dashboard_Welcome", NativeStudyStart.PageTitleKey(welcome));
        Assert.Equal(English("Dashboard_NewUserTitle"), NativeStudyStart.Title(welcome, English));
        Assert.Equal(Korean("Dashboard_NewUserDescription"), NativeStudyStart.Description(welcome, Korean));
        Assert.Equal("Korean", welcome.TargetLanguage);
        Assert.Equal(new[] { "Korean" }, welcome.StudyLanguages.ToArray());
        Assert.Contains("Spanish", welcome.AddableLanguages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheStartPage_StaysOnAReturnToStudy_UntilThereIsSomethingToStudy(bool inAnotherLanguage)
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, db => db.LearningResources.Add(Resource("korean-other", inAnotherLanguage ? A : B, "Korean")));
        fixture.Activate(A);
        if (inAnotherLanguage)
            await SwitchAsync(fixture, "German");
        var dashboard = fixture.Dashboard;
        var start = await dashboard.LoadAsync();
        Assert.True(start.IsNewUser);

        // Offline, and nothing new: no load, no sync and no other state.
        fixture.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        var synced = fixture.Sync.RequestedOwners.Count;
        var seen = new List<NativeDashboardState>();
        dashboard.StateChanged += seen.Add;
        Assert.Same(start, await dashboard.LeaveStartAsync());
        Assert.Empty(seen);

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(Resource("first", A, inAnotherLanguage ? "German" : "Korean"));
            await db.SaveChangesAsync();
        }
        Assert.False((await dashboard.LeaveStartAsync()).IsNewUser);
        // The start view and its buttons are gone before the plan is read.
        Assert.True(seen[0] is { Phase: NativePhase.Loading, IsNewUser: false });
        Assert.DoesNotContain(seen, state => state.Phase == NativePhase.PendingSync);
        Assert.Equal(synced, fixture.Sync.RequestedOwners.Count);
    }

    [Fact]
    public async Task WhatAnotherDeviceMadeInTheLanguage_ArrivesWithOneSync_BeforeTheStartViewIsShown()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, db => db.LearningResources.Add(Resource("korean-a", A, "Korean")));
        fixture.Activate(A);
        Assert.False((await fixture.Dashboard.LoadAsync()).IsNewUser);
        await SwitchAsync(fixture, "German");
        var before = fixture.Sync.RequestedOwners.Count;
        // The download brings the German resource the learner made on the web.
        fixture.Sync.DuringSynchronization = owner =>
        {
            using var scope = fixture.Scope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (owner == A && !db.LearningResources.Any(resource => resource.Id == "german-a"))
            {
                db.LearningResources.Add(Resource("german-a", A, "German"));
                db.SaveChanges();
            }
        };

        var german = await fixture.Dashboard.LoadAsync();

        Assert.False(german.IsNewUser);
        Assert.Null(german.StartLanguage);
        Assert.Equal(before + 1, fixture.Sync.RequestedOwners.Count);
        Assert.Equal(A, fixture.Sync.RequestedOwners[^1]);
    }

    [Fact]
    public async Task WithoutAConfirmedSync_TheStartViewShows_AndSaysTheDeviceIsNotInStep()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, db => db.LearningResources.Add(Resource("korean-a", A, "Korean")));
        fixture.Activate(A);
        Assert.False((await fixture.Dashboard.LoadAsync()).IsNewUser);
        await SwitchAsync(fixture, "German");
        fixture.Sync.Outcome = NativeSyncOutcome.Unconfirmed;

        var german = await fixture.Dashboard.LoadAsync();

        Assert.Equal("German", german.StartLanguage);
        Assert.True(german.HasPendingSync);
    }

    [Fact]
    public void TheSwitchAdds_TheLanguagesTheAppTeaches_WithoutTheStudiedAndTheNativeOnes()
    {
        Assert.Equal(LearnerProfileOptions.TargetLanguages.Except(["Korean", "Spanish", "English"]).ToArray(),
            NativeStudyBoard.AddableLanguages(["Korean", "spanish"], " english ").ToArray());
        Assert.Equal(LearnerProfileOptions.TargetLanguages.Except(["Korean"]).ToArray(),
            NativeStudyBoard.AddableLanguages(["Korean"], null).ToArray());
        Assert.Empty(NativeStudyBoard.AddableLanguages(LearnerProfileOptions.TargetLanguages, "English"));
        Assert.Equal("Add a language", English(NativeStudyStart.AddLanguageKey));
        Assert.False(string.IsNullOrWhiteSpace(Korean(NativeStudyStart.AddLanguageKey)));
    }

    private static async Task SeedAsync(NativeSliceFixture fixture, Action<ApplicationDbContext> content)
    {
        await fixture.SeedProfileAsync(A);
        await fixture.SeedProfileAsync(B);
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        content(db);
        await db.SaveChangesAsync();
    }

    private static LearningResource Resource(string id, string owner, string language) => new()
    {
        Id = id, UserProfileId = owner, Title = id, Language = language, MediaType = "Vocabulary List",
    };

    private static VocabularyWord Word(string id, string owner, string language) => new()
    {
        Id = id, UserProfileId = owner, Language = language, TargetLanguageTerm = id, NativeLanguageTerm = id,
    };

    // The Study header's switch on a head: the profile save with the language as the target.
    private static async Task SwitchAsync(NativeSliceFixture fixture, string language)
    {
        using var profile = new ProfileCoordinator(
            fixture.Provider.GetRequiredService<UserProfileRepository>(), fixture.UserScope,
            NullLogger<ProfileCoordinator>.Instance, fixture.StudySettings, new AcceptingRemote());
        Assert.True(await profile.OpenAsync(A));
        Assert.True(profile.SetTargetLanguage(language));
        Assert.True(await profile.SaveAsync());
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
}
