using System.Globalization;
using System.Runtime.InteropServices;
using FluentAssertions;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services.Progress;

public sealed class MountainTests
{
    private const double Width = 500, Height = 396;
    private static readonly DateTime Day = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private static MountainWord Word(string id, string? source = null, bool known = false, int attempts = 0, int? practiced = null,
        int? added = 0, string meaning = "meaning") => new(id, "단어" + id, meaning, source, known,
            added is { } a ? Day.AddDays(a) : null, practiced is { } p ? Day.AddDays(p) : null, attempts);

    /// <summary>Words of every source, some known, some never practiced, in a shuffled order.</summary>
    private static List<MountainWord> Many(int count, int seed = 1)
    {
        var random = new Random(seed);
        string?[] sources = [.. WordSources.All, null];
        return Enumerable.Range(0, count).Select(at => Word($"w{at:00000}", sources[at % 10 % 7], known: at % 3 == 0,
            attempts: at % 4, practiced: at % 4 == 0 ? null : -(at % 50), added: -(at % 300))).OrderBy(_ => random.Next()).ToList();
    }

    // ---- Words

    [Fact]
    public void AWord_IsPutTogetherFromItsRows_InTheLearnersMode()
    {
        MountainWords.Word[] words = [new("marked", " 사과 ", "apple", Day.ToLocalTime()), new("looked-up", "배", null, DateTime.MinValue), new("none", null, "x", DateTime.MaxValue)];
        MountainWords.Practice[] practice = [new("marked", VerificationStatus.Confirmed, 0.1f, 0, 2, Day),
            new("looked-up", VerificationStatus.None, 0, 0, 0, Day), new("another-language", VerificationStatus.None, 1, 9, 9, Day)];
        WordSources.Resource[] resources = [new("film", null, "Video", false, Day), new("list", null, "Vocabulary List", false, Day.AddDays(-1))];
        (string, string)[] links = [("marked", "list"), ("marked", "film"), ("looked-up", "gone")];

        var learner = MountainWords.From(words, practice, resources, links, LearningMode.LearnerLed);

        learner.Should().Equal(new MountainWord("marked", "사과", "apple", "drama", true, Day, Day, 2),
            new MountainWord("looked-up", "배", "", null, false, null, null, 0), new MountainWord("none", "", "x", null, false, null, null, 0));
        // The mark counts in Learner-led only.
        MountainWords.From(words, practice, resources, links, LearningMode.PracticeLed)[0].IsKnown.Should().BeFalse();
    }

    // ---- Order

    [Fact]
    public void BySource_TheLargestIsLowest_KnownFirstInEach_AndNotSortedOnTopHoweverLarge()
    {
        var mountain = Mountain.BySource([Word("z1"), Word("z2"), Word("z3"), Word("z4", known: true), Word("b", "reading"),
            Word("c", "drama"), Word("a", "drama", known: true), Word("e", "drama", known: true), Word("d", "audio")]);

        mountain.Words.Select(word => word.Id).Should().Equal("a", "e", "c", "b", "d", "z4", "z1", "z2", "z3");
        // Reading and audio are as large as each other: the order the sources are offered in.
        mountain.Sources.Should().Equal(new MountainSource("drama", 3, 2), new("reading", 1, 0), new("audio", 1, 0), new(null, 4, 1));
        (mountain.Met, mountain.Known).Should().Be((9, 3));
    }

    [Fact]
    public void ByPractice_TheLastPracticedIsOnTop_AndTheNeverPracticedLowest_OldestFirst()
    {
        var mountain = Mountain.ByPractice([Word("new", added: 5), Word("old", added: 1), Word("undated", added: null),
            Word("today", attempts: 1, practiced: 9), Word("b", attempts: 1, practiced: 2), Word("a", attempts: 3, practiced: 2),
            Word("when", attempts: 1), Word("known", known: true, added: 3)]);

        mountain.Words.Select(word => word.Id).Should().Equal("undated", "old", "known", "new", "when", "a", "b", "today");
    }

