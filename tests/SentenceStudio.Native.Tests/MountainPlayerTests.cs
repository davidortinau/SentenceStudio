using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>Playing the mountain over time: the shared schedule, by the frames of a head.</summary>
public sealed class MountainPlayerTests
{
    private static readonly DateTime Start = new(2026, 1, 5, 12, 0, 0, DateTimeKind.Utc);

    // A word a week for forty weeks: the first word is the only moment.
    private static MountainTimeline Timeline(int weeks = 40) => MountainTimeline.From(new MountainHistory([.. Enumerable.Range(0, weeks).Select(at =>
        new MountainPast(new MountainWord($"w{at:00}", "t", "m", "drama", false, Start.AddDays(at * 7), null, 0), Start.AddDays(at * 7), null, null,
            VerificationStatus.None, []))], null), TimeZoneInfo.Utc, Start.AddDays((weeks - 1) * 7))!;

    private static (List<int> Weeks, TimeSpan Took) PlayOut(MountainPlayer player, int frame = 16)
    {
        var weeks = new List<int> { player.Week };
        var now = TimeSpan.FromHours(1);
        var began = now;
        while (player.IsPlaying && now - began < TimeSpan.FromMinutes(3))
        {
            if (player.Tick(now) && weeks[^1] != player.Week)
                weeks.Add(player.Week);
            now += TimeSpan.FromMilliseconds(frame);
        }
        return (weeks, now - began);
    }

    [Fact]
    public void ItOpensAtToday_AndPlaysEveryWeekFromTheFirst_InTheTimeOfTheSharedSchedule()
    {
        var timeline = Timeline();
        var player = new MountainPlayer(timeline);
        Assert.Equal((timeline.Last, false), (player.Week, player.IsPlaying));
        player.Play();
        Assert.Equal(0, player.Week);
        var (weeks, took) = PlayOut(player);
        Assert.Equal(Enumerable.Range(0, timeline.Last + 1), weeks);
        Assert.Equal(new MountainPlayback(timeline).Duration().TotalSeconds, took.TotalSeconds, 0.1);

        player.ChangeSpeed();
        player.Play();
        Assert.Equal(new MountainPlayback(timeline).Duration(2).TotalSeconds, PlayOut(player).Took.TotalSeconds, 0.1);
    }

    [Fact]
    public void AWeekOrAMomentTheLearnerChose_StandsStill_AndPlaysOnFromThere()
    {
        var player = new MountainPlayer(Timeline());
        player.Play();
        player.Go(20);
        Assert.False(player.IsPlaying);
        Assert.False(player.Tick(TimeSpan.FromSeconds(9)));
        player.Play();
        Assert.Equal(20, PlayOut(player).Weeks[0]);

        player.Go(99);
        Assert.Equal(player.Timeline.Last, player.Week);
        player.ToMoment(-1);
        Assert.Equal(player.Timeline.Moments[^1].Week, player.Week);
        player.Go(3);
        player.ToMoment(1);
        Assert.Equal(player.Timeline.ToMoment(3, 1), player.Week);
    }

    [Fact]
    public void AnotherSpeed_KeepsThePlace_AndALongWaitForAFrameSkipsNothing()
    {
        var player = new MountainPlayer(Timeline());
        player.Go(10);
        player.Play();
        player.Tick(TimeSpan.Zero);
        player.ChangeSpeed();
        player.Tick(TimeSpan.FromMilliseconds(1));
        Assert.Equal(10, player.Week);
        // The app stood still for a minute: a quarter of a second of it counts.
        player.Tick(TimeSpan.FromMinutes(1));
        Assert.InRange(player.Week, 10, 11);
    }

    [Fact]
    public void WordsReadAgain_KeepTheWeekAndTheSpeed_AndTodayStaysToday()
    {
        var first = new MountainPlayer(Timeline());
        first.ChangeSpeed();
        Assert.Equal(44, MountainPlayer.After(first, Timeline(45)).Week);
        first.Go(7);
        first.Play();
        var next = MountainPlayer.After(first, Timeline(45));
        Assert.Equal((7, 2, false), (next.Week, next.Speed, next.IsPlaying));
    }
}
