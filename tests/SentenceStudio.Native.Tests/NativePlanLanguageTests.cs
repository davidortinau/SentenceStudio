using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests;

// One plan per learner, day and target language (Captain 2026-12-15): switching language keeps
// each language's plan and its progress for the day.
public sealed class NativePlanLanguageTests
{
    private const string A = NativeSliceFixture.UserA;
    private const string B = NativeSliceFixture.UserB;

    private static async Task SetTargetAsync(NativeSliceFixture fixture, string owner, string language)
    {
        using var scope = fixture.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.SingleAsync(row => row.Id == owner);
        profile.TargetLanguage = language;
        await db.SaveChangesAsync();
    }

    private static async Task<TodaysPlanDto?> TodayAsync(NativeSliceFixture fixture)
    {
        using var scope = fixture.Scope();
        return await scope.ServiceProvider.GetRequiredService<IPlanService>().GetTodayAsync();
    }

    [Fact]
    public async Task EachLanguageKeepsItsOwnPlanAndProgressForTheDay()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        await fixture.SeedAsync(B);
        var korean = await fixture.GenerateQuizPlanAsync(A);
        using (var scope = fixture.Scope())
            Assert.True(await scope.ServiceProvider.GetRequiredService<IPlanService>()
                .UpdateProgressAsync((await TodayAsync(fixture))!.GeneratedForDate, korean, 4));

        // German: no plan yet today; a new one is made, with its own item IDs.
        await SetTargetAsync(fixture, A, "German");
        Assert.Null(await TodayAsync(fixture));
        var german = await fixture.GenerateQuizPlanAsync(A);
        Assert.NotEqual(korean, german);
        Assert.Equal(0, Assert.Single((await TodayAsync(fixture))!.Items, item => item.Id == german).MinutesSpent);

        // Back to Korean: the Korean plan and its minutes are as they were.
        await SetTargetAsync(fixture, A, "Korean");
        var back = await TodayAsync(fixture);
        Assert.Equal(4, Assert.Single(back!.Items, item => item.Id == korean).MinutesSpent);

        using var check = fixture.Scope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(["German", "Korean"], await db.DailyPlans.Where(plan => plan.UserProfileId == A)
            .Select(plan => plan.Language!).OrderBy(language => language).ToArrayAsync());
        Assert.False(await db.DailyPlanCompletions.AnyAsync(row => row.UserProfileId == A
            && !row.PlanItemId.StartsWith("adhoc-") && row.Language == null));
        // The plan an item belongs to is found through the item, in either language.
        var date = back.GeneratedForDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        Assert.Equal("German", (await db.PlanOfItem(A, date, german).SingleAsync()).Language);
        Assert.Equal("Korean", (await db.PlanOfItem(A, date, korean).SingleAsync()).Language);
        // Another learner's plans are untouched.
        Assert.False(await db.DailyPlans.AnyAsync(plan => plan.UserProfileId == B));
    }

    [Fact]
    public async Task RegeneratingOneLanguagesPlanLeavesTheOtherAlone()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        var korean = await fixture.GenerateQuizPlanAsync(A);
        await SetTargetAsync(fixture, A, "German");
        await fixture.GenerateQuizPlanAsync(A);

        using (var scope = fixture.Scope())
            await scope.ServiceProvider.GetRequiredService<IPlanService>().ResetTodayAsync();

        Assert.Null(await TodayAsync(fixture));
        await SetTargetAsync(fixture, A, "Korean");
        Assert.Contains((await TodayAsync(fixture))!.Items, item => item.Id == korean);
    }

    [Fact]
    public async Task ADifferenceInLetterCaseKeepsTheSamePlan()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(A);
        var korean = await fixture.GenerateQuizPlanAsync(A);

        await SetTargetAsync(fixture, A, " korean ");

        Assert.Contains((await TodayAsync(fixture))!.Items, item => item.Id == korean);
        Assert.Equal("Korean", PlanLanguageRules.Normalize("KOREAN"));
        Assert.Equal("Klingon", PlanLanguageRules.Normalize(" Klingon "));
        Assert.Null(PlanLanguageRules.Normalize("  "));
    }
}