    [Theory]
    [InlineData(0), InlineData(1), InlineData(12), InlineData(40), InlineData(1284), InlineData(4466), InlineData(20000)]
    public void TheSameWords_AlwaysGiveTheSamePicture_AndEveryWordIsDrawnOnce(int count)
    {
        var words = Many(count);
        var layout = MountainLayout.For(count, Width, Height, 44);
        foreach (var order in new Func<IReadOnlyCollection<MountainWord>, Mountain>[] { Mountain.BySource, Mountain.ByPractice })
        {
            var mountain = order(words);
            var again = order(Many(count, seed: 2));
            mountain.Words.Should().Equal(again.Words);
            mountain.Words.Select(word => word.Id).Should().OnlyHaveUniqueItems().And.HaveCount(count);
            mountain.Sources.Sum(source => source.Met).Should().Be(count);
            (mountain.Met, mountain.Known).Should().Be((count, words.Count(word => word.IsKnown)));

            foreach (var light in new[] { MountainLight.All, MountainLight.Of("drama"), MountainLight.NotKnown })
            {
                var drawing = MountainDrawing.For(mountain, layout, dark: true, light);
                drawing.Layers.Sum(layer => layer.Count).Should().Be(count);
                drawing.Layers.Count.Should().BeLessThanOrEqualTo(28);
                drawing.Layers.Where(layer => layer.IsLit).Sum(layer => layer.Count).Should().Be(mountain.Count(light).Met);
                drawing.CanvasLayers(source => source ?? "#000", "#page").Should()
                    .Be(MountainDrawing.For(again, layout, dark: true, light).CanvasLayers(source => source ?? "#000", "#page"));
            }
        }
    }

    // ---- Light

    [Fact]
    public void ALight_ChoosesASource_TheNotKnown_OrNamedWords()
    {
        var mountain = Mountain.BySource([Word("a", "drama", known: true), Word("b", "drama"), Word("c", "app"), Word("d")]);

        mountain.Count(MountainLight.All).Should().Be((4, 1));
        mountain.Count(MountainLight.Of("drama")).Should().Be((2, 1));
        mountain.Count(MountainLight.Of(null)).Should().Be((1, 0));
        mountain.Count(MountainLight.NotKnown).Should().Be((3, 0));
        mountain.Count(MountainLight.These(["a", "d", "gone"])).Should().Be((2, 1));
        mountain.Count(MountainLight.These([])).Should().Be((0, 0));
        (mountain.IndexOf("c"), mountain.IndexOf("gone")).Should().Be((2, -1));
    }

    [Fact]
    public void Stepping_GoesInTheDrawnOrder_OverLitWordsOnly_AndStaysAtTheEnds()
    {
        var mountain = Mountain.BySource([Word("a", "drama", known: true), Word("b", "drama"), Word("c", "app"), Word("d")]);

        mountain.Step(-1, 1).Should().Be(0);
        mountain.Step(-1, -1).Should().Be(3);
        mountain.Step(1, 1).Should().Be(2);
        (mountain.Step(3, 1), mountain.Step(0, -1)).Should().Be((3, 0));
        mountain.Step(0, 1, MountainLight.Of(null)).Should().Be(3);
        mountain.Step(1, -1, MountainLight.NotKnown).Should().Be(1, "the one before it is known");
        Mountain.BySource([]).Step(-1, 1).Should().Be(-1);
    }

    // ---- Drawing

    [Theory]
    [InlineData(1284, true, 0.42, 1.1)]
    [InlineData(1284, false, 0.52, 1.3)]
    public void WithRoom_MetIsARingInsideItsOwnPlace_AndKnownADot(int count, bool dark, double share, double least)
    {
        var layout = MountainLayout.For(count, Width, Height, 44);
        layout.Spacing.Should().BeGreaterThanOrEqualTo(MountainDrawing.SmallestRingSpacing);

        foreach (var layer in MountainDrawing.For(Mountain.BySource(Many(count)), layout, dark).Layers)
        {
            layer.IsRing.Should().Be(!layer.IsKnown);
            layer.Opacity.Should().Be(1);
            if (layer.IsRing)
                layer.Line.Should().Be(Math.Max(least, layout.Radius * share));
            (layer.Circles[2] + layer.Line / 2).Should().BeApproximately(layout.Radius, 0.001, "a ring and a dot are as large");
        }
    }

