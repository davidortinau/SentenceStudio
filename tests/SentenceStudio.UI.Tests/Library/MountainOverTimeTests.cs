using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Theme;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;

namespace SentenceStudio.UI.Tests.Library;

/// <summary>The mountain over time and today's small mountain on the web and MAUI.</summary>
public sealed class MountainOverTimeTests
{
    private static readonly DateTime Now = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string[] Sources = ["class", "drama", "app", "reading", "unsorted"];

    /// <summary>Two hundred words in a year: dated and not, known and back again, some only by today's rule.</summary>
    private static MountainTimeline Timeline()
    {
        var words = new List<MountainPast>();
        for (var at = 0; at < 200; at++)
        {
            var met = Now.AddDays(-365 + at * 37 % 360);
            var isKnown = at % 3 == 0;
            var changes = new List<MountainChange>();
            if (at % 6 == 0)
                changes.Add(new(VocabularyStage.Learning, VocabularyStage.Known, met.AddDays(20)));
            if (at % 12 == 0)
            {
                changes.Add(new(VocabularyStage.Known, VocabularyStage.Learning, met.AddDays(41)));
                changes.Add(new(VocabularyStage.Learning, VocabularyStage.Known, met.AddDays(70)));
            }
            var source = Sources[at % 5] is "unsorted" ? null : Sources[at % 5];
            words.Add(new(new($"w{at:000}", $"말{at}", $"word {at}", source, isKnown, met, null, at % 2), at % 25 == 7 ? null : met,
                at % 9 == 0 ? met.AddDays(9) : null, null, VerificationStatus.None, [.. changes.Where(change => change.At < Now)]));
        }
        return MountainTimeline.From(new(words, Now.AddDays(-300)), TimeZoneInfo.Utc, Now)!;
    }

    private static MountainText Text()
    {
        var localize = new BlazorLocalizationService();
        localize.SetCulture("en-US");
        return new(key => localize[key], new("en-US"));
    }

    private sealed record Week(int[] Known, int[] Ringed);

    /// <summary>A week as the shared rule draws it, in the words' order.</summary>
    private static Week Shared(MountainStage stage, int week)
    {
        var placeOf = MountainFilm.Places(stage).Select((point, at) => (point, at)).ToDictionary(item => ((float)item.point.X, (float)item.point.Y), item => item.at);
        int[] Words(IEnumerable<float[]> circles) => [.. circles.SelectMany(own => own.Chunk(3)).Select(circle => placeOf[(circle[0], circle[1])]).Order()];
        var frame = stage.At(week, dark: true);
        return new(Words(frame.Words.Layers.Where(layer => layer.IsKnown).Select(layer => layer.Circles)), Words([frame.Changed]));
    }

