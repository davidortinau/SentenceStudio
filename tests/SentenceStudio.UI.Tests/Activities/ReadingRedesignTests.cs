using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Models;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Reading;
using ReadingPage = SentenceStudio.WebUI.Pages.Reading;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// The web and MAUI Reading page as the native iOS one draws it (backport "Reading redesign"):
/// the transcript's scenes, speakers and paragraphs, a current line that follows the audio,
/// playing from a speaker or a paragraph, line by line, translations on request, the word panel,
/// the text size and the speed. The page runs over real repositories with the app's own player.
/// </summary>
public sealed class ReadingRedesignTests
{
    private const string Dialogue =
        "##Scene 1 · At the café\n"
        + "민지: 저기요, 혹시 이 카메라 주인이세요?\n"
        + "준호: 아, 네! 제 거예요. 정말 감사합니다.\n"
        + "민지: 의자 밑에 있었어요.\n"
        + "\n"
        + "## Scene 2\n"
        + "준호: 그럼 같이 한 장 찍을까요?";

    private const string Prose =
        "바다가 파래요. 하늘도 맑아요.\n\n"
        + "우리는 해변을 걸었어요. 바람이 시원했어요.";

    [Fact]
    public async Task AScript_ShowsScenesAndSpeakersAsStructure_WithoutTheRawMarks()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue, ("카메라", "camera"));

        var text = reading.Text();
        text.Should().Contain("Scene 1 · At the café").And.Contain("Scene 2");
        text.Should().NotContain("##").And.NotContain("민지:").And.NotContain("준호:");
        reading.Attribute("reading-block-1-label", "aria-label").Should().Be("민지, Play from here");
        reading.Attribute("reading-block-2-label", "aria-label").Should().Be("준호, Play from here");
        reading.Has("reading-block-0-label").Should().BeFalse("a scene title is a label, not a line");
        reading.Attribute("reading-subtitle", "data-testid").Should().NotBeNull();
        text.Should().Contain("2 scenes").And.Contain("4 lines").And.Contain("1 of your words");
        // The resource's own word is marked in the text.
        reading.Class(reading.WordId("카메라")).Should().Contain("reading-word--vocab");
    }

    [Fact]
    public async Task Prose_IsParagraphsWithAPlayMark_AndCountsItsSentences()
    {
        await using var reading = await ReadingSession.OpenAsync(Prose);

        reading.Has("reading-block-0-play").Should().BeTrue();
        reading.Has("reading-block-1-play").Should().BeTrue();
        reading.Has("reading-block-0-label").Should().BeFalse();
        reading.Text().Should().Contain("4 sentences");
    }

    [Fact]
    public async Task APlayingLine_IsFollowed_AndASpeakersNamePlaysFromTheirLine()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue);
        var timing = await reading.AttachAudioAsync();

        // Before audio plays nothing is current.
        reading.Class("reading-block-2").Should().NotContain("reading-line--current");

        await reading.ClickAsync("reading-block-2-label");

        reading.Player.Events.Should().Contain(FormattableString.Invariant($"seek:{timing.StartOf(1)}"));
        reading.Get<bool>("isAudioPlaying").Should().BeTrue();
        reading.Class("reading-block-2").Should().Contain("reading-line--current");

        // The audio reaches the next speaker's line: the mark moves with it.
        await reading.TimeAsync(timing.StartOf(1));
        await reading.TimeAsync(timing.StartOf(2) + 0.05);
        reading.Class("reading-block-3").Should().Contain("reading-line--current");
        reading.Class("reading-block-2").Should().NotContain("reading-line--current");
        reading.Text().Should().Contain("3 / 4");
    }

    [Fact]
    public async Task LineByLine_PausesAfterTheLine_PlayGoesOn_AndPreviousSaysItAgain()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue);
        var timing = await reading.AttachAudioAsync();
        await reading.ChangeAsync("reading-mode", "LineByLine");
        reading.Fixture.Preferences.Get("ReadingActivity_LineByLine", false).Should().BeTrue();

        await reading.ClickAsync("reading-play");
        await reading.TimeAsync(timing.StartOf(0));
        await reading.TimeAsync(timing.EndOf(0) + 0.01);

        reading.Get<bool>("isAudioPlaying").Should().BeFalse("the line was said");
        reading.Player.IsPlaying.Should().BeFalse();

        await reading.ClickAsync("reading-play");
        reading.Player.Events.Last(e => e.StartsWith("seek:", StringComparison.Ordinal))
            .Should().Be(FormattableString.Invariant($"seek:{timing.StartOf(1)}"), "Play goes on to the next line");

        await reading.TimeAsync(timing.StartOf(1));
        await reading.TimeAsync(timing.EndOf(1) + 0.01);
        await reading.ClickAsync("reading-previous");
        reading.Player.Events.Last(e => e.StartsWith("seek:", StringComparison.Ordinal))
            .Should().Be(FormattableString.Invariant($"seek:{timing.StartOf(1)}"), "Previous says the line again");
        reading.Get<bool>("isAudioPlaying").Should().BeTrue();
    }

    [Fact]
    public async Task ATranslation_IsShownUnderItsLine_TheTextStays_AndTheHeaderShowsOrHidesAll()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue);
        reading.TranslateEverySentence();

        await reading.ClickAsync("reading-block-2-translate");

        var line = reading.Text();
        line.Should().Contain("EN[아, 네!] EN[제 거예요.] EN[정말 감사합니다.]");
        reading.Has(reading.WordId("거예요")).Should().BeTrue("the target text is never hidden by a translation");
        reading.Attribute("reading-block-2-translate", "aria-pressed").Should().Be("true");
        reading.Fixture.Ai.Prompts.Should().ContainSingle().Which.Should().Contain("Korean sentences into English")
            .And.NotContain("준호");

        await reading.ClickAsync("reading-translations");
        reading.Attribute("reading-translations", "aria-pressed").Should().Be("true");
        reading.Text().Should().Contain("EN[그럼 같이 한 장 찍을까요?]");
        reading.Fixture.Ai.Prompts.Should().HaveCount(2);
        reading.Fixture.Ai.Prompts[1].Should().NotContain("제 거예요.", "a line already translated is not asked again");

        await reading.ClickAsync("reading-translations");
        reading.Text().Should().NotContain("EN[");
        reading.Has(reading.WordId("찍을까요")).Should().BeTrue();
    }

    [Fact]
    public async Task ATranslationThatFails_SaysSoUnderItsLine()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue);
        reading.Fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");

        await reading.ClickAsync("reading-block-1-translate");

        reading.Text().Should().Contain("Translation unavailable");
        reading.Has(reading.WordId("저기요")).Should().BeTrue();
    }

    [Fact]
    public async Task AWordOfTheResource_OpensThePanelWithItsSentenceStageAndTheVisitsLookups()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue, ("카메라", "camera"));
        reading.Text().Should().Contain("Nothing yet");

        await reading.ClickAsync(reading.WordId("카메라"));

        var text = reading.Text();
        reading.Has("reading-word-panel").Should().BeTrue();
        text.Should().Contain("camera");
        text.Should().Contain("In this text").And.Contain("저기요, 혹시 이 카메라 주인이세요?",
            "the panel shows the sentence the word is in");
        text.Should().Contain("Yours · New");
        reading.Has("reading-word-panel-save").Should().BeFalse("the word is already the learner's");
        reading.Has("reading-word-panel-hear").Should().BeTrue();
        reading.Attribute(reading.WordId("카메라"), "aria-current").Should().Be("true");
        reading.Attribute("reading-lookup-0", "aria-label").Should().Be("카메라, camera");

        // A translation asked for the line also shows under "In this text".
        reading.TranslateEverySentence();
        await reading.ClickAsync("reading-block-1-translate");
        reading.Has("reading-word-panel-context-translation").Should().BeTrue();

        await reading.ClickAsync("reading-word-panel-close");
        reading.Has("reading-word-panel").Should().BeFalse();
        reading.Has("reading-word-panel-hint").Should().BeTrue();
        // The visit's lookups still have it; choosing it shows it again without a lookup.
        await reading.ClickAsync("reading-lookup-0");
        reading.Text().Should().Contain("camera");
    }

    [Fact]
    public async Task TheVisitsLookups_ListEveryWordLookedUp_NewestFirst()
    {
        // Issue 918: the list kept only the newest four words.
        await using var reading = await ReadingSession.OpenAsync(Dialogue, ("카메라", "camera"));
        reading.Fixture.Ai.Respond = _ => "looked up";
        string[] words = ["저기요", "혹시", "카메라", "정말", "감사합니다", "의자"];

        foreach (var word in words)
            await reading.ClickAsync(reading.WordId(word));

        for (var index = 0; index < words.Length; index++)
            reading.Attribute($"reading-lookup-{index}", "aria-label").Should()
                .StartWith(words[words.Length - 1 - index] + ",", "every word of the visit is listed, newest first");
        reading.Has($"reading-lookup-{words.Length}").Should().BeFalse();

        // Looking a word up again moves it to the top without a second row.
        await reading.ClickAsync(reading.WordId("저기요"));
        reading.Attribute("reading-lookup-0", "aria-label").Should().StartWith("저기요,");
        reading.Has($"reading-lookup-{words.Length - 1}").Should().BeTrue();
        reading.Has($"reading-lookup-{words.Length}").Should().BeFalse();
    }

    [Fact]
    public async Task AnotherWord_IsLookedUpWithItsOwnSentenceAsContext_AndCanBeRemembered()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue);
        reading.Fixture.Ai.Respond = _ => "chair";

        await reading.ClickAsync(reading.WordId("의자"));

        reading.Text().Should().Contain("chair").And.Contain("의자 밑에 있었어요.");
        reading.Fixture.Ai.Prompts.Should().ContainSingle();
        reading.Has("reading-word-panel-save").Should().BeTrue();

        await reading.ClickAsync("reading-word-panel-save");

        reading.Text().Should().Contain("Yours · New");
        reading.Class(reading.WordId("의자")).Should().Contain("reading-word--vocab",
            "a word just remembered is marked as the resource's own");
    }

    [Fact]
    public async Task TextSize_StepsWithinItsRange_AndIsRemembered()
    {
        await using var reading = await ReadingSession.OpenAsync(Prose);

        await reading.ClickAsync("reading-font-larger");

        reading.Get<int>("fontSize").Should().Be(22);
        reading.Fixture.Preferences.Get("ReadingActivity_FontSize", 20.0).Should().Be(22.0);
        reading.Attribute("reading-passage", "style").Should().Contain("--reading-font-size: 22px");

        for (var step = 0; step < 20; step++)
            await reading.InvokeAsync("StepFontSize", 1);
        await reading.InvokeAsync("StateHasChanged");
        reading.Get<int>("fontSize").Should().Be(40);
        reading.Attribute("reading-font-larger", "disabled").Should().Be("True");
        reading.Attribute("reading-font-smaller", "disabled").Should().BeNull();
    }

    [Fact]
    public async Task Speed_IsAppliedToThePlayer_AndKeptForTheLinesPlayedAfter()
    {
        await using var reading = await ReadingSession.OpenAsync(Dialogue);
        await reading.AttachAudioAsync();

        await reading.ChangeAsync("reading-speed", "1.5");
        await reading.ClickAsync("reading-block-3-label");

        reading.Player.Rate.Should().Be(1.5);
        reading.Player.Events.Should().Contain("play@1.5");
        reading.Fixture.Preferences.Get("ReadingActivity_PlaybackSpeed", 1.0f).Should().Be(1.5f);
    }

    [Fact]
    public async Task ScrollingOnThroughTheText_FoldsThePlayerToPlay_AndScrollingBackShowsItAll()
    {
        await using var reading = await ReadingSession.OpenAsync(Prose);
        reading.Has("reading-next").Should().BeTrue();

        await reading.InvokeAsync("OnScrollDirectionChanged", true);
        reading.Has("reading-play").Should().BeTrue();
        reading.Has("reading-next").Should().BeFalse();
        reading.Has("reading-speed").Should().BeFalse();

        await reading.InvokeAsync("OnScrollDirectionChanged", false);
        reading.Has("reading-next").Should().BeTrue();
    }

    /// <summary>One Reading page open on a seeded resource for owner A.</summary>
    private sealed class ReadingSession : IAsyncDisposable
    {
        private ReadingSession(ActivityPageFixture fixture, ActivityPageHarness.FakeAudioFactory audio,
            int id, ReadingPage page)
        {
            Fixture = fixture;
            Audio = audio;
            Id = id;
            Page = page;
        }

        public ActivityPageFixture Fixture { get; }
        public ActivityPageHarness.FakeAudioFactory Audio { get; }
        public int Id { get; }
        public ReadingPage Page { get; }
        public ActivityPageHarness.FakePlayer Player => Audio.Players.Last();

        public static async Task<ReadingSession> OpenAsync(string transcript, params (string Target, string Native)[] words)
        {
            var audio = new ActivityPageHarness.FakeAudioFactory();
            var fixture = await ActivityPageFixture.CreateAsync(services =>
                services.AddSingleton<IAudioPlayerFactory>(audio));
            var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, words);
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var row = await db.LearningResources.SingleAsync(r => r.Id == resource.Id);
                row.Transcript = transcript;
                row.MediaType = "Story";
                await db.SaveChangesAsync();
            }
            var (id, page) = await fixture.Renderer.RenderAsync<ReadingPage>();
            await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "ResourceIdParam", resource.Id));
            await fixture.Renderer.InvokeAsync(page, "LoadResource");
            var session = new ReadingSession(fixture, audio, id, page);
            // The stack has no speech here: the background audio fails, and the text still reads.
            await session.SettleAudioAsync();
            return session;
        }

        private async Task SettleAudioAsync()
        {
            for (var wait = 0; wait < 200 && Get<bool>("isGeneratingAudio"); wait++)
                await Task.Delay(25);
            Get<bool>("isGeneratingAudio").Should().BeFalse();
        }

        /// <summary>Loads timed audio into the app's own player, as speech would.</summary>
        public async Task<ReadingTiming> AttachAudioAsync()
        {
            var transcript = Get<LearningResource>("resource").Transcript!;
            var audio = new TimestampedAudio
            {
                AudioData = [1, 2, 3],
                FullTranscript = transcript,
                Characters = SentenceStudio.Services.Speech.TimestampedSpeech.ToCharacters(
                    transcript.Select((c, i) => (c.ToString(), i * 0.1, i * 0.1 + 0.1))),
                Duration = transcript.Length * 0.1,
            };
            await InvokeAsync("AttachAudioAsync", audio);
            Get<bool>("isAudioLoaded").Should().BeTrue();
            return ReadingTiming.Build(ReadingLayout.Parse(transcript), transcript, audio.Characters);
        }

        /// <summary>The player is at <paramref name="seconds"/> and says so.</summary>
        public async Task TimeAsync(double seconds)
        {
            Player.Seek(seconds);
            await InvokeAsync("OnPlayerTimeAsync", seconds);
        }

        /// <summary>Answers every line translation request with "EN[sentence]".</summary>
        public void TranslateEverySentence() => Fixture.Ai.Respond = type =>
        {
            if (type != typeof(BulkTranslationResponse))
                return null;
            string prompt;
            lock (Fixture.Ai.Prompts)
                prompt = Fixture.Ai.Prompts[^1];
            var sentences = prompt.Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal))
                .Select(line => line[2..].TrimEnd('\r'));
            return new BulkTranslationResponse
            {
                Translations = [.. sentences.Select(sentence => new TranslationPair
                {
                    TargetLanguageTerm = sentence, NativeLanguageTerm = $"EN[{sentence}]",
                })],
            };
        };

        public T Get<T>(string member) => Members.Get<T>(Page, member);

        public Task InvokeAsync(string method, params object?[] args) =>
            Fixture.Renderer.InvokeAsync(Page, method, args);

        public Task ClickAsync(string testId) => Fixture.Renderer.ClickElementAsync(Id, "data-testid", testId);

        public Task ChangeAsync(string elementId, string value) =>
            Fixture.Renderer.ChangeElementAsync(Id, elementId, value);

        public string Text() => Fixture.Renderer.RenderedText(Id);

        public bool Has(string testId) => Fixture.Renderer.TryGetAttribute(Id, "data-testid", testId, "data-testid", out _);

        public string? Attribute(string testId, string attribute) =>
            Fixture.Renderer.TryGetAttribute(Id, "data-testid", testId, attribute, out var found)
                ? found : throw new InvalidOperationException($"No element {testId}.");

        public string Class(string testId) => Attribute(testId, "class") ?? string.Empty;

        /// <summary>The first word button whose text is <paramref name="word"/> (or starts it).</summary>
        public string WordId(string word)
        {
            var tokens = Get<List<IReadOnlyList<SentenceStudio.WebUI.Shared.Reading.ReadingToken>>>("_tokens");
            var token = tokens.SelectMany(sentence => sentence)
                .First(t => t.IsWord && t.Text.StartsWith(word, StringComparison.Ordinal));
            return token.TestId;
        }

        public ValueTask DisposeAsync() => Fixture.DisposeAsync();
    }
}
