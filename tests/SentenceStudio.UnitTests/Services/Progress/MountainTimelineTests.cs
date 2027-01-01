using System.Globalization;
using System.Runtime.InteropServices;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using Stage = SentenceStudio.Shared.Models.VocabularyStage;

namespace SentenceStudio.UnitTests.Services.Progress;

public sealed class MountainTimelineTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    // Noon in St. Louis on the learner's first day, a Sunday.
    private static readonly DateTime First = new(2026, 3, 1, 18, 0, 0, DateTimeKind.Utc);

    private static DateTime Day(double days) => First.AddDays(days);

    private static MountainPast Past(string id, double? met, bool known = false, double? mastered = null, double? declared = null,
        string? source = "drama", params (Stage From, Stage To, double At)[] changes) => new(
            new(id, "단어" + id, "meaning", source, known, met is { } a ? Day(a) : null, null, 0), met is { } m ? Day(m) : null,
            mastered is { } x ? Day(x) : null, declared is { } d ? Day(d) : null, VerificationStatus.None,
            changes.Select(change => new MountainChange(change.From, change.To, Day(change.At))).ToList());

    private static MountainTimeline From(double today, double? keptSince, params MountainPast[] words) =>
        MountainTimeline.From(new(words, keptSince is { } kept ? Day(kept) : null), Chicago, Day(today))!;

    private static (int Met, int Known)[] Line(MountainTimeline timeline) => timeline.Weeks.Select(week => (week.Met, week.Known)).ToArray();

    // ---- What the data says

    [Fact]
    public void KnownComesFromTheRecordedChanges_ElseFromWhenItWasMastered_ElseDeclared_ElseTheLastStep()
    {
        var timeline = From(30, 0, Past("changes", 0, known: true, mastered: 1, changes: (Stage.Learning, Stage.Known, 8)),
            Past("mastered", 0, known: true, mastered: 15, declared: 1), Past("declared", 0, known: true, declared: 22),
            Past("no-date", 0, known: true), Past("not", 0, mastered: 2));

        Line(timeline).Should().Equal((5, 0), (5, 1), (5, 2), (5, 3), (5, 4));
        timeline.Weeks.Select(week => week.BecameKnown).Should().Equal(0, 1, 1, 1, 0);
    }

    [Fact]
    public void AWordThatGoesBack_IsShownDoingSo_AlsoStraightToNew()
    {
        var timeline = From(30, 0,
            Past("again", 0, known: true, changes: [(Stage.New, Stage.Learning, 1), (Stage.Learning, Stage.Known, 8), (Stage.Known, Stage.New, 15), (Stage.New, Stage.Known, 22)]),
            // Known before anything was recorded, and no date says since when.
            Past("before", 0, changes: (Stage.Known, Stage.Learning, 15)),
            // There and back in one week is no change of it.
            Past("same-week", 0, changes: [(Stage.Learning, Stage.Known, 22), (Stage.Known, Stage.Learning, 23)]));

        Line(timeline).Should().Equal((3, 0), (3, 2), (3, 0), (3, 1), (3, 1));
        timeline.Weeks.Select(week => (week.BecameKnown, week.WentBack)).Should().Equal((0, 0), (2, 0), (0, 2), (1, 0), (0, 0));
        timeline.In(300, 300, 44).At(2, dark: true).Changed.Should().HaveCount(6);
    }

    [Theory]
    [InlineData(VerificationStatus.Reopened), InlineData(VerificationStatus.StartedOver)]
    public void AResetDatesTheMark_NotSinceWhenTheWordWasKnown(VerificationStatus reset)
    {
        // The mark is dated as the reset was made, its change is recorded just after.
        var word = new MountainWord("reset", "말", "word", "drama", false, Day(0), null, 0);
        var history = MountainHistory.From([word, word with { Id = "other" }],
            [new("reset", reset, 0, 0, 3, null) { FirstSeenAt = Day(0), DeclaredAt = Day(15) }],
            [("reset", new(Stage.Known, Stage.Learning, Day(15.001)))], Day(15));

        var timeline = MountainTimeline.From(history, Chicago, Day(30))!;

        Line(timeline).Should().Equal((2, 0), (2, 1), (2, 0), (2, 0), (2, 0));
        timeline.Weeks[2].WentBack.Should().Be(1);
    }

    [Fact]
    public void TheLastWeek_IsTodaysRule_NotTheReplay()
    {
        // The mode was changed, or the copies were merged: no change says so.
        var timeline = From(30, 0, Past("no-longer", 0, known: false, changes: (Stage.Learning, Stage.Known, 8)),
            Past("merged", 0, known: true, changes: (Stage.New, Stage.Learning, 8)),
            Past("this-week", 0, known: false, changes: (Stage.Learning, Stage.Known, 29)));

        Line(timeline).Should().Equal((3, 0), (3, 1), (3, 1), (3, 1), (3, 1));
        var last = timeline.Weeks[^1];
        (last.BecameKnown, last.WentBack).Should().Be((0, 0), "nothing recorded says that these happened this week");
    }

    [Fact]
    public void AWordWithoutADate_IsThereFromTheFirstWeek_AndIsNotNewInIt()
    {
        var timeline = From(10, null, Past("undated", null, known: true), Past("a", 0), Past("b", 8));

        Line(timeline).Should().Equal((2, 0), (3, 1));
        timeline.Weeks.Select(week => week.New).Should().Equal(1, 1);
        timeline.Words.Select(word => word.Id).Should().Equal("undated", "a", "b");
        timeline.Moments[0].Events[0].Word!.Id.Should().Be("a", "the first word is the first with a date");
    }

    [Fact]
    public void TheRowsOfAStore_AreReadWithTheirSentinels()
    {
        var infinity = DateTime.MinValue;
        var words = new[] { new MountainWord("a", "a", "m", null, true, null, null, 0), new MountainWord("b", "b", "m", null, false, Day(3), null, 0) };
        MountainWords.Practice Seen(string id, DateTime? first) => new(id, VerificationStatus.None, 0, 0, 0, null) { FirstSeenAt = first, MasteredAt = infinity, DeclaredAt = Day(9) };

        var history = MountainHistory.From(words, [Seen("a", Day(5)), Seen("b", Day(1))],
            [("gone", new(Stage.New, Stage.Known, Day(1))), ("b", new(Stage.Learning, Stage.Known, Day(4))), ("b", new(Stage.New, Stage.Learning, Day(2))), ("b", new(Stage.New, Stage.Known, infinity))], Day(1));

        (history.Words[0].MetAt, history.Words[1].MetAt).Should().Be((Day(5), Day(1)));
        (history.Words[0].MasteredAt, history.Words[0].DeclaredAt).Should().Be((null, Day(9)));
        history.Words[1].Changes.Select(change => change.At).Should().Equal(Day(2), Day(4));
        history.Words[0].Changes.Should().BeEmpty();
    }

    // ---- Weeks

    [Fact]
    public void AWeekStartsOnTheLearnersFirstDay_InTheirTimeZone()
    {
        // Half past eleven on Saturday night in St. Louis is Sunday in UTC.
        var late = new DateTime(2026, 3, 8, 4, 30, 0, DateTimeKind.Utc);
        MountainPast At(string id, DateTime met) => Past(id, 0) with { MetAt = met };
        var history = new MountainHistory([Past("a", 0), At("late", late), At("end", Day(9))], null);

        MountainTimeline.From(history, Chicago, Day(9))!.Weeks.Select(week => (week.Start, week.New))
            .Should().Equal((new DateOnly(2026, 3, 1), 2), (new DateOnly(2026, 3, 8), 1));
        MountainTimeline.From(history, TimeZoneInfo.Utc, Day(9))!.Weeks.Select(week => week.New).Should().Equal(1, 2);
    }

    [Fact]
    public void ItIsOffered_WhenItsFirstAndLastChangeAreAWeekApart()
    {
        MountainTimeline.From(MountainHistory.None, Chicago, Day(0)).Should().BeNull();
        From(100, null, Past("a", 0), Past("b", 6)).Should().BeNull();
        From(100, null, Past("undated", null)).Should().BeNull();
        From(100, null, Past("a", 0), Past("b", 7)).Should().NotBeNull();
        From(7, null, Past("a", 0, known: true, mastered: 7)).Weeks.Should().HaveCount(2);
        // A clock that was ahead does not make weeks that have not been.
        From(8, null, Past("a", 0), Past("b", 90)).Weeks.Should().HaveCount(2);
    }

    // ---- Places

    [Theory]
    [InlineData(1), InlineData(2), InlineData(7), InlineData(12), InlineData(39), InlineData(40), InlineData(41), InlineData(43), InlineData(452), InlineData(1284)]
    public void AMountainGrowsOutward_AndIsAMountainAtEveryCount(int count)
    {
        var layout = MountainLayout.For(count, 500, 396, 44);
        var growth = layout.Growth();
        growth.Should().OnlyHaveUniqueItems().And.HaveCount(count);
        layout.Growth().Should().Equal(growth);

        var step = layout.Spacing * Math.Sqrt(3) / 2;
        var bottom = layout.Points[0].Y;
        var standing = new HashSet<(int Row, int Half)>();
        var rows = new List<(double Left, double Right, int Count)>();
        foreach (var at in growth)
        {
            var point = layout.Points[at];
            var (row, half) = ((int)Math.Round((bottom - point.Y) / step), (int)Math.Round(point.X / layout.Spacing * 2 - layout.Points[0].X / layout.Spacing * 2));
            if (row > 0)
                (standing.Contains((row - 1, half - 1)) && standing.Contains((row - 1, half + 1))).Should().BeTrue("a dot lies on two that are there already");
            standing.Add((row, half));
            if (row == rows.Count)
                rows.Add((point.X, point.X, 0));
            rows[row] = (Math.Min(rows[row].Left, point.X), Math.Max(rows[row].Right, point.X), rows[row].Count + 1);
            // No gaps, and the middle of each row is the middle of the mountain, or half a dot beside it.
            (rows[row].Right - rows[row].Left).Should().BeApproximately((rows[row].Count - 1) * layout.Spacing, 0.01);
            Math.Abs((rows[row].Left + rows[row].Right) / 2 - (rows[0].Left + rows[0].Right) / 2).Should().BeLessThanOrEqualTo(layout.Spacing * 1.01);
        }
    }

    [Fact]
    public void EveryWordKeepsItsPlace_AndAWeeksPictureHasEveryDotOnce()
    {
        var random = new Random(3);
        var words = Enumerable.Range(0, 1284).Select(at => Past($"w{at:0000}", at * 0.2, known: at % 3 == 0, mastered: at % 3 == 0 ? at * 0.2 + 20 : null,
            source: WordSources.All[random.Next(6)])).ToArray();
        var timeline = From(260, 0, words);
        var stage = timeline.In(500, 396, 44);

        Dictionary<(float, float), string?> before = [];
        for (var week = 0; week <= timeline.Last; week++)
        {
            var frame = stage.At(week, dark: true);
            var now = frame.Words.Layers.SelectMany(layer => Enumerable.Range(0, layer.Count).Select(at => ((layer.Circles[at * 3], layer.Circles[at * 3 + 1]), layer.Source)))
                .ToDictionary(dot => dot.Item1, dot => dot.Source);
            now.Should().HaveCount(timeline.Weeks[week].Met);
            (now.Count + frame.ToCome.Length / 3).Should().Be(1284);
            frame.Words.Layers.Where(layer => layer.IsKnown).Sum(layer => layer.Count).Should().Be(timeline.Weeks[week].Known);
            frame.Changed.Length.Should().BeLessThanOrEqualTo(3 * (timeline.Weeks[week].New + timeline.Weeks[week].BecameKnown + timeline.Weeks[week].WentBack));
            before.Where(dot => !now.TryGetValue(dot.Key, out var source) || source != dot.Value).Should().BeEmpty();
            before = now;
        }
        (timeline.Weeks[^1].Met, timeline.Weeks[^1].Known).Should().Be((1284, words.Count(past => past.Word.IsKnown)));
        From(260, 0, words.OrderBy(_ => random.Next()).ToArray()).Words.Should().Equal(timeline.Words);
    }

    [Fact]
    public void AWeekInTwoParts_IsTheSamePicture_AndOnlyItsNewWordsGrow()
    {
        var timeline = From(21, null, Past("a", 0), Past("b", 0, known: true, mastered: 15), Past("c", 15, source: "class"), Past("d", 15))!;
        var stage = timeline.In(100, 100, 20);
        for (var week = 0; week <= timeline.Last; week++)
        {
            var (whole, parts) = (stage.At(week, dark: true), stage.PartsAt(week, dark: true));
            parts.Still.Words.Layers.Concat(parts.Turned.Layers).Concat(parts.New.Layers).Sum(layer => layer.Count)
                .Should().Be(whole.Words.Layers.Sum(layer => layer.Count));
            parts.Still.ToCome.Should().Equal(whole.ToCome);
            parts.Still.Changed.Should().BeEmpty();
            parts.Changed.Should().Equal(whole.Changed);
        }

        var changing = stage.PartsAt(2, dark: true);
        changing.Turned.Layers.Should().ContainSingle(layer => layer.IsKnown && layer.Count == 1);
        changing.New.Layers.Sum(layer => layer.Count).Should().Be(2);
        var (circles, layers) = changing.Moving(0.5, source => "#" + source, "#ink");
        circles.Should().HaveCount((1 + 2 + 3) * 12);
        layers.Split('\n')[^1].Should().StartWith("3|#ink||0.5|");
        var radii = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(circles).ToArray().Where((_, at) => at % 3 == 2).ToArray();
        radii[0].Should().Be(changing.Turned.Layers[0].Circles[2]);
        radii[1].Should().BeApproximately(changing.New.Layers[0].Circles[2] / 2, 0.001f);
    }

    [Fact]
    public void AFrame_IsPackedAsTheCanvasReadsIt()
    {
        var frame = From(8, null, Past("a", 0), Past("b", 8, source: "class"), Past("c", 8)).In(100, 100, 20).At(0, dark: false);

        frame.CanvasLayers(source => "#" + source, "#line", "#ink").Should().Be($"2|#line||1|0\n1|#drama||1|{frame.Words.Layers[0].Line.ToString("0.###", CultureInfo.InvariantCulture)}\n1|#ink||1|2.4");
        MemoryMarshal.Cast<byte, float>(frame.CanvasCircles()).Length.Should().Be(12);
        frame.Changed[2].Should().BeApproximately(20 * 0.42f + 1.2f, 0.001f, "the ring lies around the dot");
    }

    // ---- Moments

    private static IEnumerable<MountainPast> Many(string prefix, int count, double day, string? source = "app") =>
        Enumerable.Range(0, count).Select(at => Past($"{prefix}{at:0000}", day, source: source));

    [Fact]
    public void Moments_AreAtMostEight_TheMostImportantFirst_AndOneAWeek()
    {
        var words = new List<MountainPast> { Past("first", 0, source: "class"), Past("film", 3, source: "drama"), Past("read", 40, source: "reading"), Past("song", 50, source: "audio") };
        words.AddRange(Many("import", 2000, 70));
        // The second largest day is too near the largest one, the third is not.
        words.AddRange(Many("near", 300, 80));
        words.AddRange(Many("far", 200, 120, "drama"));
        words.AddRange(Many("more", 60, 160, "reading"));
        words.AddRange(Many("last", 2, 400, "class"));
        var timeline = From(420, null, [.. words]);

        timeline.Moments.Should().HaveCountLessThanOrEqualTo(8);
        timeline.Moments.Select(moment => moment.Week).Should().OnlyHaveUniqueItems().And.BeInAscendingOrder();
        timeline.Moments.Select(moment => (moment.Week, string.Join('+', moment.Events.Select(happened => $"{happened.Kind}{happened.Source}{(happened.Count > 0 ? happened.Count : null)}")))).Should().Equal(
            (0, "FirstWord+FirstOfSourcedrama"), (5, "FirstOfSourcereading"), (10, "FirstOfSourceapp+ManyInOneDay2000+Thousand2000+Thousand1000"),
            (16, "Quiet"), (17, "ManyInOneDay200"), (22, "ManyInOneDay60"), (56, "Quiet"));
    }

    [Fact]
    public void WithoutRoom_TheHigherThousandsStay_AndQuietGoesFirst()
    {
        var words = Enumerable.Range(0, 12000).Select(at => Past($"w{at:00000}", at / 40 * 1.0 + (at >= 6000 ? 60 : 0))).ToArray();
        var timeline = From(400, null, words);

        timeline.Moments.Should().HaveCount(8);
        timeline.Moments.SelectMany(moment => moment.Events).Where(happened => happened.Kind == MountainEventKind.Thousand)
            .Select(happened => happened.Count).Should().Equal(6000, 7000, 8000, 9000, 10000, 11000, 12000);
    }

    [Theory]
    [InlineData(0.0, false, true)]
    [InlineData(null, false, false)]
    [InlineData(40.0, false, false)]
    [InlineData(0.0, true, false)]
    public void NothingLost_IsSaidOnly_WhenTheRecordCoversItAndNoWordWentBack(double? keptSince, bool wentBack, bool lostNothing)
    {
        var timeline = From(90, keptSince, Past("a", 0), Past("b", 60), Past("c", 1, known: true, changes: wentBack
            ? [(Stage.New, Stage.Known, 2), (Stage.Known, Stage.Learning, 30), (Stage.Learning, Stage.Known, 31)] : [(Stage.New, Stage.Known, 2)]));

        var quiet = timeline.Moments.SelectMany(moment => moment.Events).Where(happened => happened.Kind == MountainEventKind.Quiet).ToList();
        quiet.Should().HaveCount(2, "from the second week to the eighth, and since the ninth");
        quiet[0].NothingLost.Should().Be(lostNothing);
        timeline.Moments.Should().NotContain(moment => moment.Week == timeline.Last, "the history does not end on a quiet time");
    }

    [Fact]
    public void Stepping_GoesFromMomentToMoment_AndToTheEnds()
    {
        var timeline = From(70, null, Past("a", 0), Past("b", 14, source: "class"), Past("c", 21, source: "app"));
        timeline.Moments.Select(moment => moment.Week).Should().StartWith([0, 2, 3]);
        (timeline.ToMoment(0, 1), timeline.ToMoment(2, -1), timeline.ToMoment(timeline.Moments[^1].Week, 1), timeline.ToMoment(0, -1))
            .Should().Be((2, 0, timeline.Last, 0));
    }

    // ---- Playback

    [Theory]
    [InlineData(1100), InlineData(400), InlineData(90)]
    public void ItPlaysInHalfAMinute_WhateverItsLength_AndRestsAtMoments(int days)
    {
        var timeline = From(days, null, Past("a", 0), Past("b", days / 2, source: "class"), Past("c", days));
        var playback = new MountainPlayback(timeline);
        var rests = timeline.Moments.Count * 2;

        playback.Duration().TotalSeconds.Should().BeApproximately(30 + rests, 0.01);
        playback.Duration(2).TotalSeconds.Should().BeApproximately(15 + rests / 2.0, 0.01);
        var seen = new List<int>();
        var resting = 0;
        for (var tick = 0; tick <= (30 + rests) * 50; tick++)
        {
            var (week, moment) = playback.At(TimeSpan.FromSeconds(tick / 50.0));
            if (seen.Count == 0 || seen[^1] != week)
                seen.Add(week);
            resting += moment is null ? 0 : 1;
        }
        seen.Should().Equal(Enumerable.Range(0, timeline.Last + 1));
        (resting / 50.0).Should().BeApproximately(rests, 0.2);
        for (var week = 0; week <= timeline.Last; week += 3)
            playback.At(playback.TimeOf(week, 2), 2).Week.Should().Be(week);
    }

    [Fact]
    public void AShortHistory_DoesNotStandStill_AndPastTheEndItIsToday()
    {
        var playback = new MountainPlayback(From(8, null, Past("a", 0), Past("b", 8)));
        playback.Duration().TotalSeconds.Should().Be(3 + 2, "two weeks, and the first word");
        playback.At(TimeSpan.FromHours(1)).Week.Should().Be(1);
        playback.At(TimeSpan.FromSeconds(-1)).Should().Match<(int Week, MountainMoment? Moment)>(at => at.Week == 0 && at.Moment != null);
    }

    // ---- Text

    private static MountainText Text(string culture) =>
        new(key => AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))!, CultureInfo.GetCultureInfo(culture));

    [Fact]
    public void EachWeek_HasACaption_AndASpokenValue()
    {
        var words = new List<MountainPast> { Past("a", 0), Past("b", 9), Past("k", 9, known: true, mastered: 16), Past("n", 16),
            Past("x", 1, known: false, changes: [(Stage.New, Stage.Known, 2), (Stage.Known, Stage.Learning, 17)]) };
        words.AddRange(Many("import", 1284, 30));
        words.Add(Past("z", 100));
        var timeline = From(106, 0, [.. words]);
        var say = Text("en-US");

        say.Caption(timeline, 0).Should().Be(new MountainCaption("Your first word", "단어a, meaning."));
        say.Caption(timeline, 1).Should().Be(new MountainCaption("Week 2", "2 new words."));
        say.Caption(timeline, 2).Should().Be(new MountainCaption("Week 3", "1 new word, 1 became known, 1 back in practice."));
        say.Caption(timeline, 3).Should().Be(new MountainCaption("Week 4", "A quiet week."));
        say.Caption(timeline, 4).Should().Be(new MountainCaption("The first from: Another app", "단어import0000, meaning. 1,284 words in one day. 1,000 words met."));
        say.Caption(timeline, 13).Should().Be(new MountainCaption("2 quiet months", "Nothing new, and nothing lost."));
        say.Caption(timeline, timeline.Last).Title.Should().Be("Today");
        say.Month(timeline, 4).Should().Be("March 2026");
        say.SpokenWeek(timeline, 4).Should().Be("Week 5. 1,289 met, 1 known.");

        var korean = Text("ko-KR");
        korean.Month(timeline, 4).Should().Be("2026년 3월");
        korean.SpokenWeek(timeline, 4).Should().Be("5주 차. 만난 단어 1,289개, 아는 단어 1개.");
        for (var week = 0; week <= timeline.Last; week++)
            foreach (var caption in new[] { say.Caption(timeline, week), korean.Caption(timeline, week) })
                (caption.Title + caption.Detail).Should().NotContain("{").And.NotMatchRegex("fail|missed|실패|놓");
    }

    [Fact]
    public void AQuietTime_InWhichWordsBecameKnown_SaysThat()
    {
        var timeline = From(90, 0, Past("a", 0), Past("b", 60), Past("c", 1, known: true, changes: (Stage.New, Stage.Known, 30)));
        Text("en-US").Caption(timeline, 7).Should().Be(new MountainCaption("A quiet month", "No new words, and 1 became known."));
    }
}