    [Theory]
    [InlineData(4.5, true)]
    [InlineData(4.49, false)]
    public void UnderTheSmallestRing_MetIsAFadedDot(double spacing, bool rings)
    {
        var mountain = Mountain.BySource([Word("a", "drama", known: true), Word("b", "drama")]);

        var layers = MountainDrawing.For(mountain, new(spacing, [new(10, 10), new(20, 10)]), dark: true).Layers;

        layers[0].Should().Match<MountainLayer>(layer => layer.IsKnown && !layer.IsRing && layer.Opacity == 1);
        layers[1].IsRing.Should().Be(rings);
        layers[1].Opacity.Should().Be(rings ? 1 : 0.55);
    }

    [Theory]
    [InlineData(3, true), InlineData(3, false), InlineData(6, true), InlineData(6, false)]
    public void KnownAndMet_AreToldApart_LitAndDimmed_AndNotKnownLit_IsAtFullStrength(double spacing, bool dark)
    {
        var mountain = Mountain.BySource([Word("a", "drama", known: true), Word("b", "drama"), Word("c", "app", known: true), Word("d", "app")]);
        var layout = new MountainLayout(spacing, [new(10, 10), new(20, 10), new(30, 10), new(40, 10)]);
        MountainLayer Of(MountainLight light, string source, bool known) => MountainDrawing.For(mountain, layout, dark, light).Layers
            .Single(layer => layer.Source == source && layer.IsKnown == known);

        foreach (var source in new[] { "drama", "app" })
        {
            var (known, met) = (Of(MountainLight.Of("drama"), source, true), Of(MountainLight.Of("drama"), source, false));
            (met.IsRing || known.Opacity >= met.Opacity * 1.8).Should().BeTrue();
        }
        Of(MountainLight.Of("drama"), "drama", false).Opacity.Should().BeGreaterThanOrEqualTo(2 * Of(MountainLight.Of("drama"), "app", true).Opacity);

        Of(MountainLight.NotKnown, "app", false).Should().Match<MountainLayer>(layer => layer.Opacity == 1 && layer.IsLit && layer.IsRing == spacing > 4);
        Of(MountainLight.NotKnown, "app", true).Should().Match<MountainLayer>(layer => layer.Opacity == 0.2 && !layer.IsLit && !layer.IsRing);
    }

    // ---- A few named words

    /// <summary>A mountain of 4,500 words and today's: some of each source, known and met.</summary>
    private static (Mountain Mountain, MountainLayout Layout) Large() =>
        (Mountain.BySource(Many(4500)), MountainLayout.For(4500, Width, Height, 44));

    [Theory]
    [InlineData(true), InlineData(false)]
    public void AFewNamedWords_AreRaisedOverTheOthers_EachInItsColourAndState(bool dark)
    {
        var (mountain, layout) = Large();
        layout.Spacing.Should().BeLessThan(9);
        var today = Enumerable.Range(0, 12).Select(at => mountain.Words[at * 370]).ToList();
        var light = MountainLight.These(today.Select(word => word.Id));

        var drawing = MountainDrawing.For(mountain, layout, dark, light);

        drawing.Layers.Should().BeEquivalentTo((drawing with { Raised = [] }).Layers).And.Subject.Sum(layer => layer.Count).Should().Be(4500, "the mountain under them is whole");
        var raised = drawing.Raised.Where(layer => !layer.IsPage).ToList();
        raised.Should().OnlyContain(layer => layer.IsLit && layer.Opacity == 1 && layer.IsRing == !layer.IsKnown);
        raised.SelectMany(layer => Enumerable.Repeat((layer.Source, layer.IsKnown), layer.Count))
            .Should().BeEquivalentTo(today.Select(word => (word.Source, word.IsKnown)));
        raised.Should().OnlyContain(layer => Math.Abs(layer.Circles[2] + layer.Line / 2 - 6) < 0.001);
        // Each has its disc of the page's colour under it, and a point of it shows around the word.
        drawing.Raised[0].Should().Match<MountainLayer>(layer => layer.IsPage && !layer.IsRing && layer.Opacity == 1 && layer.Circles[2] == 7);
        drawing.Raised.Where(layer => layer.IsPage).Sum(layer => layer.Count).Should().Be(12);

        var lines = drawing.CanvasLayers(source => "#" + source, "#page").Split('\n');
        lines.Should().HaveCount(drawing.Layers.Count + drawing.Raised.Count);
        lines[drawing.Layers.Count].Should().EndWith("|#page||1|0");
        (drawing.CanvasCircles().Length / 12).Should().Be(4500 + 24);
    }