    [Fact]
    public void TheFilm_HasEveryWeekAsTheSharedRuleDrawsIt_AndTheBrowserIsAskedTheSame()
    {
        var timeline = Timeline();
        var film = MountainFilm.From(timeline, Text());
        var stage = timeline.In(400, 320, 44);
        var (known, weeks) = (new HashSet<int>(), new List<Week>());
        for (var week = 0; week <= timeline.Last; week++)
        {
            foreach (var at in film.Turned[week])
                if (!known.Remove(at))
                    known.Add(at);
            var from = week == 0 ? 0 : film.Met[week - 1];
            var shared = Shared(stage, week);
            known.Order().Should().Equal(shared.Known, $"week {week}");
            Enumerable.Range(from, film.Met[week] - from).Except(film.Unringed[week]).Concat(film.Ringed[week]).Order().Should().Equal(shared.Ringed, $"week {week}");
            film.Known[week].Should().Be(known.Count);
            weeks.Add(shared);
        }
        film.Met[^1].Should().Be(200);
        film.Known[^1].Should().Be(timeline.Words.Count(word => word.IsKnown), "the last week is today's rule");
        film.Turned.Concat(film.Ringed).Concat(film.Unringed).Should().Contain(words => words.Length > 0);

        // tests/js/mountain-film.test.js plays this film. After a change: MOUNTAIN_FIXTURE=write dotnet test.
        var playback = new MountainPlayback(timeline);
        var times = Enumerable.Range(0, 80).Select(at => at * 0.7).Select(at => new { Seconds = at, playback.At(TimeSpan.FromSeconds(at)).Week }).ToList();
        var written = JsonSerializer.Serialize(new
        {
            Film = film, Weeks = weeks, Times = times,
            Next = Enumerable.Range(0, timeline.Last + 1).Select(week => timeline.ToMoment(week, 1)),
            Previous = Enumerable.Range(0, timeline.Last + 1).Select(week => timeline.ToMoment(week, -1)),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + "\n";
        var file = Path.Combine(Path.GetDirectoryName(Here())!, "../../fixtures/mountain/film.json");
        if (Environment.GetEnvironmentVariable("MOUNTAIN_FIXTURE") == "write")
            File.WriteAllText(file, written);
        File.ReadAllText(file).Should().Be(written);
    }

    [Fact]
    public void ASize_HasAPlaceForEachWord_AndBothModes()
    {
        var timeline = Timeline();
        var (places, spacing, dark, light) = MountainFilm.From(timeline, Text()).In(400, 320, 44);
        places.Should().HaveCount(200 * 8);
        spacing.Should().Be(timeline.In(400, 320, 44).Layout.Spacing);
        dark.Known.Should().HaveCount(5).And.OnlyContain(dot => dot.Line == 0 && dot.Opacity == 1);
        light.Met.Should().OnlyContain(dot => dot.Line > 0);
        (dark.ToCome, dark.Ring, dark.RingLine).Should().Match<(double, double, double)>(look => look.Item1 > 0 && look.Item2 > look.Item1 && look.Item3 >= 1);
    }

    [Fact]
    public async Task OverTime_TakesTheOtherViewsPlace_OnlyWhenItIsDrawn()
    {
        await using var fixture = await FixtureAsync(new Past(300));
        var (id, board) = await MountainAsync(fixture);

        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-over-time");
        Attribute(fixture, id, "mountain-over-time", "aria-pressed").Should().Be("true");
        Has(fixture, id, "mountain-source-unsorted").Should().BeTrue("the view before stands until the new one is drawn");

        var player = (MountainOverTime)fixture.Renderer.FindComponent(id, component => component is MountainOverTime)!;
        await player.Resized(400, 300);
        var browser = (Browser)fixture.Services.GetRequiredService<IJSRuntime>();
        browser.Calls.Count(call => call.Name == "load").Should().Be(1);
        await player.Resized(500, 300);
        browser.Calls.Count(call => call.Name == "load").Should().Be(1, "another size needs only the places");
        browser.Calls.Count(call => call.Name == "places").Should().Be(2);

        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-by-source");
        browser.Calls.Count(call => call.Name == "show").Should().Be(1, "the picture was only hidden");
        board.View.Should().Be(MountainView.Source);
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData(3, "You can watch your mountain grow from")]
    [InlineData(0, "You can watch your mountain grow from")]
    public async Task ANewMountain_SaysFromWhen_AndKeepsItsPicture(int days, string line)
    {
        await using var fixture = await FixtureAsync(new Past(days));
        var (id, _) = await MountainAsync(fixture);
        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-over-time");
        fixture.Renderer.RenderedText(id).Should().Contain(line);
        fixture.Renderer.FindComponent(id, component => component is MountainOverTime).Should().BeNull();
        Has(fixture, id, "mountain-picture").Should().BeTrue();
    }

    [Fact]
    public async Task AHistoryThatCannotBeRead_SaysSo_AndCanBeTriedAgain()
    {
        var past = new Past(300) { Failing = true };
        await using var fixture = await FixtureAsync(past);
        var (id, board) = await MountainAsync(fixture);
        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-over-time");
        fixture.Renderer.RenderedText(id).Should().Contain("Your history could not be read.");

        past.Failing = false;
        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-time-retry");
        board.Timeline.Should().NotBeNull();
    }

    [Fact]
    public async Task WordsThatChangeWhileTheHistoryIsRead_AreReadOnceMore_AndShown()
    {
        var past = new Past(300) { Waits = new() };
        await using var fixture = await FixtureAsync(past);
        var (id, board) = await MountainAsync(fixture);
        var opened = fixture.Renderer.ClickElementAsync(id, "id", "mountain-over-time");

        past.Add("w999");
        await fixture.Renderer.Dispatcher.InvokeAsync(board.RefreshAsync);
        past.Waits.SetResult();
        await opened;

        board.Timeline.Should().NotBeNull("the first answer was for other words");
        board.Timeline!.Words.Should().HaveCount(11);
        fixture.Renderer.FindComponent(id, component => component is MountainOverTime).Should().NotBeNull();
    }

    [Theory]
    [InlineData("en-US", "December 2026", "Dec 2026")]
    [InlineData("ko-KR", "2026년 12월", "2026년 12월")]
    public void APhone_HasAShortMonth(string culture, string month, string onAPhone)
    {
        var text = new MountainText(key => key, new(culture));
        var timeline = Timeline();
        text.Month(timeline, timeline.Last).Should().Be(month);
        text.Month(timeline, timeline.Last, isShort: true).Should().Be(onAPhone);
    }

    // ---- Today's mountain on Study

    private static readonly StudyMountain.Measures Wide = new(true, 0, 300, 700, 400, 0, 900, 900, 76, 1, []);
    private static readonly StudyMountain.Measures Phone = new(false, 0, 360, 2000, 500, 10, 366, 366, 76, 1, [new(75, 0, 28), new(190, 32, 54), new(110, 54, 76)]);

    private static TodaysWords Words(int count, params int[] becameKnown) => TodaysWords.From(
        [.. Enumerable.Range(0, count).Select(at => new MountainWord($"w{at:000}", "말", "word", "drama", becameKnown.Contains(at), Now, null, 0))],
        [], becameKnown.Select(at => ($"w{at:000}", Now.AddMinutes(at))), Now.Date);

    private static JsonElement Sent(object? value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);

    private static async Task<(ActivityPageFixture Fixture, int Id, StudyMountain Mountain, Browser Browser)> StudyAsync(
        TodaysWords? words, StudyMountain.Measures at, string? stored = null)
    {
        var browser = new Browser { Stored = stored };
        var fixture = await FixtureAsync(new Past(300), browser);
        var (id, mountain) = await fixture.Renderer.RenderAsync<StudyMountain>(Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Words"] = words, ["Owner"] = ActivityPageFixture.OwnerA, ["Day"] = DateOnly.FromDateTime(Now),
        }));
        await mountain.Measured(at);
        fixture.Renderer.Unhandled.Should().BeEmpty();
        return (fixture, id, mountain, browser);
    }

