using FluentAssertions;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.DailyReview;

public sealed class DailyReviewRulesTests
{
    private static readonly DateTime T = new(2030, 3, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void MostMissedFirst_ThenTheLatest_ThenTheWordId()
    {
        DailyReviewRules.Rank([("b", T), ("a", T), ("late", T.AddHours(1)), ("twice", T.AddHours(-5)), ("twice", T.AddHours(-4))])
            .Select(miss => miss.WordId).Should().Equal("twice", "late", "a", "b");
    }

    [Fact]
    public void TheEstimateCountsReturningWordsThePickAndTheMix_ScaledByTheLearnersOwnTimes()
    {
        DailyReviewRules.EstimateMinutes(3, pick: true).Should().Be(13);
        DailyReviewRules.EstimateMinutes(0, pick: false).Should().Be(0);
        DailyReviewRules.EstimateMinutes(3, true, [.. Enumerable.Repeat((26, 13), 4)]).Should().Be(13, "four sessions are too few");
        DailyReviewRules.EstimateMinutes(3, true, [.. Enumerable.Repeat((20, 13), 5)]).Should().Be(20);
        DailyReviewRules.EstimateMinutes(3, true, [.. Enumerable.Repeat((90, 13), 5)]).Should().Be(26, "at most double");
        DailyReviewState Done(string day) => new() { UserId = "me", Day = day, Finished = true, ReturningCount = 3, PickWordId = "w", AddedWordIds = ["a"] };
        DailyReviewSessionRows.Logged("me", [Done("2030-03-08").ToJson(), Done("2030-03-07").ToJson()], [("2030-03-08", 30), ("2030-03-06", 9)])
            .Should().Equal([(30, 18)], "against the minutes for its words, never the scaled plan");
    }

    [Fact]
    public void ARowIsDueOnItsDayAndLater_UntilItIsDone()
    {
        var row = new DailyReviewWord { NextVisitOn = "2030-03-10" };
        DailyReviewRules.IsDue(row, new(2030, 3, 9)).Should().BeFalse();
        DailyReviewRules.IsDue(row, new(2030, 3, 10)).Should().BeTrue();
        DailyReviewRules.IsDue(row, new(2030, 4, 1)).Should().BeTrue();
        row.CompletedAt = T;
        DailyReviewRules.IsDue(row, new(2030, 4, 1)).Should().BeFalse();
    }

    [Fact]
    public void TwoRowsOfAMergedWordAreVisitedAsOne()
    {
        DailyReviewRules.OnePerWord([
            new() { Id = "ahead", VocabularyWordId = "w", VisitsDone = 2, NextVisitOn = "2030-03-09" },
            new() { Id = "behind", VocabularyWordId = "w", VisitsDone = 0, NextVisitOn = "2030-03-10" },
        ]).Should().ContainSingle().Which.Id.Should().Be("behind");
    }

    [Fact]
    public void UnknownMissedStepsAreIgnored() =>
        DailyReviewRules.MissedSteps("Recall, MoonWalk,Sentence,7").Should().Equal(DailyReviewStepKind.Recall, DailyReviewStepKind.Sentence);

    [Fact]
    public void ThePickIdIsTheSameOnEveryDevice() =>
        DailyReviewRules.Pick("owner", "word", "Korean", new(2030, 3, 9), new(2030, 3, 10), T).Id.Should()
            .Be(DailyReviewRules.Pick("owner", "word", "Korean", new(2030, 3, 8), new(2030, 3, 10), T.AddHours(3)).Id).And.StartWith("dr:");
}
