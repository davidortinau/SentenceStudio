using SentenceStudio.Api.Coach.Application;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>Sam's view of today's plan leaves out a step this build does not know, as Today's Plan does.</summary>
public sealed class CoachPlanUnknownStepTests
{
    private static readonly DateOnly Today = new(2030, 1, 2);

    [Fact]
    public void TheStateAndTheDiffHoldOnlyKnownSteps()
    {
        var projection = new CoachPlanProjection(new EnglishPlanCopyProvider());
        var before = PlanSnapshot.FromItems(Today, [Item("a", "MoonWalk", 1, 13), Item("b", "Reading", 2, 8)]);
        var after = PlanSnapshot.FromItems(Today, [Item("b", "Reading", 1, 8), Item("c", "Cloze", 2, 10)]);

        var state = projection.ToPlanState(before, new CoachConstraintSetDto
        {
            AvailableMinutes = 20, AudioAllowed = true, SpeechAllowed = true, TypingAllowed = true,
            EnergyLevel = CoachEnergyLevel.Normal,
        });
        var diff = projection.ToDiff(before, after, isPreview: true);

        Assert.Equal("b", Assert.Single(state.Items).Id);
        Assert.Equal(1, state.TotalCount);
        Assert.Equal(8, state.EstimatedTotalMinutes);
        Assert.Equal(["b", "c"], diff.Items.Select(item => item.Id));
        Assert.Equal(0, diff.RemovedItemCount);
        Assert.Equal(8, diff.EstimatedMinutesBefore);
        Assert.Equal(18, diff.EstimatedMinutesAfter);
    }

    private static PlanSnapshotItem Item(string id, string type, int priority, int minutes) => new()
    {
        PlanItemId = id, ActivityType = type, Priority = priority, EstimatedMinutes = minutes,
        MinutesSpent = 0, IsCompleted = false,
    };
}
