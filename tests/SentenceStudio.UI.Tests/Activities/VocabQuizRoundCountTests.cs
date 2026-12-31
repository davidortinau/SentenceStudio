using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Issue 920: the round's "Question N of M" line keeps its total for the whole round and counts up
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

    /// <summary>
    /// An older web build saved the previous round's words as the session list. Resumed, the
    /// round's total is the words of the saved round, and the next save keeps it.
    /// </summary>
    [Fact]
    public async Task OlderSaveInRoundTwo_KeepsTheRoundsTotal_ThroughAMasteredWordAndAnotherResume()
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync();
        var sessions = harness.Services.GetRequiredService<IActivitySessionService>();
        var key = harness.Get<string>("launchContextKey");
        var run = await sessions.GetResumableAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key);
        run.Should().NotBeNull("opening the quiz saves the run");
        var saved = VocabQuizSavedState.Deserialize(run!.StateJson);
        var words = saved.Snapshot.RoundWordOrder;
        words.Should().HaveCount(4);
        // Round two holds three words; the session list is round one's, as the older build saved it.
        var older = saved with
        {
            Snapshot = saved.Snapshot with
            {
                RoundWordOrder = words.Skip(1).ToList(),
                SessionItemsWordIds = [words[0]],
                CurrentTurnInRound = 0,
                RoundsCompleted = 1,
            }
        };
        await sessions.SaveSnapshotAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key, older.Serialize());

        await ResumeAsync(harness, sessions, key);
        Progress(harness.Html()).Should().Be((1, 3));

        MakeTheCurrentWordRotateOut(harness);
        await harness.DispatchAsync("NextItem");
        Progress(harness.Html()).Should().Be((2, 3));

        await ResumeAsync(harness, sessions, key);
        Progress(harness.Html()).Should().Be((2, 3), "the save after the resume carries the round's total");
    }

    private static async Task ResumeAsync(ActivityPageHarness harness, IActivitySessionService sessions, string key)
    {
        harness.Set("resumableSession",
            await sessions.GetResumableAsync(ActivityPageHarness.OwnerA, "VocabularyReview", key));
        await harness.DispatchAsync("ResumePreviousSessionAsync");
        harness.Get<bool>("resumeRejected").Should().BeFalse();
    }

    private static (int Turn, int Total) Progress(string html)
    {
        var match = Regex.Match(html, @"id=""quiz-progress""[^>]*>\s*Question (?<turn>\d+) of (?<total>\d+)\s*<");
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
