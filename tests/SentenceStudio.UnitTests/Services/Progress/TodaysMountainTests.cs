using System.Collections.Immutable;
using System.Globalization;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.UnitTests.Services.Progress;

public sealed class TodaysMountainTests
{
    private static readonly DateTime Start = new(2026, 3, 10, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static MountainWord Word(string id, string? source = "drama", bool known = false, int? practiced = null) =>
        new(id, id, "meaning", source, known, Start.AddYears(-1), practiced is { } days ? Start.AddDays(-days).AddHours(1) : null, practiced is null ? 0 : 1);

    private static TodaysWords Day(IReadOnlyList<MountainWord> words, (string, DateTime)[]? answers = null, (string, DateTime)[]? known = null) =>
        TodaysWords.From(words, answers ?? [], known ?? [], Start);

    // ---- The set

    private static DailyReviewDay Review(DailyReviewState? session = null, string[]? returning = null, string[]? candidates = null)
    {
        ImmutableArray<DailyReviewWordInfo> Infos(string[]? ids) => [.. (ids ?? []).Select(id => new DailyReviewWordInfo(id, id, "m"))];
        return new(new("owner", "Korean", "English", Today, Today.AddDays(-1), Infos(returning), Infos(candidates), Infos(["pool"]), Infos(["missed-today"])),
            session, null, false, [], new HashSet<string>());
    }

    [Fact]
    public void Guided_IsThePlansFocusWords_AndTodaysReviewWords_NeverTheSpareOnes()
    {
        var before = TodaysSet.Guided(true, ["a", "b", "a"], Review(returning: ["r", "b"], candidates: ["pick", "spare"]), ["res"]);
        before.WordIds.Should().Equal("a", "b", "r", "pick");
        before.ResourceIds.Should().BeEmpty();

        // The learner chose another word and added one.
        var begun = new DailyReviewState { Started = true, PickWordId = "spare", AddedWordIds = ["added"] };
        TodaysSet.Guided(true, [], Review(begun, ["r"], ["pick", "spare"]), ["res"]).WordIds.Should().Equal("r", "spare", "added");
        TodaysSet.Guided(true, [], Review(new() { Started = true }, [], ["pick"]), []).IsEmpty.Should().BeTrue("the session has no new word");
    }

    [Fact]
    public void TheWordTheDayWasPlannedWith_StaysWhenItBecomesKnown()
    {
        // It is no candidate any more, and the next one is not today's word.
        var known = Review(candidates: ["next", "spare"]) with { PlannedWordId = "planned" };
        TodaysSet.Guided(true, ["a"], known, []).WordIds.Should().Equal("a", "planned");

        // The session begun after it chose another.
        var begun = Review(new() { Started = true, PickWordId = "next" }, candidates: ["next", "spare"]) with { PlannedWordId = "planned" };
        TodaysSet.Guided(true, [], begun, []).WordIds.Should().Equal("planned", "next");
    }

    [Fact]
    public void WithoutFocusOrReviewWords_ItIsThePlansResources_AndWithoutAPlanNothing()
    {
        var set = TodaysSet.Guided(true, [], null, ["res", "res", " "]);
        (set.WordIds.Count, set.ResourceIds.Single()).Should().Be((0, "res"));
        TodaysSet.Guided(false, ["a"], Review(returning: ["r"]), ["res"]).IsEmpty.Should().BeTrue();
        TodaysSet.SelfStudy(["one", "two"]).ResourceIds.Should().Equal("one", "two");
        TodaysSet.SelfStudy([]).IsEmpty.Should().BeTrue();
    }

    // ---- The mountain

    [Fact]
    public void AWordThatBecomesKnown_FillsWhereItStands()
    {
        string?[] sources = ["drama", "class", null];
        var words = Enumerable.Range(0, 12).Select(at => Word($"w{at:00}", sources[at % 3])).ToList();
        var before = TodaysMountain.For(Day(words), 300, 120, null)!;
        var learned = words.Select(word => word.Id == "w05" ? word with { IsKnown = true } : word).ToList();
        var after = TodaysMountain.For(Day(learned), 300, 120, null)!;

        after.Mountain.Words.Select(word => word.Id).Should().Equal(before.Mountain.Words.Select(word => word.Id));
        after.Layout.Points.Should().Equal(before.Layout.Points);
        before.Mountain.Words.Select(word => word.Source).Should().BeEquivalentTo(words.Select(word => word.Source)).And.EndWith((string?)null);
        (after.Met, after.Known, after.IsPart).Should().Be((12, 1, false));
    }

    [Fact]
    public void TooManyWords_AreTheSamePartAllDay_WhateverIsPracticed()
    {
        var words = Enumerable.Range(0, 640).Select(at => Word($"w{at:000}", practiced: at % 4 == 0 ? null : 1 + at % 90)).ToList();
        var morning = TodaysMountain.For(Day(words), 120, 60, null)!;
        morning.IsPart.Should().BeTrue();
        morning.Layout.Spacing.Should().BeGreaterThanOrEqualTo(5);
        var ids = morning.Mountain.Words.Select(word => word.Id).ToList();

        // Every shown word is practiced: what it was as the day began comes from its earlier answers.
        var evening = words.Select(word => ids.Contains(word.Id) ? word with { LastPracticedAt = Start.AddHours(5), Attempts = word.Attempts + 1, IsKnown = true } : word).ToList();
        var answers = words.Where(word => word.LastPracticedAt is not null)
            .SelectMany(word => new[] { (word.Id, word.LastPracticedAt!.Value), (word.Id, word.LastPracticedAt.Value.AddDays(-9)), (word.Id, Start.AddHours(5)) }).ToArray();
        var later = TodaysMountain.For(Day(evening, answers), 120, 60, null)!;

        later.Mountain.Words.Select(word => word.Id).Should().Equal(ids);
        var oldest = words.Where(word => word.LastPracticedAt is not null).OrderBy(word => word.LastPracticedAt).ThenBy(word => word.Id, StringComparer.Ordinal).Take(ids.Count);
        ids.Should().BeEquivalentTo(oldest.Select(word => word.Id));
        // Less room shows fewer of the same ones.
        TodaysMountain.For(Day(words), 90, 60, null)!.Mountain.Words.Select(word => word.Id).Should().BeSubsetOf(ids);
    }

    [Theory]
    [InlineData(300, 120), InlineData(300, 60), InlineData(61, 300), InlineData(5, 5), InlineData(113, 67)]
    public void AsManyAsFit_StayFivePointsApart_AndOneMoreWouldNot(double width, double height)
    {
        var most = MountainLayout.Fitting(100000, width, height, 5);

        MountainLayout.For(most, width, height, 38).Spacing.Should().BeGreaterThanOrEqualTo(5 - 1e-6);
        MountainLayout.For(most + 1, width, height, 38).Spacing.Should().BeLessThan(5);
        MountainLayout.Fitting(3, width, height, 5).Should().Be(Math.Min(3, most));
        MountainLayout.Fitting(3, 4, height, 5).Should().Be(0);
    }

    [Fact]
    public void WithoutWordsOrRoom_ThereIsNoMountain()
    {
        TodaysMountain.For(TodaysWords.None, 300, 120, null).Should().BeNull();
        TodaysMountain.For(Day([Word("a")]), 300, 0, null).Should().BeNull();
    }

    // ---- Filling in

    [Fact]
    public void WordsThatBecameKnown_FillOneAfterAnother_Once()
    {
        MountainWord[] words = [Word("a", known: true), Word("b", known: true), Word("back"), Word("before", known: true)];
        (string, DateTime)[] known = [("b", Start.AddHours(3)), ("a", Start.AddHours(1)), ("a", Start.AddHours(4)), ("back", Start.AddHours(2)),
            ("before", Start.AddHours(-1)), ("elsewhere", Start.AddHours(1))];
        var seen = MountainFilled.Read(null, Today);
        var mountain = TodaysMountain.For(Day(words, known: known), 300, 120, seen)!;

        mountain.Filling.Should().Equal("a", "b");
        mountain.At(0).Words.Where(word => word.IsKnown).Select(word => word.Id).Should().Equal("before");
        mountain.At(1).Words.Where(word => word.IsKnown).Select(word => word.Id).Should().Equal("a", "before");
        mountain.At(2).Should().BeSameAs(mountain.Mountain);
        mountain.At(0).Words.Select(word => word.Id).Should().Equal(mountain.Mountain.Words.Select(word => word.Id));

        var stored = seen.With(mountain.Filling).ToStored();
        TodaysMountain.For(Day(words, known: known), 300, 120, MountainFilled.Read(stored, Today))!.Filling.Should().BeEmpty();
        MountainFilled.Read(stored, Today.AddDays(1)).Has("a").Should().BeFalse("a new day begins empty");
        MountainFilled.Read("rubbish", Today).ToStored().Should().Be("2026-03-10|");
        MountainFilled.PreferenceKey("one").Should().NotBe(MountainFilled.PreferenceKey("two"));
    }

    // ---- Practiced today

    private static MountainLayer Dots(IReadOnlyList<MountainLayer> layers, string source) => layers.Single(layer => layer.Source == source && !layer.IsKnown);

    [Fact]
    public void AnAnswerOfTheDay_RightOrWrong_OrInDailyReview_IsPractice_AndNothingElseIs()
    {
        MountainWord[] words = [Word("a"), Word("yesterday"), Word("reviewed"), Word("never")];

        var day = TodaysWords.From(words, [("a", Start), ("yesterday", Start.AddSeconds(-1)), ("another-word", Start)], [], Start, ["reviewed", "elsewhere"]);

        day.PracticedToday.Should().BeEquivalentTo("a", "reviewed");
        day.PracticedBefore.Keys.Should().Equal("yesterday");
    }

    [Theory]
    [InlineData(300, 120, true), InlineData(300, 120, false), InlineData(110, 90, true), InlineData(110, 90, false)]
    public void APracticedWord_HasAMarkInItsRing_NeitherEmptyNorFull(double width, double height, bool dark)
    {
        // Half are practiced; every sixth is known, practiced or not.
        var words = Enumerable.Range(0, width > 200 ? 12 : 150).Select(at => Word($"w{at:000}", at % 2 == 0 ? "drama" : "app", known: at % 6 == 5)).ToList();
        var practiced = words.Where((_, at) => at % 4 < 2).Select(word => (word.Id, Start.AddHours(1))).ToArray();
        var mountain = TodaysMountain.For(Day(words, practiced), width, height, null)!;

        var drawing = MountainDrawing.For(mountain.Mountain, mountain.Layout, dark);

        drawing.Marks.Sum(layer => layer.Count).Should().Be(words.Count(word => !word.IsKnown && practiced.Any(answer => answer.Id == word.Id)), "a known word stays as it is");
        drawing.Layers.Sum(layer => layer.Count).Should().Be(words.Count);
        drawing.Layers.Should().OnlyContain(layer => layer.IsRing == !layer.IsKnown && (!layer.IsKnown || layer.Opacity == 1));
        var (ring, mark) = (Dots(drawing.Layers, "drama"), Dots(drawing.Marks, "drama"));
        mark.Opacity.Should().Be(1);
        if (mountain.Layout.Spacing > 7.5)
        {
            mark.IsRing.Should().BeFalse();
            ring.Opacity.Should().Be(1);
            (mark.Circles[2] / mountain.Layout.Radius).Should().BeApproximately(0.36, 0.001);
            (ring.Circles[2] - ring.Line / 2 - mark.Circles[2]).Should().BeGreaterThanOrEqualTo(0.9, "the page shows between them");
        }
        else
        {
            // The ring itself, at full strength over the fainter one every met word has.
            (ring.Opacity, mark.Line, mark.Circles[2]).Should().Be((0.5, ring.Line, ring.Circles[2]));
        }
        (drawing.CanvasCircles().Length / 12).Should().Be(words.Count + drawing.Marks.Sum(layer => layer.Count));
        drawing.CanvasLayers(source => "#" + source, "#page").Split('\n').Should().HaveCount(drawing.Layers.Count + drawing.Marks.Count);
    }

    [Fact]
    public void Marks_ComeInOnce_BeforeWhatBecameKnown_AndAnOlderStoredTextHasNone()
    {
        MountainWord[] words = [Word("b", practiced: 0) with { LastPracticedAt = Start.AddHours(2) }, Word("a", practiced: 0) with { LastPracticedAt = Start.AddHours(3) },
            Word("learned", known: true), Word("bare")];
        var day = Day(words, [("a", Start.AddHours(3)), ("b", Start.AddHours(2)), ("learned", Start.AddHours(1))], [("learned", Start.AddHours(1))]);
        var seen = MountainFilled.Read("2026-03-10|other", Today);
        var mountain = TodaysMountain.For(day, 300, 120, seen)!;
        string Marked(Mountain of) => string.Join(',', of.Words.Where(word => word.IsPracticedToday && !word.IsKnown).Select(word => word.Id));

        (string.Join(',', mountain.Marking), mountain.Filling.Single(), mountain.PracticedToday).Should().Be(("b,a", "learned", 3));
        var steps = mountain.Steps(dark: true);
        steps.Select(step => (mountain.Mountain.Words[step.Word].Id, step.IsKnown)).Should().Equal(("b", false), ("a", false), ("learned", true));
        (steps[0].Radius < steps[2].Radius, steps[2].Radius, steps[0].X).Should().Be((true, mountain.Layout.Radius, mountain.Layout.Points[steps[0].Word].X));

        (Marked(mountain.At(0, 0)), Marked(mountain.At(1, 0)), Marked(mountain.At(2, 0))).Should().Be(("", "b", "a,b"));
        mountain.At(2, 0).Known.Should().Be(0);
        mountain.At(2, 1).Should().BeSameAs(mountain.Mountain);
        Marked(mountain.At(0)).Should().Be("a,b", "a client that fills in only what became known shows every mark");

        var stored = seen.With(mountain).ToStored();
        stored.Should().Be("2026-03-10|learned,other|a,b");
        var again = TodaysMountain.For(day, 300, 120, MountainFilled.Read(stored, Today))!;
        (again.Marking.Count, again.Filling.Count).Should().Be((0, 0));
        Marked(again.Mountain).Should().Be("a,b", "the mark stays all day");
        // Known after its mark was shown: it has the mark until it fills in.
        var later = TodaysMountain.For(Day([.. words.Select(word => word.Id == "a" ? word with { IsKnown = true } : word)], [("a", Start)], [("a", Start.AddHours(5))]), 300, 120, MountainFilled.Read(stored, Today))!;
        (later.Filling.Single(), Marked(later.At(0))).Should().Be(("a", "a"));
        MountainFilled.Read(stored, Today.AddDays(1)).HasMark("a").Should().BeFalse();
        MountainFilled.Read(seen.With(["x"]).ToStored(), Today).Has("x").Should().BeTrue();
    }

    [Fact]
    public void InTheLibrary_TodaysLitWordsHaveTheSameMark_AndNoOtherOrderOrLightHas()
    {
        string[] sources = ["drama", "app"];
        var words = Enumerable.Range(0, 2000).Select(at => Word($"w{at:0000}", sources[at % 2], known: at % 3 == 0) with { LastPracticedAt = Start.AddHours(1), Attempts = 1 }).ToList();
        var mountain = Mountain.BySource(words);
        var layout = MountainLayout.For(2000, 350, 300, 44);
        string[] today = ["w0001", "w0003", "w0200", "w0500"];
        var light = MountainLight.These(today, ["w0001", "w0003", "w1999"]);

        mountain.PracticedToday(light).Should().Be(2);
        var (plain, marked) = (MountainDrawing.For(mountain, layout, dark: false, MountainLight.These(today)), MountainDrawing.For(mountain, layout, dark: false, light));
        marked.Marks.Should().BeEmpty("the raised words have theirs with them");
        marked.Layers.Select(layer => layer.Opacity).Should().Equal(plain.Layers.Select(layer => layer.Opacity));
        // w0001 alone: w0003 is known.
        (marked.Raised.Sum(layer => layer.Count) - plain.Raised.Sum(layer => layer.Count)).Should().Be(1);
        marked.Raised.Should().Contain(layer => layer.Source == "app" && !layer.IsPage && !layer.IsKnown && !layer.IsRing && layer.Circles[2] < 3);
        foreach (var other in new[] { null, MountainLight.NotKnown, MountainLight.Of("drama") })
            (MountainDrawing.For(mountain, layout, dark: false, other) is { Marks.Count: 0, Raised.Count: 0 }).Should().BeTrue();

        // A few words in all are not raised and have the mark where they stand.
        var few = Mountain.ByPractice([.. words.Take(12)]);
        MountainDrawing.For(few, MountainLayout.For(12, 300, 120, 44), dark: true, MountainLight.These(["w0001", "w0002"], ["w0001"])).Marks.Sum(layer => layer.Count).Should().Be(1);
    }

    // ---- Text

    [Fact]
    public void ItSaysItsWords_AndHowManyAreShown()
    {
        MountainText Text(string culture) => new(key => AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))!, CultureInfo.GetCultureInfo(culture));
        var twelve = TodaysMountain.For(Day(Enumerable.Range(0, 12).Select(at => Word($"w{at}", known: at == 0)).ToList()), 300, 120, null)!;
        Text("en-US").SpokenToday(twelve).Should().Be("Today's words, 12 met, 1 known. Open your mountain.");
        Text("en-US").Part(twelve).Should().BeNull();
        TodaysMountain Practiced(int count, int met) => TodaysMountain.For(Day(Enumerable.Range(0, met).Select(at => Word($"w{at}", known: at == 0)).ToList(),
            [.. Enumerable.Range(0, count).Select(at => ($"w{at}", Start))]), 300, 120, null)!;
        Text("en-US").SpokenToday(Practiced(8, 12)).Should().Be("Today's words, 12 met, 8 practiced today, 1 known. Open your mountain.");
        Text("ko-KR").SpokenToday(Practiced(8, 12)).Should().Be("오늘의 단어, 만난 단어 12개, 오늘 연습한 단어 8개, 아는 단어 1개. 나의 산 열기.");
        var lit = Practiced(8, 12);
        Text("en-US").TodayLit(lit.Mountain, lit.Light).Should().Be("Today's words. 12 words met, 8 practiced today, 1 known.");
        Text("ko-KR").TodayLit(lit.Mountain, lit.Light).Should().Be("오늘의 단어. 만난 단어 12개, 오늘 연습한 단어 8개, 아는 단어 1개.");
        lit = Practiced(1, 1);
        Text("en-US").TodayLit(lit.Mountain, lit.Light).Should().Be("Today's words. 1 word met, 1 practiced today, 1 known.");
        Text("en-US").TodayLit(twelve.Mountain, twelve.Light).Should().Be("Today's words. 12 words met, 1 known.");
        twelve.Mountain.Count(twelve.Light).Should().Be((12, 1));
        Text("en-US").TodayLit(twelve.Mountain, twelve.Light).Should().Be("Today's words. 12 words met, 1 known.");
        Text("ko-KR").TodayLit(twelve.Mountain, twelve.Light).Should().StartWith("오늘의 단어. ");

        var many = TodaysMountain.For(Day(Enumerable.Range(0, 1640).Select(at => Word($"w{at}")).ToList()), 120, 60, null)!;
        var shown = many.Mountain.Met;
        Text("en-US").Part(many).Should().Be($"{shown} of 1,640");
        Text("ko-KR").Part(many).Should().Be($"1,640개 중 {shown}개");
        Text("en-US").SpokenToday(TodaysMountain.For(Day(Enumerable.Range(0, 1640).Select(at => Word($"w{at}")).ToList(), [("w3", Start)]), 120, 60, null)!)
            .Should().Be($"Today's words, 1,640 met, 1 practiced today, 0 known. Showing {shown} of them. Open your mountain.");
        Text("en-US").SpokenToday(many).Should().Be($"Today's words, 1,640 met, 0 known. Showing {shown} of them. Open your mountain.");
        Mountain.BySource(Enumerable.Range(0, 1640).Select(at => Word($"w{at}")).ToList()).Count(many.Light).Met.Should().Be(1640, "the Library lights them all");
    }
}