    [Fact]
    public void OtherLights_ManyWords_AndLargeDots_RaiseNothing()
    {
        var (mountain, layout) = Large();
        MountainLight First(int count) => MountainLight.These(mountain.Words.Take(count).Select(word => word.Id));

        foreach (var light in new[] { null, MountainLight.All, MountainLight.NotKnown, MountainLight.Of("drama"), First(0), First(61) })
            MountainDrawing.For(mountain, layout, dark: true, light).Raised.Should().BeEmpty();
        MountainDrawing.RaisedOf(mountain, layout, dark: true, First(60)).Where(layer => layer.IsPage).Sum(layer => layer.Count).Should().Be(60);
        MountainDrawing.RaisedOf(mountain, layout with { Spacing = 9 }, dark: true, First(12)).Should().BeEmpty();
    }

    [Fact]
    public void RaisedWordsThatOverlap_LeaveAPartOfEachFree_AndStayInTheRoom()
    {
        var mountain = Mountain.BySource(Enumerable.Range(0, 4500).Select(at => Word($"w{at:0000}", "drama", known: at % 2 == 0)).ToList());
        var layout = MountainLayout.For(4500, Width, Height, 44);
        var light = MountainLight.These(mountain.Words.Take(3).Append(mountain.Words[^1]).Append(mountain.Words[2000]).Select(word => word.Id));

        var raised = MountainDrawing.RaisedOf(mountain, layout, dark: true, light);

        var drawn = raised.SelectMany((layer, turn) => layer.Circles.Chunk(3).Select(circle => (X: circle[0], Y: circle[1], R: circle[2], Turn: turn, layer.IsPage))).ToList();
        drawn.Should().OnlyContain(circle => circle.X - 7 >= -0.01 && circle.X + 7 <= Width + 0.01 && circle.Y - 7 >= -0.01 && circle.Y + 7 <= Height + 0.01);
        var words = drawn.Where(circle => !circle.IsPage).ToList();
        words.Should().HaveCount(5);
        foreach (var word in words)
        {
            // Some place on it is under none of the discs drawn after it.
            var free = Enumerable.Range(0, 72).Select(at => at * Math.PI / 36).Any(angle =>
            {
                var (x, y) = (word.X + 5.5 * Math.Cos(angle), word.Y + 5.5 * Math.Sin(angle));
                return drawn.Where(circle => circle.Turn > word.Turn).All(circle => Math.Pow(circle.X - x, 2) + Math.Pow(circle.Y - y, 2) > circle.R * circle.R);
            });
            free.Should().BeTrue();
        }
        // What does not touch shares its layers.
        raised.Count(layer => layer.IsPage).Should().Be(3);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(12)]
    public void Dimmed_StaysWhereItIs_AndKnownAndMetStayApart(double spacing)
    {
        var mountain = Mountain.BySource([Word("a", "drama", known: true), Word("b", "drama"), Word("c", "app", known: true), Word("d", "app")]);
        var layout = new MountainLayout(spacing, [new(10, 10), new(20, 10), new(30, 10), new(40, 10)]);

        var layers = MountainDrawing.For(mountain, layout, dark: false, MountainLight.Of("drama")).Layers;

        layers.Select(layer => (layer.Source, layer.IsKnown, layer.IsLit)).Should().Equal(
            ("app", true, false), ("app", false, false), ("drama", true, true), ("drama", false, true));
        layers.Select(layer => layer.Circles[0]).Should().Equal(30, 40, 10, 20);
        // Two kinds that are both dots differ by their opacity alone: at least twice.
        foreach (var one in layers)
            foreach (var other in layers.Where(other => other != one && other.IsRing == one.IsRing))
                (Math.Max(one.Opacity, other.Opacity) / Math.Min(one.Opacity, other.Opacity)).Should().BeGreaterThanOrEqualTo(2);
        layers.Where(layer => !layer.IsLit).Should().OnlyContain(layer => layer.Opacity <= 0.2);
    }

    [Fact]
    public void ALayer_IsOneSvgPath_AndTheCanvasReadsTheSameCircles()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var mountain = Mountain.BySource([Word("a", "drama", known: true), Word("b", "drama")]);
            var drawing = MountainDrawing.For(mountain, new(10, [new(10.5, 20), new(20.5, 20)]), dark: true);

