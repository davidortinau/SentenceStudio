using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Native;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Tests;

public sealed class NativeDashboardProjectionTests
{
    [Fact]
    public async Task ModeDefaultsToTodayAndPersistsSeparatelyForEachOwner()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.Preferences.Set("DashboardMode", "ChooseOwn");
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        Assert.Equal(NativeDashboardMode.TodaysPlan, (await dashboard.LoadAsync()).Mode);
        Assert.Equal(NativeDashboardMode.ChooseOwn,
            dashboard.SetMode(NativeDashboardMode.ChooseOwn).Mode);
        Assert.Equal("ChooseOwn", fixture.Preferences.Get(
            "DashboardMode:" + NativeSliceFixture.UserA, string.Empty));

        fixture.Restart();
        fixture.Activate(NativeSliceFixture.UserA);
        Assert.Equal(NativeDashboardMode.ChooseOwn,
            (await fixture.Dashboard.LoadAsync()).Mode);
        fixture.Activate(NativeSliceFixture.UserB);
        Assert.Equal(NativeDashboardMode.TodaysPlan,
            (await fixture.Dashboard.LoadAsync()).Mode);
    }

    [Fact]
    public async Task ChooseOwnInitialLoadDoesNotCreateTodaysPlanUntilTodayIsSelected()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);

        var state = await dashboard.LoadAsync();
        Assert.Equal(NativeDashboardMode.ChooseOwn, state.Mode);
        Assert.NotNull(state.ChooseOwn);
        await dashboard.RegenerateAsync();
        using (var scope = fixture.Scope())
            Assert.Empty(await scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>()
                .DailyPlans.ToListAsync());

        dashboard.SetMode(NativeDashboardMode.TodaysPlan);
        var today = await dashboard.LoadAsync();
        Assert.Equal(NativeDashboardMode.TodaysPlan, today.Mode);
        using var verify = fixture.Scope();
        Assert.Single(await verify.ServiceProvider
            .GetRequiredService<ApplicationDbContext>()
            .DailyPlans.ToListAsync());
    }

    [Fact]
    public async Task ChooseOwnLoadsOwnedResourcesAndSkillsReconcilesStaleSelectionsAfterRestart()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SkillProfiles.AddRange(
                new SkillProfile {
                    Id = "skill-a", UserProfileId = NativeSliceFixture.UserA,
                    Title = "Words", Language = "Korean"
                },
                new SkillProfile {
                    Id = "skill-archived", UserProfileId = NativeSliceFixture.UserA,
                    Title = "Archived", Language = "Korean", IsArchived = true
                },
                new SkillProfile {
                    Id = "skill-b", UserProfileId = NativeSliceFixture.UserB,
                    Title = "Foreign", Language = "Korean"
                });
            await db.SaveChangesAsync();
        }
        fixture.Preferences.Set(ChooseOwnSelectionPreferences.LegacyResourceIdsKey,
            fixture.ResourceId(NativeSliceFixture.UserB));
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);
        var loaded = await dashboard.LoadChooseOwnAsync();
        var own = loaded.ChooseOwn;
        Assert.NotNull(own);
        Assert.Equal(fixture.ResourceId(NativeSliceFixture.UserA),
            Assert.Single(own.Resources).Id);
        Assert.Equal("skill-a", Assert.Single(own.Skills).Id);
        Assert.Empty(own.SelectedResourceIds);
        Assert.Null(own.SelectedSkillId);
        Assert.Equal(16, NativeDashboardPresenter.ChooseOwnActivities.Length);
        Assert.Equal("conversation", NativeDashboardPresenter.ChooseOwnActivities[0].Route);

        var selected = dashboard.SelectChooseOwn(
            [fixture.ResourceId(NativeSliceFixture.UserA)], "skill-a");
        Assert.Equal("skill-a", selected.ChooseOwn!.SelectedSkillId);
        Assert.Single(selected.ChooseOwn.SelectedResourceIds);
        Assert.True(dashboard.SetChooseOwnExpanded(true).ChooseOwn!.ShowAllActivities);
        fixture.Restart();
        fixture.Activate(NativeSliceFixture.UserA);
        var restored = await fixture.Dashboard.LoadAsync();
        Assert.Equal(NativeDashboardMode.ChooseOwn, restored.Mode);
        Assert.Equal(fixture.ResourceId(NativeSliceFixture.UserA),
            Assert.Single(restored.ChooseOwn!.SelectedResourceIds));
        Assert.Equal("skill-a", restored.ChooseOwn.SelectedSkillId);

        fixture.Activate(NativeSliceFixture.UserB);
        Assert.Null(dashboard.State.ChooseOwn);
        var other = fixture.Dashboard;
        other.SetMode(NativeDashboardMode.ChooseOwn);
        var foreign = await other.LoadChooseOwnAsync();
        Assert.Equal(fixture.ResourceId(NativeSliceFixture.UserB),
            Assert.Single(foreign.ChooseOwn!.Resources).Id);
        Assert.Empty(foreign.ChooseOwn.SelectedResourceIds);
        Assert.Equal("NativeDashboard_SelectionUnavailable",
            other.SelectChooseOwn([fixture.ResourceId(NativeSliceFixture.UserA)],
                "skill-a").ChooseOwn!.ErrorKey);
        Assert.Empty(other.State.ChooseOwn!.SelectedResourceIds);
    }

    [Fact]
    public async Task StudyThis_WithNothingOffered_KeepsTheChoiceAndFocus_AndOtherwiseChoosesTheOffered()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(new LearningResource
            {
                Id = "second-owned-resource",
                UserProfileId = NativeSliceFixture.UserA,
                Title = "Second owned resource",
                Language = "Korean",
                MediaType = "Text"
            });
            await db.SaveChangesAsync();
        }
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);
        await dashboard.LoadChooseOwnAsync();
        dashboard.SelectChooseOwn(["second-owned-resource"], null);
        dashboard.SetMode(NativeDashboardMode.TodaysPlan);

        // Another learner's resource (as another language's would be) and one gone: none offered.
        var refused = await dashboard.StudyThisAsync(
            [fixture.ResourceId(NativeSliceFixture.UserB), "missing"]);

        Assert.Equal(NativeStudyThisOutcome.NotOffered, refused);
        Assert.Equal(NativeDashboardMode.TodaysPlan, dashboard.State.Mode);
        Assert.Equal(["second-owned-resource"],
            ChooseOwnSelectionPreferences.Load(fixture.Preferences, NativeSliceFixture.UserA).ResourceIds);

        var chosen = await dashboard.StudyThisAsync(
            [fixture.ResourceId(NativeSliceFixture.UserB), fixture.ResourceId(NativeSliceFixture.UserA)]);

        Assert.Equal(NativeStudyThisOutcome.Chosen, chosen);
        Assert.Equal(NativeDashboardMode.ChooseOwn, dashboard.State.Mode);
        Assert.Equal(fixture.ResourceId(NativeSliceFixture.UserA),
            Assert.Single(dashboard.State.ChooseOwn!.SelectedResourceIds));
    }

    [Fact]
    public async Task ChooseOwnQuizLaunchRevalidatesOwnerAndNeverGeneratesPlan()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);
        await dashboard.LoadChooseOwnAsync();

        var selected = dashboard.SelectChooseOwn(
            [fixture.ResourceId(NativeSliceFixture.UserA)], null);
        Assert.Null(selected.ChooseOwn!.ErrorKey);
        var launch = await dashboard.SelectChooseOwnQuizAsync();
        Assert.NotNull(launch);
        Assert.Equal(NativeSliceFixture.UserA, launch.UserId);
        Assert.Equal(string.Empty, launch.PlanItemId);
        Assert.Equal(fixture.ResourceId(NativeSliceFixture.UserA),
            Assert.Single(launch.ResourceIds));
        using (var scope = fixture.Scope())
            Assert.Empty(await scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>()
                .DailyPlans.ToListAsync());

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LearningResources.Add(new LearningResource
            {
                Id = "second-owned-resource",
                UserProfileId = NativeSliceFixture.UserA,
                Title = "Second owned resource",
                Language = "Korean",
                MediaType = "Text"
            });
            await db.SaveChangesAsync();
        }
        await dashboard.LoadChooseOwnAsync();
        dashboard.SelectChooseOwn(
            [fixture.ResourceId(NativeSliceFixture.UserA),
             "second-owned-resource"], null);
        var multiple = await dashboard.SelectChooseOwnQuizAsync();
        Assert.NotNull(multiple);
        Assert.Equal(2, multiple.ResourceIds.Length);
        Assert.Contains("second-owned-resource", multiple.ResourceIds);
        using (var scope = fixture.Scope())
            Assert.Empty(await scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>()
                .DailyPlans.ToListAsync());

        dashboard.SelectChooseOwn(
            [fixture.ResourceId(NativeSliceFixture.UserB)], null);
        Assert.Null(await dashboard.SelectChooseOwnQuizAsync());
        fixture.Activate(NativeSliceFixture.UserB);
        Assert.Null(await dashboard.SelectChooseOwnQuizAsync());
    }

    [Fact]
    public async Task NewOwnerWithoutResourcesWaitsForSyncBeforeShowingGettingStarted()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        fixture.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        var dashboard = fixture.Dashboard;
        var pending = await dashboard.LoadAsync();
        Assert.Equal(NativePhase.PendingSync, pending.Phase);
        Assert.False(pending.IsNewUser);
        fixture.Sync.Outcome = NativeSyncOutcome.Confirmed;
        var welcome = await dashboard.RefreshAsync();
        Assert.Equal(NativePhase.Empty, welcome.Phase);
        Assert.True(welcome.IsNewUser);
        Assert.False(welcome.HasPendingSync);
        Assert.Empty(welcome.Cards.IsDefault ? [] : welcome.Cards);
        using var scope = fixture.Scope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlans.ToListAsync());
    }

    [Fact]
    public async Task ChooseOwnWithoutPlanClearsPendingSyncAfterSignInLoad()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        fixture.Sync.Outcome = NativeSyncOutcome.Confirmed;
        var dashboard = fixture.Dashboard;
        dashboard.SetMode(NativeDashboardMode.ChooseOwn);

        var state = await dashboard.LoadAfterSignInAsync();

        Assert.Equal(NativeDashboardMode.ChooseOwn, state.Mode);
        Assert.Contains(state.Phase, new[] { NativePhase.Ready, NativePhase.Empty });
        Assert.False(state.HasPendingSync);
        using var scope = fixture.Scope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .DailyPlans.ToListAsync());
    }

    [Theory]
    [InlineData(NativePhase.Ready, true, true)]
    [InlineData(NativePhase.Empty, true, true)]
    [InlineData(NativePhase.PendingSync, true, false)]
    [InlineData(NativePhase.Blocked, true, false)]
    [InlineData(NativePhase.Ready, false, false)]
    public void SignInLoadSynchronizesOnlyLoadedDashboardsStillPending(
        NativePhase phase, bool pending, bool expected) =>
        Assert.Equal(expected, NativeDashboardPresenter.NeedsSyncConfirmation(
            new NativeDashboardState(phase, HasPendingSync: pending)));

    [Fact]
    public async Task NumberInsightsAreScopedAndShownOnlyForSupportedTargetLanguage()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.NumberMasteryProgresses.AddRange(
                new NumberMasteryProgress {
                    UserProfileId = NativeSliceFixture.UserA, LanguageCode = "ko",
                    ContextCode = "time", CorrectCount = 3, TotalCount = 5,
                    DueDate = DateTime.UtcNow.AddMinutes(-5)
                },
                new NumberMasteryProgress {
                    UserProfileId = NativeSliceFixture.UserA, LanguageCode = "ko",
                    ContextCode = "time", CorrectCount = 1, TotalCount = 5,
                    DueDate = DateTime.UtcNow.AddDays(1)
                },
                new NumberMasteryProgress {
                    UserProfileId = NativeSliceFixture.UserB, LanguageCode = "ko",
                    ContextCode = "time", CorrectCount = 9, TotalCount = 10,
                    DueDate = DateTime.UtcNow.AddDays(-2)
                });
            await db.SaveChangesAsync();
        }
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        var owned = await dashboard.LoadAsync();
        var number = Assert.Single(owned.NumberContexts);
        Assert.Equal("time", number.ContextCode);
        Assert.Equal(4, number.CorrectCount);
        Assert.Equal(10, number.TotalCount);
        Assert.Equal(1, number.DueCount);
        Assert.Equal(40, number.MasteryPercentage);

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.UserProfiles.SingleAsync(user =>
                user.Id == NativeSliceFixture.UserA)).TargetLanguage = "Spanish";
            await db.SaveChangesAsync();
        }
        var spanish = await dashboard.LoadAsync();
        Assert.Empty(spanish.NumberContexts);
        Assert.False(spanish.NumbersApplicable);
    }

    [Fact]
    public async Task NumbersSectionIsApplicableOnlyForKoreanLearners()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var korean = await fixture.Dashboard.LoadAsync();
        Assert.True(korean.NumbersApplicable);
        Assert.Empty(korean.NumberContexts);
    }

    [Fact]
    public async Task VocabularyStatisticsSurviveAPlanGenerationFailure()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        using var scope = fixture.Scope();
        var services = scope.ServiceProvider;
        var dashboard = new NativeDashboardPresenter(
            services.GetRequiredService<NativePlanLeaseFactory>(),
            services.GetRequiredService<DeviceUserScopeProvider>(),
            services.GetRequiredService<IPreferencesService>(),
            services.GetRequiredService<INativeSyncReadiness>(),
            new FailingPlanCreation(),
            services.GetRequiredService<IActivitySessionService>(),
            services.GetRequiredService<NativePendingWrites>(),
            services.GetRequiredService<VocabularyProgressRepository>(),
            services.GetRequiredService<LearningResourceRepository>(),
            services.GetRequiredService<SkillProfileRepository>(),
            services.GetRequiredService<INativeStudyQueries>(),
            services.GetRequiredService<ILogger<NativeDashboardPresenter>>());

        var state = await dashboard.LoadAsync();

        Assert.Equal(NativePhase.Error, state.Phase);
        Assert.Equal(NativeText.PlanGenerationError, state.ErrorKey);
        Assert.NotNull(state.VocabSummary);
        Assert.Null(state.VocabErrorKey);
        // The loaded statistics stay; the plan error does not replace them.
        Assert.Null(NativeDashboardPresenter.VocabularySectionErrorKey(state));
        Assert.True(state.NumbersApplicable);
    }

    private sealed class FailingPlanCreation : INativePlanCreation
    {
        public Task<NativePlanCreateResult> CreateIfAbsentAsync(
            string userId, DateOnly localDate, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No feasible plan.");
    }

    [Fact]
    public void InsightCategoriesUseOriginalThreeTierMasteryRules()
    {
        var narrative = new PlanNarrativeDto {
            Story = "Focus", FocusAreas = [], Resources = [],
            VocabInsight = new VocabInsightDto {
                TotalDue = 3, ReviewCount = 2, NewCount = 1, AverageMastery = .5f,
                SampleStrugglingWords = [],
                StrugglingCategories =
                [
                    new TagInsightDto { Tag = "new", WordCount = 1,
                        AverageAccuracy = 0, TotalAttempts = 0 },
                    new TagInsightDto { Tag = "struggling", WordCount = 1,
                        AverageAccuracy = .59f, TotalAttempts = 4 },
                    new TagInsightDto { Tag = "doing-well", WordCount = 1,
                        AverageAccuracy = .6f, TotalAttempts = 2 }
                ]
            }
        };
        var state = new NativeDashboardState(NativePhase.Ready, Narrative: narrative);
        Assert.Equal("struggling", Assert.Single(state.StrugglingCategories).Tag);
        Assert.Equal("new", Assert.Single(state.NewCategories).Tag);
        Assert.Equal("doing-well", Assert.Single(state.DoingWellCategories).Tag);
    }

    [Fact]
    public async Task RefusedPlanCard_QuizRefusedAfterSelectionReloadsThePlanWithANoticeNamingTheCard()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SkillProfiles.Add(new SkillProfile
            {
                Id = "skill-a", UserProfileId = NativeSliceFixture.UserA,
                Title = "Current skill", Language = "Korean"
            });
            await db.SaveChangesAsync();
        }
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, "skill-a", 6, 1),
            (nameof(PlanActivityType.Writing),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 2));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var card = (await dashboard.GenerateAsync()).Cards[0];
        Assert.Equal(PlanActivityType.VocabularyReview, card.Activity);

        // The skill is archived after the plan was made: selection still hands out a launch,
        // and the quiz presenter is the one that refuses it.
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.SkillProfiles.SingleAsync(skill => skill.Id == "skill-a")).IsArchived = true;
            await db.SaveChangesAsync();
        }
        Assert.NotNull(await dashboard.SelectAssignedQuizAsync(card.Id));
        var closed = false;

        // The production open path: the quiz page opens, the real quiz presenter refuses it.
        var result = await dashboard.OpenQuizCardAsync(
            card, launch => fixture.Quiz.OpenAsync(launch), () => closed = true);

        Assert.True(closed);
        Assert.Null(result.Opened);
        var state = Assert.IsType<NativeDashboardState>(result.Recovered);
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Null(state.ErrorKey);
        Assert.Equal(2, state.Cards.Length);
        Assert.Equal(card.Id, state.RefusedCard?.Id);
        Assert.Equal(card.Id, dashboard.State.RefusedCard?.Id);

        // The next load is a fresh plan: the notice does not outlive the reload that follows it.
        Assert.Null((await dashboard.LoadAsync()).RefusedCard);
    }

    [Fact]
    public async Task RefusedPlanCard_AQuizThatOpensIsNotRecovered()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var card = (await dashboard.GenerateAsync()).Cards[0];
        var closed = false;

        var result = await dashboard.OpenQuizCardAsync(
            card, launch => fixture.Quiz.OpenAsync(launch), () => closed = true);

        Assert.False(closed);
        Assert.Null(result.Recovered);
        Assert.NotEqual(NativePhase.Blocked, Assert.IsType<NativeQuizState>(result.Opened).Phase);
    }

    // A valid card whose quiz has no word to ask is not a refusal: the quiz page stays open on
    // its own empty message, with no notice and no reload of the plan.
    [Fact]
    public async Task RefusedPlanCard_AValidEmptyQuizStaysOpenOnItsEmptyMessage()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 0);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Writing),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 2));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        var card = plan.Cards[0];
        Assert.Equal(PlanActivityType.VocabularyReview, card.Activity);
        var closed = false;

        var result = await dashboard.OpenQuizCardAsync(
            card, launch => fixture.Quiz.OpenAsync(launch), () => closed = true);

        Assert.False(closed);
        Assert.Null(result.Recovered);
        var opened = Assert.IsType<NativeQuizState>(result.Opened);
        Assert.Equal(NativePhase.Empty, opened.Phase);
        Assert.Equal(NativeText.QuizEmpty, opened.ErrorKey);
        Assert.Null(dashboard.State.RefusedCard);
        Assert.Equal(plan.Cards.Length, dashboard.State.Cards.Length);
    }

    // The active profile changes while the card opens: the quiz presenter refuses it for the
    // new owner, and the dashboard shows the profile error, never the previous owner's cards.
    [Fact]
    public async Task RefusedPlanCard_OpenedWhileTheOwnerChangesKeepsTheActiveProfileErrorWithoutCards()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Writing),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 2));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var card = (await dashboard.GenerateAsync()).Cards[0];
        var closed = false;
        NativeQuizState? quizState = null;

        var result = await dashboard.OpenQuizCardAsync(card, async launch =>
        {
            fixture.Activate(NativeSliceFixture.UserB);
            return quizState = await fixture.Quiz.OpenAsync(launch);
        }, () => closed = true);

        Assert.Equal(NativePhase.Blocked, quizState?.Phase);
        Assert.True(closed);
        Assert.Null(result.Opened);
        var state = Assert.IsType<NativeDashboardState>(result.Recovered);
        Assert.Equal(NativePhase.Error, state.Phase);
        Assert.Equal(NativeText.QuizUnavailable, state.ErrorKey);
        Assert.True(state.Cards.IsDefaultOrEmpty);
        Assert.Null(state.RefusedCard);
        Assert.True(dashboard.State.Cards.IsDefaultOrEmpty);
    }

    [Fact]
    public async Task RefusedPlanCard_ActivityPageOpenedFromTheCardRecoversWhenItsTimerRefuses()
    {
        using var fixture = new NativeSliceFixture(productionAdapters: true);
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Writing),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 2));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var card = (await dashboard.GenerateAsync()).Cards[1];
        var launcher = fixture.Provider.GetRequiredService<NativeActivityLaunchService>();
        var launched = await dashboard.LaunchActivityCardAsync(card, launcher);
        Assert.Null(launched.Recovered);
        var launch = Assert.IsType<NativeActivityLaunch>(launched.Launch);
        var released = false;

        // The production open path with an activity page's own scope and its real Writing
        // presenter and timer: a card the timer accepts opens and is not recovered.
        using (var scope = fixture.Scope())
        {
            using var writing = ActivatorUtilities.CreateInstance<NativeWritingPresenter>(
                scope.ServiceProvider, new UnusedWritingAi());
            Assert.Null(await dashboard.OpenActivityCardPageAsync(
                card, launched.LaunchOwner, token => writing.OpenAsync(launch, token),
                scope.ServiceProvider.GetRequiredService<NativeActivityLaunchOutcome>(),
                () => true, () => released = true));
            Assert.False(released);
            Assert.NotEqual(NativePhase.Blocked, writing.State.Phase);
        }

        // The card's plan row changed after the launch was made, so the page's timer refuses it.
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.DailyPlanCompletions.SingleAsync(row =>
                row.UserProfileId == NativeSliceFixture.UserA && row.PlanItemId == card.Id))
                .ActivityType = nameof(PlanActivityType.Reading);
            await db.SaveChangesAsync();
        }
        using var refusing = fixture.Scope();
        using var refused = ActivatorUtilities.CreateInstance<NativeWritingPresenter>(
            refusing.ServiceProvider, new UnusedWritingAi());

        var state = await dashboard.OpenActivityCardPageAsync(
            card, launched.LaunchOwner, token => refused.OpenAsync(launch, token),
            refusing.ServiceProvider.GetRequiredService<NativeActivityLaunchOutcome>(),
            () => true, () => released = true);

        Assert.Equal(NativePhase.Blocked, refused.State.Phase);
        Assert.True(released);
        Assert.NotNull(state);
        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Null(state.ErrorKey);
        Assert.Equal(card.Id, state.RefusedCard?.Id);
        Assert.Equal(card.Id, dashboard.State.RefusedCard?.Id);
        Assert.Equal(2, state.Cards.Length);
    }

    /// <summary>Opening Writing never grades or translates; a call here is a test fault.</summary>
    private sealed class UnusedWritingAi : INativeWritingAi
    {
        public Task<GradeResponse?> GradeAsync(string owner, string sentence,
            string targetLanguage, string nativeLanguage, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Writing was graded while opening.");

        public Task<string?> TranslateAsync(string owner, string text, string nativeLanguage, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Writing translated while opening.");
    }

    [Fact]
    public async Task RefusedPlanCard_AfterAnOwnerChangeKeepsTheActiveProfileError()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1));
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        fixture.Activate(NativeSliceFixture.UserB);

        var state = await dashboard.ReloadAfterRefusedCardAsync(
            plan.Cards[0], NativeSliceFixture.UserA, NativeText.QuizUnavailable);

        Assert.Equal(NativePhase.Error, state.Phase);
        Assert.Equal(NativeText.QuizUnavailable, state.ErrorKey);
        Assert.Null(state.RefusedCard);
    }

    [Fact]
    public async Task Regenerate_SaysWhetherThePlanIsTheSameOrChanged()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1));
        var loaded = await fixture.Dashboard.GenerateAsync();
        Assert.Null(loaded.PlanNotice);

        var same = await fixture.Dashboard.RegenerateAsync();
        Assert.Equal(loaded.Cards.Select(card => card.Id), same.Cards.Select(card => card.Id));
        Assert.Equal(NativeMessage.Info(NativeText.PlanRegeneratedSame), same.PlanNotice);

        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Reading),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 8, 2));
        var changed = await fixture.Dashboard.RegenerateAsync();
        Assert.Equal(2, changed.Cards.Length);
        Assert.Equal(NativeMessage.Success(NativeText.PlanRegeneratedChanged), changed.PlanNotice);

        // Leaving the notice alone on a later read of the state keeps it the same showing.
        Assert.Null((await fixture.Dashboard.RefreshAsync()).PlanNotice);
    }

    [Fact]
    public async Task Regenerate_SaysChangedWhenOnlyThePlannedMinutesChange()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1));
        var loaded = await fixture.Dashboard.GenerateAsync();

        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 9, 1));
        var changed = await fixture.Dashboard.RegenerateAsync();
        Assert.Equal(loaded.Cards.Select(card => card.Id), changed.Cards.Select(card => card.Id));
        Assert.Equal(9, Assert.Single(changed.Cards).EstimatedMinutes);
        Assert.Equal(NativeMessage.Success(NativeText.PlanRegeneratedChanged), changed.PlanNotice);
    }

    [Fact]
    public async Task PlanCardsAndProgress_UseOwnedResourceDataAndPersistedMinutes()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        // Vocabulary Review is vocabulary-driven: the plan builder gives it no resource.
        fixture.SetPlanActivities(NativeSliceFixture.UserA,
            (nameof(PlanActivityType.VocabularyReview), null, null, 6, 1),
            (nameof(PlanActivityType.Listening),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 2),
            (nameof(PlanActivityType.Writing),
                fixture.ResourceId(NativeSliceFixture.UserA), null, 10, 3));

        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var dashboard = fixture.Dashboard;
        var plan = await dashboard.GenerateAsync();
        Assert.Equal(NativePhase.Ready, plan.Phase);
        Assert.Equal(3, plan.TotalCount);
        Assert.Equal(26, plan.EstimatedTotalMinutes);
        Assert.Equal(0, plan.CompletedCount);
        Assert.Equal(0, plan.MinutesSpent);
        Assert.Equal(0, plan.CompletionPercentage);
        Assert.Equal(4, plan.VocabSummary!.New);
        Assert.Equal(0, plan.VocabSummary.Learning);
        Assert.Equal(
            ["Activity_VocabularyReview", "Activity_Listening", "Activity_Writing"],
            plan.Cards.Select(card => card.TitleKey));
        Assert.Null(plan.Cards[0].ResourceTitle);
        Assert.All(plan.Cards.Skip(1),
            card => Assert.Equal("Synthetic vocabulary", card.ResourceTitle));
        var activeLaunch = await dashboard.SelectAssignedQuizAsync(plan.Cards[0].Id);
        Assert.NotNull(activeLaunch);
        Assert.False(activeLaunch.IsRepractice);
        Assert.Null(await dashboard.SelectAssignedQuizAsync(plan.Cards[1].Id));

        using (var lease = fixture.PlanLease(NativeSliceFixture.UserA))
            Assert.NotNull(await lease.Service.MarkCompleteAsync(
                plan.PlanDate!.Value, plan.Cards[0].Id, 6));

        var updated = await dashboard.LoadAsync();
        Assert.Equal(1, updated.CompletedCount);
        Assert.Equal(3, updated.TotalCount);
        Assert.Equal(6, updated.MinutesSpent);
        Assert.Equal(26, updated.EstimatedTotalMinutes);
        Assert.Equal(100d / 3, updated.CompletionPercentage, 3);
        Assert.True(updated.Cards[0].IsCompleted);
        var replay = await dashboard.SelectAssignedQuizAsync(updated.Cards[0].Id);
        Assert.NotNull(replay);
        Assert.True(replay.IsRepractice);
        int completedMinutes;
        DateTime? completedAt;
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var completed = await db.DailyPlanCompletions.AsNoTracking()
                .SingleAsync(row => row.UserProfileId == NativeSliceFixture.UserA
                    && row.PlanItemId == replay.PlanItemId);
            completedMinutes = completed.MinutesSpent;
            completedAt = completed.CompletedAt;
        }
        using (var quiz = fixture.Quiz)
        {
            Assert.NotEqual(NativePhase.Blocked,
                (await quiz.OpenAsync(replay)).Phase);
            Assert.Equal(NativeDestination.TodaysPlan,
                (await quiz.BackAsync()).Destination);
        }
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var after = await db.DailyPlanCompletions.AsNoTracking()
                .SingleAsync(row => row.UserProfileId == NativeSliceFixture.UserA
                    && row.PlanItemId == replay.PlanItemId);
            Assert.Equal(completedMinutes, after.MinutesSpent);
            Assert.Equal(completedAt, after.CompletedAt);
        }

        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var foreign = await db.DailyPlanCompletions.SingleAsync(item =>
                item.UserProfileId == NativeSliceFixture.UserA
                && item.PlanItemId == plan.Cards[1].Id);
            foreign.ResourceId = fixture.ResourceId(NativeSliceFixture.UserB);
            await db.SaveChangesAsync();
        }

        var scoped = await dashboard.LoadAsync();
        Assert.Null(scoped.Cards[1].ResourceTitle);
        Assert.Equal("Synthetic vocabulary", scoped.Cards[2].ResourceTitle);

        fixture.LoseOwner();
        Assert.Equal(NativePhase.Blocked, (await dashboard.LoadAsync()).Phase);
        Assert.Empty(dashboard.State.Cards.IsDefault ? [] : dashboard.State.Cards);
        Assert.Null(dashboard.State.VocabSummary);
    }

    [Fact]
    public async Task AutoGeneratedPlanVocabularySummary_UsesExplicitOwnerForCountsAndAccuracy()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        await fixture.SeedAsync(NativeSliceFixture.UserB);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyProgresses.AddRange(
                new VocabularyProgress
                {
                    Id = "dashboard-vocab-owner-a",
                    UserId = NativeSliceFixture.UserA,
                    VocabularyWordId = fixture.WordId(NativeSliceFixture.UserA, 0),
                    TotalAttempts = 4,
                    CorrectAttempts = 3,
                    LastPracticedAt = DateTime.UtcNow.AddDays(-1),
                    NextReviewDate = DateTime.UtcNow.AddDays(1),
                },
                new VocabularyProgress
                {
                    Id = "dashboard-vocab-owner-b",
                    UserId = NativeSliceFixture.UserB,
                    VocabularyWordId = fixture.WordId(NativeSliceFixture.UserB, 0),
                    TotalAttempts = 4,
                    CorrectAttempts = 4,
                    LastPracticedAt = DateTime.UtcNow.AddDays(-1),
                });
            await db.SaveChangesAsync();
        }

        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var generated = await fixture.Dashboard.LoadAsync();
        Assert.Equal(NativePhase.Ready, generated.Phase);
        Assert.Single(generated.Cards);
        Assert.NotNull(generated.VocabSummary);
        Assert.Equal(3, generated.VocabSummary.New);
        Assert.Equal(1, generated.VocabSummary.Learning);
        Assert.Equal(0, generated.VocabSummary.Known);
        Assert.Equal(0.75, generated.VocabSummary.SuccessRate7d, 2);

        fixture.LoseOwner();
        Assert.Equal(NativePhase.Blocked, (await fixture.Dashboard.LoadAsync()).Phase);
        Assert.Null(fixture.Dashboard.State.VocabSummary);
    }
}
