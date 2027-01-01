using System.Globalization;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.Progress;

/// <summary>The graph under the mountain over time, what stands in its place, and how fast today's words fill in.</summary>
public sealed class MountainGraphTests
{
    private static readonly DateTime Start = new(2024, 1, 5, 12, 0, 0, DateTimeKind.Utc);

    private static MountainHistory History(int weeks) => new([.. Enumerable.Range(0, weeks).Select(at =>
        new MountainPast(new MountainWord($"w{at:000}", "t", "m", "drama", false, Start.AddDays(at * 7), null, 0), Start.AddDays(at * 7), null, null,
            VerificationStatus.None, []))], null);

    private static MountainTimeline Timeline(int weeks) => MountainTimeline.From(History(weeks), TimeZoneInfo.Utc, Start.AddDays((weeks - 1) * 7))!;

    private static MountainText Text(string culture) =>
        new(key => AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))!, CultureInfo.GetCultureInfo(culture));

    [Fact]
    public void AWeekIsWhereATouchFindsItAgain_AndTheEndsAreInReach()
    {
        var timeline = Timeline(157);
        var graph = new MountainGraph(timeline, 420, 66);
        for (var week = 0; week <= timeline.Last; week++)
            graph.WeekAt(graph.X(week)).Should().Be(week);
        graph.WeekAt(-50).Should().Be(0);
        graph.WeekAt(900).Should().Be(timeline.Last);
        graph.Y(0).Should().Be(graph.Ground);
        graph.Y(timeline.Weeks[^1].Met).Should().Be(MountainGraph.Edge);
        new MountainGraph(timeline, 10, 66).WeekAt(5).Should().Be(0, "a room too small for the handle has no weeks");
    }

    [Fact]
    public void AsManyDatesAsHaveRoom_EvenlyApart_AndTodayIsTheLast()
    {
        var timeline = Timeline(157);
        new MountainGraph(timeline, 560, 66).Dates(17).Should().Equal(0, 39, 78, 117, 156);
        new MountainGraph(timeline, 340, 66).Dates(17).Should().Equal(0, 78, 156);
        new MountainGraph(timeline, 340, 66).Dates(40).Should().Equal([156], "only today where one has room");
        new MountainGraph(Timeline(3), 560, 66).Dates(17).Should().Equal(0, 2);

        Text("en-US").GraphDate(timeline, 0).Should().Be("Jan 2024");
        Text("en-US").GraphDate(timeline, 156).Should().Be("Today");
        Text("en-US").GraphDate(Timeline(20), 0).Should().Be("Jan");
        Text("ko-KR").GraphDate(timeline, 0).Should().Be("2024년 1월");
        Text("en-US").Month(timeline, 30).Should().Be("August 2024");
        Text("en-US").Month(timeline, 30, isShort: true).Should().Be("Aug 2024");
    }

    [Fact]
    public void BeforeItIsOffered_ItSaysFromWhen_OrThatTheNextWordBringsIt()
    {
        var from = MountainTimeline.OfferedFrom(History(1), TimeZoneInfo.Utc);
        from.Should().Be(new DateOnly(2024, 1, 12));
        MountainTimeline.OfferedFrom(MountainHistory.None, TimeZoneInfo.Utc).Should().BeNull();
        Text("en-US").OverTimeLater(from, new(2024, 1, 8)).Should().Be("You can watch your mountain grow from January 12.");
        Text("ko-KR").OverTimeLater(from, new(2024, 1, 8)).Should().StartWith("1월 12일부터");
        Text("en-US").OverTimeLater(from, new(2024, 1, 12)).Should().Be("You can watch your mountain grow once you meet your next word.");
        Text("en-US").Speed(2).Should().Be("Speed 2");
    }

    [Fact]
    public void TheWordsFillInOneAfterAnother_InFourSecondsAtTheMost()
    {
        var three = new MountainFillPace(3);
        three.Begun(TimeSpan.Zero).Should().Be(0);
        three.Begun(MountainFillPace.Wait).Should().Be(1);
        three.Begun(MountainFillPace.Wait + three.Each * 1.5).Should().Be(2);
        three.Begun(three.Duration).Should().Be(3);
        three.Size(0, TimeSpan.Zero).Should().Be(0);
        three.Size(2, MountainFillPace.Wait + three.Each * 2).Should().Be(0);
        three.Size(0, MountainFillPace.Wait + three.Each * 1.05).Should().BeApproximately(1.25, 0.01);
        three.Size(0, three.Duration).Should().Be(1);
        new MountainFillPace(60).Duration.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}