            drawing.Layers[0].SvgPath().Should().Be("M6.3 20a4.2 4.2 0 1 0 8.4 0a4.2 4.2 0 1 0-8.4 0z");
            drawing.Layers[1].SvgPath().Should().Be("M17.18 20a3.32 3.32 0 1 0 6.64 0a3.32 3.32 0 1 0-6.64 0z");
            drawing.CanvasLayers(source => "#" + source, "#page").Should().Be("1|#drama||1|0\n1|#drama||1|1.764");
            MemoryMarshal.Cast<byte, float>(drawing.CanvasCircles()).ToArray().Should().Equal(10.5f, 20f, 4.2f, 20.5f, 20f, 3.318f);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // ---- Picking

    [Fact]
    public void ThereIsALens_OnlyWhereWordsAreTooCloseToTouch()
    {
        MountainLens.For(new(16, [new(50, 50)]), 0, Width, Height).Should().BeNull();
        MountainLens.For(new(15.9, [new(50, 50)]), 0, Width, Height).Should().NotBeNull();
        MountainLens.For(new(5, [new(50, 50)]), -1, Width, Height).Should().BeNull();
        MountainLens.For(new(0, []), 0, Width, Height).Should().BeNull();
    }

    [Fact]
    public void TheLens_ShowsTheMarksOfTheMountainUnderIt()
    {
        var mountain = Mountain.BySource([Word("a", attempts: 1), Word("b", attempts: 1), Word("c")]);
        int At(string id) => mountain.Words.ToList().FindIndex(word => word.Id == id);
        var lens = new MountainLens(0, 0, 0, [At("a"), At("b"), At("c")], [new(10, 10), new(40, 10), new(70, 10)]);
        foreach (var dark in new[] { true, false })
        {
            var mark = lens.Draw(mountain, dark, MountainLight.These(["a", "b"], ["b"])).Marks.Should().ContainSingle().Subject;
            mark.IsRing.Should().BeFalse();
            mark.Circles[..2].Should().Equal(40, 10);
            mark.Circles[2].Should().BeLessThan((float)MountainLens.DotRadius / 2);
            lens.Draw(mountain, dark).Marks.Should().BeEmpty("without today's words the mountain has none either");
        }
    }

    [Fact]
    public void InTheMiddleOfTheMountain_TheLensIsFullToItsRim()
    {
        var layout = MountainLayout.For(896, 480, 380, 44);
        var middle = layout.Nearest(240, 250, 24);
        var lens = MountainLens.For(layout, middle, 480, 380)!;
        // Wherever in it one looks, a word is not farther than the gap between three that touch each other.
        for (var angle = 0; angle < 360; angle += 5)
            for (var away = 0d; away <= MountainLens.Radius; away += 6)
            {
                var (x, y) = (lens.X + away * Math.Cos(angle * Math.PI / 180), lens.Y + away * Math.Sin(angle * Math.PI / 180));
                lens.Points.Min(point => Math.Sqrt(Math.Pow(point.X - x, 2) + Math.Pow(point.Y - y, 2))).Should().BeLessThan(MountainLens.DotRadius * 1.5);
            }
    }

    [Theory]
    [InlineData(1284, 500, 396)]
    [InlineData(4466, 500, 396)]
    [InlineData(4466, 361, 300)]
    [InlineData(20000, 500, 396)]
    [InlineData(1284, 300, 120)]
    public void EveryWordInALens_CanBePicked_AndTheLensStaysInTheRoom(int count, double width, double height)
    {
        var layout = MountainLayout.For(count, width, height, 44);
        for (var picked = 0; picked < count; picked += Math.Max(1, count / 97))
        {
            var lens = MountainLens.For(layout, picked, width, height)!;
            lens.Words.Should().Contain(picked).And.HaveCountGreaterThan(1).And.HaveCountLessThanOrEqualTo(25);
            if (width >= 132 && height >= 132)
            {
                lens.X.Should().BeInRange(66, width - 66);
                lens.Y.Should().BeInRange(66, height - 66);
            }
            for (var at = 0; at < lens.Words.Count; at++)
            {
                var (x, y) = (lens.Points[at].X, lens.Points[at].Y);
                // Of a word at the rim less than half can be in it: then its middle is no place in the lens.
                if (!lens.Contains(x, y))
                    continue;
                MountainLens.Pick(layout, lens, x, y).Should().Be(lens.Words[at]);
                MountainLens.Pick(layout, lens, x + 9, y - 9).Should().Be(lens.Contains(x + 9, y - 9) ? lens.Words[at]
                    : layout.Nearest(x + 9, y - 9, MountainLens.Reach));
            }
        }
    }

