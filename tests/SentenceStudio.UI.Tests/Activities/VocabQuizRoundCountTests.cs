using System.Text.RegularExpressions;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 920: the round's "N / M" counter keeps its total for the whole round and counts up
/// one per question, even when a mastered word leaves the round.
/// </summary>
public sealed class VocabQuizRoundCountTests
{
    [Fact]
    public async Task RoundCount_KeepsItsTotal_AndCountsUp_WhenAMasteredWordLeavesTheRound()
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync();
        var (first, total) = Progress(harness.Html());
        first.Should().Be(1);
        total.Should().Be(4, "the fixture's round is its four words");

        // The word on screen is mastered: Next takes it out of the round.
        MakeTheCurrentWordRotateOut(harness);
        await harness.DispatchAsync("NextItem");
        Progress(harness.Html()).Should().Be((2, 4));

        // An ordinary question moves on by one too.
        await harness.DispatchAsync("NextItem");
        Progress(harness.Html()).Should().Be((3, 4));

        MakeTheCurrentWordRotateOut(harness);
        await harness.DispatchAsync("NextItem");
        Progress(harness.Html()).Should().Be((4, 4));
    }

    private static (int Turn, int Total) Progress(string html)
    {
        var match = Regex.Match(html, @"id=""quiz-progress""[^>]*>\s*(?<turn>\d+)\s*/\s*(?<total>\d+)\s*<");
        match.Success.Should().BeTrue("the quiz shows its round counter");
        return (int.Parse(match.Groups["turn"].Value), int.Parse(match.Groups["total"].Value));
    }

    private static void MakeTheCurrentWordRotateOut(ActivityPageHarness harness)
    {
        var item = harness.Get<VocabularyQuizItem>("currentItem");
        item.RequiresFullSessionDemonstration = false;
        item.PendingRecognitionCheck = false;
        item.SessionMCCorrect = 3;
        item.SessionTextCorrect = 3;
        item.ReadyToRotateOut.Should().BeTrue();
    }
}
