using FluentAssertions;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

namespace SentenceStudio.UnitTests.Services.Plans;

/// <summary>A synced plan can hold a step of a newer build. This build leaves it out and keeps the rest.</summary>
public sealed class UnknownPlanStepTests
{
    private const string Unknown = "MoonWalk";

    [Theory]
    [InlineData("Reading", true)]
    [InlineData("NumberDrill", true)]
    [InlineData(Unknown, false)]
    [InlineData("reading", false)]
    [InlineData("1", false)]
    [InlineData("99", false)]
    [InlineData("Reading, Cloze", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyTheExactNamesOfThisBuildAreKnown(string? stored, bool known) =>
        PlanStepTypes.IsKnown(stored).Should().Be(known);

    [Fact]
    public void TheSharedPlanLeavesTheStepOutOfItsItemsAndTotals()
    {
        var plan = new DailyPlan { Date = new DateTime(2030, 1, 2), GeneratedAtUtc = new DateTime(2030, 1, 2, 9, 0, 0) };
        var dto = PlanDayRules.BuildDto(plan,
            [Row("a", Unknown, 1, 13), Row("b", "Reading", 2, 8, done: true), Row("c", "Cloze", 3, 10)],
            new StreakDto { CurrentStreak = 0, LongestStreak = 0 }, new EnglishPlanCopyProvider());

        dto.Items.Select(item => item.Id).Should().Equal("b", "c");
        dto.TotalCount.Should().Be(2);
        dto.CompletedCount.Should().Be(1);
        dto.EstimatedTotalMinutes.Should().Be(18);
        dto.CompletionPercentage.Should().Be(50);
    }

    [Fact]
    public void ASingleStepOfAnUnknownTypeIsNotCalledVocabularyReview()
    {
        var item = PlanDayRules.MapItem(Row("a", Unknown, 1, 13), ["word"], new EnglishPlanCopyProvider());

        item.ActivityType.Should().Be(Unknown);
        item.Title.Should().Be(Unknown);
        item.FocusVocabularyIds.Should().BeEmpty();
    }

    [Fact]
    public void ThePagesPlanLeavesTheStepOut()
    {
        var copy = new EnglishPlanCopyProvider();
        var dto = new TodaysPlanDto
        {
            GeneratedForDate = new DateOnly(2030, 1, 2),
            GeneratedAtUtc = new DateTime(2030, 1, 2, 9, 0, 0, DateTimeKind.Utc),
            Strategy = "deterministic",
            EstimatedTotalMinutes = 21,
            CompletedCount = 0,
            TotalCount = 2,
            CompletionPercentage = 0,
            Items = [PlanDayRules.MapItem(Row("a", Unknown, 1, 13), [], copy), PlanDayRules.MapItem(Row("b", "Reading", 2, 8), [], copy)],
            Streak = new StreakDto { CurrentStreak = 0, LongestStreak = 0 },
        };

        var plan = PlanConverter.FromDto(dto, focusChosenByLearner: false);

        plan.Items.Should().ContainSingle().Which.ActivityType.Should().Be(PlanActivityType.Reading);
        plan.TotalCount.Should().Be(1);
        plan.EstimatedTotalMinutes.Should().Be(8);
    }

    [Fact]
    public void AGeneratedPlanLeavesTheStepOutAndStillReadsWarmup()
    {
        var plan = PlanConverter.ConvertToTodaysPlan(
            new DailyPlanResponse
            {
                Activities =
                [
                    new PlanActivity { ActivityType = Unknown, EstimatedMinutes = 13, Priority = 1 },
                    new PlanActivity { ActivityType = "Warmup", EstimatedMinutes = 5, Priority = 2 },
                ],
                Rationale = "test",
            }, new DateTime(2030, 1, 2), [], [], 0);

        plan.Items.Should().ContainSingle().Which.ActivityType.Should().Be(PlanActivityType.Conversation);
    }

    private static DailyPlanCompletion Row(string id, string type, int priority, int minutes, bool done = false) => new()
    {
        Id = "row-" + id, PlanItemId = id, ActivityType = type, Priority = priority,
        EstimatedMinutes = minutes, IsCompleted = done,
    };
}