    [Fact]
    public void OutsideTheLens_TheMountainAnswers_AndADragNeverReadsTheLens()
    {
        var layout = MountainLayout.For(4466, Width, Height, 44);
        var lens = MountainLens.For(layout, 2000, Width, Height)!;
        var word = layout.Points[10];

        MountainLens.Pick(layout, lens, word.X, word.Y).Should().Be(10);
        MountainLens.Pick(layout, lens, 2, 2).Should().Be(-1, "nothing is within a finger's reach");
        MountainLens.Pick(layout, null, lens.X, lens.Y).Should().Be(layout.Nearest(lens.X, lens.Y, 24));
        var at = layout.Points[2000];
        lens.Contains(at.X, at.Y).Should().BeFalse("the finger is beside it");
    }

    [Fact]
    public void TheLens_AlwaysHasRings_AndKeepsTheLight()
    {
        var mountain = Mountain.BySource(Many(20000));
        var layout = MountainLayout.For(20000, Width, Height, 44);
        layout.Spacing.Should().BeLessThan(MountainDrawing.SmallestRingSpacing);
        var picked = mountain.Words.ToList().FindLastIndex(word => word.Source == "drama" && word.IsKnown);
        var lens = MountainLens.For(layout, picked, Width, Height)!;

        var layers = lens.Draw(mountain, dark: true, MountainLight.NotKnown).Layers;

        layers.Sum(layer => layer.Count).Should().Be(lens.Words.Count);
        layers.Should().OnlyContain(layer => layer.IsRing == !layer.IsKnown && layer.IsLit == !layer.IsKnown);
    }

    // ---- Practice

    [Fact]
    public void OldOnes_AreTheNotKnownPracticedLongestAgo_ThatAQuizCanAsk()
    {
        MountainWord[] words = [Word("recent", attempts: 1, practiced: 9), Word("b", attempts: 2, practiced: 1), Word("a", attempts: 2, practiced: 1),
            Word("known", known: true, attempts: 5, practiced: 0), Word("never"), Word("no-meaning", attempts: 1, practiced: 0, meaning: ""),
            Word("when", attempts: 1)];

        MountainPractice.OldOnes(words).Should().Equal("when", "a", "b", "recent");
        MountainPractice.OldOnes(words, 2).Should().Equal("when", "a");
        MountainPractice.OldOnes(Many(4466)).Should().HaveCount(10);
        MountainPractice.OldOnes([Word("never"), Word("known", known: true, attempts: 1, practiced: 0)]).Should().BeEmpty();
        words.Where(MountainPractice.CanPractice).Select(word => word.Id).Should().Equal("recent", "b", "a", "never", "when");
    }

    // ---- Text

    private static MountainText Text(string culture)
    {
        var info = CultureInfo.GetCultureInfo(culture);
        return new(key => AppResources.ResourceManager.GetString(key, info)!, info);
    }

    [Theory]
    [InlineData("en-US", 1284, 376, "Your mountain. 1,284 words met, 376 known.")]
    [InlineData("en-US", 1, 1, "Your mountain. 1 word met, 1 known.")]
    [InlineData("en-US", 0, 0, "Your mountain. 0 words met, 0 known.")]
    [InlineData("ko-KR", 1284, 376, "나의 산. 만난 단어 1,284개, 아는 단어 376개.")]
    public void TheSummary_IsOneSentence(string culture, int met, int known, string expected) =>
        Text(culture).Summary(Mountain.BySource(Enumerable.Range(0, met).Select(at => Word($"{at}", known: at < known)).ToList()))
            .Should().Be(expected);

    [Fact]
    public void ASourcesButton_SaysItsNameAndCounts()
    {
        Text("en-US").Spoken(new("drama", 430, 120)).Should().Be("Dramas and videos. 430 words met, 120 known.");
        Text("en-US").Spoken(new(null, 1, 0)).Should().Be("Not sorted. 1 word met, 0 known.");
        Text("ko-KR").Spoken(new("audio", 2, 1)).Should().Be("팟캐스트와 음악. 만난 단어 2개, 아는 단어 1개.");
        (Text("en-US").BringBack(10), Text("en-US").BringBack(1)).Should().Be(("Bring 10 old ones back up", "Bring 1 old one back up"));
    }

