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

    // ---- Text

    [Fact]
    public void ItSaysItsWords_AndHowManyAreShown()
    {
        MountainText Text(string culture) => new(key => AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))!, CultureInfo.GetCultureInfo(culture));
        var twelve = TodaysMountain.For(Day(Enumerable.Range(0, 12).Select(at => Word($"w{at}", known: at == 0)).ToList()), 300, 120, null)!;
        Text("en-US").SpokenToday(twelve).Should().Be("Today's words, 12 met, 1 known. Open your mountain.");
        Text("en-US").Part(twelve).Should().BeNull();
        twelve.Mountain.Count(twelve.Light).Should().Be((12, 1));
        Text("en-US").TodayLit(twelve.Mountain, twelve.Light).Should().Be("Today's words. 12 words met, 1 known.");
        Text("ko-KR").TodayLit(twelve.Mountain, twelve.Light).Should().StartWith("오늘의 단어. ");

        var many = TodaysMountain.For(Day(Enumerable.Range(0, 1640).Select(at => Word($"w{at}")).ToList()), 120, 60, null)!;
        var shown = many.Mountain.Met;
        Text("en-US").Part(many).Should().Be($"{shown} of 1,640");
        Text("ko-KR").Part(many).Should().Be($"1,640개 중 {shown}개");
        Text("en-US").SpokenToday(many).Should().Be($"Today's words, 1,640 met, 0 known. Showing {shown} of them. Open your mountain.");
        Mountain.BySource(Enumerable.Range(0, 1640).Select(at => Word($"w{at}")).ToList()).Count(many.Light).Met.Should().Be(1640, "the Library lights them all");
    }
}