    [Fact]
    public async Task TodaysWords_StandUnderTheCards_OrBesideTheHeader_AndOnlyWhereThereIsRoom()
    {
        var (fixture, id, mountain, _) = await StudyAsync(Words(12), Wide);
        await using (fixture)
        {
            string? Name() => Attribute(fixture, id, "study-mountain", "aria-label");
            string? Place() => fixture.Renderer.TryGetAttribute(id, "data-testid", "study-mountain-place", "style", out var style) ? style : null;
            Name().Should().Be("Today's words, 12 met, 0 known. Open your mountain.");
            Place().Should().Be("left: 0px; top: 440px; width: 300px; height: 260px;", "it stands at the bottom of the column");
            Attribute(fixture, id, "study-mountain", "href").Should().Be("/library");

            await mountain.Measured(Wide with { ColumnHeight = 470 });
            Name().Should().BeNull("54 pixels are too few");

            await mountain.Measured(Phone);
            Place().Should().StartWith("left: 234px; top: 10px;");
            Attribute(fixture, id, "study-mountain", "href").Should().Be("/library/mountain");
            await mountain.Measured(Phone with { TextScale = 1.5 });
            Name().Should().BeNull("large text needs the whole row");
        }
    }

    [Fact]
    public async Task WordsThatBecameKnown_FillInOnce_AndAreKeptInTheBrowser_NotInThePreferences()
    {
        var (fixture, id, _, browser) = await StudyAsync(Words(12, 3, 7), Wide);
        await using (fixture)
        {
            var fill = browser.Calls.Where(call => call.Name == "fill").Should().ContainSingle().Subject;
            var layout = MountainLayout.For(12, 300, 260, TodaysMountain.LargestSpacing);
            Sent(fill.Args[0]).EnumerateArray().Select(step => step.GetProperty("x").GetDouble()).Should().Equal([layout.Points[3].X, layout.Points[7].X], "in the order they became known");
            browser.Calls.Should().NotContain(call => call.Name == "localStorage.setItem", "they have not filled in yet");
            await ((MountainPicture)fixture.Renderer.FindComponent(id, component => component is MountainPicture)!).Filled((int)fill.Args[^1]!);
            var kept = browser.Calls.Where(call => call.Name == "localStorage.setItem").Should().ContainSingle().Subject;
            kept.Args[1].Should().Be("2026-12-31|w003,w007");
            fixture.Preferences.Get(MountainFilled.PreferenceKey(ActivityPageFixture.OwnerA), "none").Should().Be("none", "the web's preferences are the server's");
        }

        var (again, _, _, later) = await StudyAsync(Words(12, 3, 7), Wide, stored: "2026-12-31|w003,w007");
        await using (again)
            later.Calls.Should().NotContain(call => call.Name == "fill");
    }