    [Theory]
    [InlineData(-1, "Last practiced today"), InlineData(0, "Last practiced today"), InlineData(1, "Last practiced yesterday")]
    [InlineData(2, "Last practiced 2 days ago"), InlineData(13, "Last practiced 13 days ago"), InlineData(14, "Last practiced 2 weeks ago")]
    [InlineData(60, "Last practiced 8 weeks ago"), InlineData(61, "Last practiced 2 months ago"), InlineData(153, "Last practiced 5 months ago")]
    [InlineData(729, "Last practiced 23 months ago"), InlineData(730, "Last practiced 2 years ago")]
    public void TheCard_SaysWhenInPlainWords_NeverWithANumberOfOne(int daysAgo, string expected)
    {
        var word = Word("빌리다", "class", attempts: 3, practiced: -daysAgo);

        Text("en-US").Card(word, DateOnly.FromDateTime(Day), time => time).Practiced.Should().Be(expected);
        Text("ko-KR").Card(word, DateOnly.FromDateTime(Day), time => time).Practiced.Should().NotContain("{").And.MatchRegex("연습$");
    }

    [Fact]
    public void TheCard_SaysStateAndSource_AndADayIsTheLearnersOwn()
    {
        var word = new MountainWord("a", "빌리다", "to borrow", "class", false, Day, new(2026, 3, 1, 3, 0, 0, DateTimeKind.Utc), 2);
        var chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

        // Three in the morning UTC is the evening before in St. Louis.
        Text("en-US").Card(word, new DateOnly(2026, 3, 1), time => TimeZoneInfo.ConvertTimeFromUtc(time, chicago)).Should().Be(
            new MountainCard("빌리다", "to borrow", "Met, not known yet", "Textbook or class", "Last practiced yesterday",
                "빌리다, to borrow. Met, not known yet. Textbook or class. Last practiced yesterday."));
        Text("en-US").Card(Word("b", known: true, meaning: ""), new DateOnly(2026, 3, 1), time => time).Spoken
            .Should().Be("단어b. Known. Not sorted. Not practiced yet.");
        Text("en-US").Card(Word("b", attempts: 1), new DateOnly(2026, 3, 1), time => time).Practiced.Should().Be("Practiced before");
    }

    [Fact]
    public void NotSorted_ListsTheResourcesThatCanSayIt_TheLargestFirst_AndTheWordsInNone()
    {
        MountainUnsorted.Resource Of(string id, bool smart = false) => new(id, id, "Other", smart);
        var mine = Of(SyncIds.MyWordsPrefix + "list");
        var unsorted = MountainUnsorted.From([("a", [Of("small"), Of("large")]), ("b", [Of("large"), mine]), ("c", [mine, Of("new", smart: true)]), ("d", [])]);

        unsorted.Resources.Select(resource => (resource.Id, resource.Words)).Should().Equal(("large", 2), ("small", 1));
        unsorted.WithoutResource.Should().Equal("c", "d");
    }

    [Fact]
    public void WhatStandsAboutTheMountain_GroupsItsNumbers_AndKnowsOne()
    {
        var say = Text("en");
        say.Met(1284).Should().Be(("1,284", "words met"));
        say.Met(1).Should().Be(("1", "word met"));
        say.NotKnownCount(3207).Should().Be("Not known, 3,207");
        say.WithoutResource(1).Should().Be("1 word is in no resource.");
        say.PutDone(1200, "Night Ferry").Should().Be("1,200 words are in Night Ferry now.");
        say.PutDone(1, "Night Ferry", 2).Should().Be("1 word is in Night Ferry now. 2 words could not be put in.");
    }

    [Fact]
    public void EveryLabel_IsThereInBothLanguages()
    {
        foreach (var say in new[] { Text("en-US"), Text("ko-KR") })
            new[] { say.Title, say.BySource, say.ByPractice, say.SeeList, say.NotKnown, say.PracticeIt, say.OpenWord, say.PreviousWord, say.NextWord }
                .Should().OnlyHaveUniqueItems().And.NotContainNulls();
    }
}