    [Fact]
    public async Task WordsPracticedToday_GetTheirMarkOnce_BeforeTheKnownOnesFillIn()
    {
        var words = Words(12, 3) with { PracticedToday = new HashSet<string> { "w003", "w005", "w001" } };
        var (fixture, id, _, browser) = await StudyAsync(words, Wide);
        await using (fixture)
        {
            Attribute(fixture, id, "study-mountain", "aria-label").Should().Be("Today's words, 12 met, 3 practiced today, 1 known. Open your mountain.");
            var dark = fixture.Services.GetRequiredService<ThemeService>().IsDarkMode;
            var today = ((MountainPicture)fixture.Renderer.FindComponent(id, component => component is MountainPicture)!).Coming!;
            Sent(browser.Calls.Single(call => call.Name == "show").Args[^1]).GetProperty("layers").GetArrayLength().Should().Be(0, "no mark has come in yet");
            var fill = browser.Calls.Single(call => call.Name == "fill");
            Sent(fill.Args[0]).EnumerateArray().Select(step => (step.GetProperty("x").GetDouble(), step.GetProperty("radius").GetDouble()))
                .Should().Equal(today.Steps(dark).Select(step => (step.X, step.Radius))).And.HaveCount(3);
            Sent(fill.Args[3]).GetProperty("layers").EnumerateArray().Select(layer => layer.GetProperty("path").GetString())
                .Should().Equal(MountainDrawing.For(today.Mountain, today.Layout, dark).Marks.Select(layer => layer.SvgPath())).And.NotBeEmpty();
            await ((MountainPicture)fixture.Renderer.FindComponent(id, component => component is MountainPicture)!).Filled((int)fill.Args[^1]!);
            browser.Calls.Single(call => call.Name == "localStorage.setItem").Args[1].Should().Be("2026-12-31|w003|w001,w005");
        }

        var (again, _, _, later) = await StudyAsync(words, Wide, stored: "2026-12-31|w003|w001,w005");
        await using (again)
        {
            later.Calls.Should().NotContain(call => call.Name == "fill");
            Sent(later.Calls.Single(call => call.Name == "show").Args[^1]).GetProperty("layers").GetArrayLength().Should().Be(1, "the marks are there at once");
        }
    }

    [Fact]
    public async Task AThemeThatChangesWhileMarksComeIn_SortsAnew_WhichEndsTheRun()
    {
        var (fixture, _, _, browser) = await StudyAsync(Words(12, 3) with { PracticedToday = new HashSet<string> { "w003" } }, Wide);
        await using (fixture)
        {
            var theme = fixture.Services.GetRequiredService<ThemeService>();
            await fixture.Renderer.Dispatcher.InvokeAsync(() => theme.SetModeAsync(theme.IsDarkMode ? "light" : "dark").AsTask());
            browser.Calls[^1].Name.Should().Be("sort");
        }
    }

    [Fact]
    public async Task WhoeverSignsOutWhileThePastIsRead_HasNothingMoreRead()
    {
        var past = new Past(300);
        await using var fixture = await FixtureAsync(past);
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        await fixture.Renderer.Dispatcher.InvokeAsync(board.RefreshAsync);
        past.Waits = new();
        var reading = board.ReadTimelineAsync(TimeZoneInfo.Utc, DateTime.UtcNow);
        fixture.Preferences.ActiveId = string.Empty;
        past.Waits.SetResult();

        await reading.WaitAsync(TimeSpan.FromSeconds(10));
        past.HistoryReads.Should().Be(1);
        board.IsTimelineRead.Should().BeFalse();
        board.TimelineFailed.Should().BeFalse();
    }

    [Fact]
    public async Task AFillThatEndsAfterTheSetWasChanged_KeepsItsOwnWords_AndNotTheNewOnes()
    {
        var (fixture, id, mountain, browser) = await StudyAsync(Words(12, 3, 7), Wide);
        await using (fixture)
        {
            var picture = (MountainPicture)fixture.Renderer.FindComponent(id, component => component is MountainPicture)!;
            await fixture.Renderer.Dispatcher.InvokeAsync(() => mountain.SetParametersAsync(Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Words"] = Words(20, 5), ["Owner"] = ActivityPageFixture.OwnerA, ["Day"] = DateOnly.FromDateTime(Now),
            })));
            var fills = browser.Calls.Where(call => call.Name == "fill").ToList();
            fills.Should().HaveCount(2);

            // Its end was on the way when Self study was chosen.
            await picture.Filled((int)fills[0].Args[^1]!);
            browser.Calls.Last(call => call.Name == "localStorage.setItem").Args[1].Should().Be("2026-12-31|w003,w007");
            await picture.Filled((int)fills[1].Args[^1]!);
            browser.Calls.Last(call => call.Name == "localStorage.setItem").Args[1].Should().Be("2026-12-31|w003,w005,w007");
        }
    }

    [Fact]
    public async Task ALongKoreanHeader_StillHasRoomForASmallerMountain_BesideItsShorterLines()
    {
        var at = Phone with { TextHeight = 99, Lines = [new(86, 8, 36), new(318, 50, 70), new(109, 76, 96)] };
        var (fixture, id, _, _) = await StudyAsync(Words(12), at);
        await using (fixture)
        {
            Attribute(fixture, id, "study-mountain", "aria-label").Should().StartWith("Today's words, 12 met");
            fixture.Renderer.TryGetAttribute(id, "data-testid", "study-mountain-place", "style", out var style);
            style.Should().Be("left: 286px; top: 10px; width: 80px; height: 46px;", "it stands over the long line");
        }
    }

    [Fact]
    public async Task MoreWordsThanFit_AreAPart_WhichIsSaid()
    {
        var (fixture, id, _, _) = await StudyAsync(Words(640), Phone);
        await using (fixture)
        {
            fixture.Renderer.RenderedText(id).Trim().Should().MatchRegex(@"^\d+ of 640$");
            Attribute(fixture, id, "study-mountain", "aria-label").Should().StartWith("Today's words, 640 met, 0 known. Showing ");
        }
    }

    [Fact]
    public async Task TheWordsStudyAskedFor_AreLit_AlsoWhenTheLibraryHasReadNothingYet()
    {
        await using var fixture = await FixtureAsync(new Past(300));
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        board.LightToday(["w001", "w002"], []);
        var (id, _) = await MountainAsync(fixture);
        fixture.Renderer.RenderedText(id).Should().Contain("Today's words").And.Contain("2 words met, 0 known.");
        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-show-all");
        board.Lit.Should().BeNull();
    }

    [Fact]
    public async Task AFewLitWordsAmongMany_AreSentLarger_AndNoneForASource()
    {
        var past = new Past(300);
        for (var at = 10; at < 1200; at++)
            past.Add($"w{at:000}");
        await using var fixture = await FixtureAsync(past);
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        board.LightToday(["w000", "w300"], ["w300"]);
        var (id, _) = await MountainAsync(fixture);
        var browser = (Browser)fixture.Services.GetRequiredService<IJSRuntime>();

        var raised = JsonSerializer.SerializeToElement(browser.Calls.Single(call => call.Name == "show").Args[6], JsonSerializerOptions.Web);
        var layout = MountainLayout.For(1200, 400, 300, 44);
        var drawn = MountainDrawing.RaisedOf(board.Mountain!, layout, fixture.Services.GetRequiredService<ThemeService>().IsDarkMode, board.Light);
        raised.GetProperty("layers").EnumerateArray().Select(layer => layer.GetProperty("path").GetString()).Should().Equal(drawn.Select(layer => layer.SvgPath()));
        drawn.Should().HaveCount(3, "the page's discs, the two rings, and the mark of the one practiced today");
        fixture.Renderer.RenderedText(id).Should().Contain("2 words met, 1 practiced today, 0 known.");
        raised.GetProperty("layers")[0].GetProperty("color").ValueKind.Should().Be(JsonValueKind.Null, "the first is the page's colour");
        // The ring of a picked word goes around the larger one, which the rim can have moved in.
        var discs = drawn.Where(layer => layer.IsPage).SelectMany(layer => layer.Circles.Chunk(3)).ToList();
        raised.GetProperty("words").EnumerateArray().Should().HaveCount(2).And.OnlyContain(word => discs.Any(disc =>
            Math.Abs(disc[0] - word.GetProperty("x").GetDouble()) < 0.01 && Math.Abs(disc[1] - word.GetProperty("y").GetDouble()) < 0.01));

        await fixture.Renderer.ClickElementAsync(id, "id", "mountain-source-unsorted");
        var style = browser.Calls.Last(call => call.Name is "style" or "sort");
        JsonSerializer.SerializeToElement(style.Args[^1], JsonSerializerOptions.Web).GetProperty("layers").GetArrayLength().Should().Be(0);
    }

    // ---- Fixture

    private static async Task<ActivityPageFixture> FixtureAsync(Past past, Browser? browser = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<IThemePreferenceStore, Settings.SettingsPageFixture.NothingStored>();
            services.AddSingleton<ThemeService>();
            services.AddSingleton<IJSRuntime>(browser ?? new Browser());
            services.AddSingleton<IMountainWordStore>(past);
            services.AddSingleton<IMountainHistoryStore>(past);
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture("en");
        return fixture;
    }

    private static async Task<(int Id, MountainBoard Board)> MountainAsync(ActivityPageFixture fixture)
    {
        var board = fixture.Services.GetRequiredService<MountainBoard>();
        await fixture.Renderer.Dispatcher.InvokeAsync(board.RefreshAsync);
        var (id, _) = await fixture.Renderer.RenderAsync<YourMountain>();
        await ((MountainPicture)fixture.Renderer.FindComponent(id, component => component is MountainPicture)!).Resized(400, 300);
        fixture.Renderer.Unhandled.Should().BeEmpty();
        return (id, board);
    }

    private static bool Has(ActivityPageFixture fixture, int id, string element) => fixture.Renderer.TryGetAttribute(id, "id", element, "id", out _);

    private static string? Attribute(ActivityPageFixture fixture, int id, string element, string attribute) =>
        fixture.Renderer.TryGetAttribute(id, "id", element, attribute, out var found) ? found : null;

    private static string Here([CallerFilePath] string path = "") => path;

    /// <summary>Ten words, the first met so many days ago and the last today.</summary>
    private sealed class Past(int days) : IMountainWordStore, IMountainHistoryStore
    {
        public bool Failing { get; set; }
        public int HistoryReads { get; private set; }
        public TaskCompletionSource? Waits { get; set; }
        public void Add(string id) => _words.Add(new(id, "말", "word", null, false, DateTime.UtcNow, null, 0));

        private readonly List<MountainWord> _words = [.. Enumerable.Range(0, 10).Select(at =>
            new MountainWord($"w{at:000}", "말", "word", null, false, DateTime.UtcNow.AddDays(-days * (9 - at) / 9.0), null, 0))];

        public Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(string userProfileId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MountainWord>>([.. _words]);

        public async Task<MountainHistory> GetMountainHistoryAsync(string userProfileId, CancellationToken cancellationToken = default)
        {
            HistoryReads++;
            var words = _words.ToList();
            await Task.Yield();
            if (Waits is not null)
                await Waits.Task;
            return Failing ? throw new InvalidOperationException("no database")
                : new([.. words.Select(word => new MountainPast(word, word.AddedAt, null, null, VerificationStatus.None, []))], null);
        }
    }

#pragma warning disable BL0016 // A fake of the runtime itself.
    /// <summary>A browser that takes every call and keeps what it was sent.</summary>
    private sealed class Browser : IJSRuntime, IJSObjectReference
    {
        public string? Stored { get; init; }
        public List<(string Name, object?[] Args)> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            return ValueTask.FromResult(identifier switch
            {
                "import" or "create" or "watch" => (TValue)(object)this,
                "localStorage.getItem" => (TValue)(object)Stored!,
                _ => default!,
            });
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
#pragma warning restore BL0016
}
