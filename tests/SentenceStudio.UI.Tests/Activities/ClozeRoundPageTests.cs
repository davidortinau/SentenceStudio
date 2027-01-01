using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using ClozePage = SentenceStudio.WebUI.Pages.Cloze;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// A round of Cloze on the real page: what is shown, that only the first answer to a sentence is recorded, and what
/// happens when Next, leaving, the delay, a save and a sound meet.
/// </summary>
public sealed class ClozeRoundPageTests
{
    private const string Field = "cloze-text-input";

    [Fact]
    public async Task WhatIsTyped_AlsoStandsInTheBlank_WhichIsNotReadOut()
    {
        await using var cloze = await OpenAsync();

        cloze.Text().Should().Contain("Sentence 1 of 3").And.Contain("Write the missing word").And.Contain("The sea is wide.").And.NotContain("바다가");
        await cloze.TypeAsync("산");

        cloze.Texts("span", "cloze-blank").Should().Equal("산");
        cloze.Attribute("cloze-sentence", "aria-label").Should().Be("blank 넓어요.");
        cloze.Page().Should().Contain("Go Back", "the header's way back is an icon with a name");
        cloze.Has("cloze-hear").Should().BeFalse("hearing it would give the word away");
        cloze.Has("cloze-next").Should().BeFalse("only an answered sentence is gone on from");
    }

    [Fact]
    public async Task AMiss_AWrongRetype_AndARightOne_RecordExactlyOneWrongAttempt()
    {
        await using var cloze = await OpenAsync();

        await cloze.AnswerAsync("산이");
        var missed = cloze.Page();
        missed.Should().Contain("You wrote 산이.").And.Contain("Correct answer: 바다가.").And.Contain("Type the correct answer to go on.");
        cloze.Has("cloze-check").Should().BeTrue();
        cloze.Has("cloze-next").Should().BeFalse();
        cloze.Has("cloze-show-choices").Should().BeFalse();
        cloze.Attribute("cloze-sentence", "aria-label").Should().Be("바다가 넓어요.");

        await cloze.AnswerAsync("하늘이");
        cloze.Announcement().Should().Be("You wrote 하늘이. Type the correct answer to go on.");
        cloze.Has("cloze-next").Should().BeFalse();

        // Another particle is as right the second time as the first.
        await cloze.AnswerAsync("바다는");
        cloze.Has(Field).Should().BeFalse();
        cloze.Announcement().Should().Be("Correct");
        cloze.Filling().Should().BeTrue("a retyped word goes on by itself");

        var attempt = (await cloze.Fixture.RowsAsync<VocabularyLearningContext>()).Should().ContainSingle().Subject;
        (attempt.WasCorrect, attempt.UserInput, attempt.ExpectedAnswer).Should().Be((false, "산이", "바다가"));
        (await cloze.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle().Which.Accuracy.Should().Be(0);
        (await cloze.Fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle().Which.TotalAttempts.Should().Be(1);
    }

    [Fact]
    public async Task AnotherParticle_IsRight_AndTheSentencesOwnFormIsShown()
    {
        await using var cloze = await OpenAsync();

        await cloze.AnswerAsync("바다를");

        cloze.Texts("h2", "cloze-verdict").Should().Equal("Correct");
        cloze.Text().Should().Contain("In this sentence");
        cloze.Texts("div", "cloze-detail").Should().Equal("바다가");
        cloze.Filling().Should().BeTrue();
    }

    [Fact]
    public async Task AWrongChoice_IsShownInTheSentence_AndWaitsForNext()
    {
        await using var cloze = await OpenAsync(delayMs: 1);
        await cloze.ClickAsync("cloze-show-choices");
        cloze.Text().Should().Contain("Choose the missing word");

        await cloze.ChooseAsync("하늘");

        cloze.Texts("h2", "cloze-verdict").Should().Equal("The missing word is 바다가");
        cloze.Texts("div", "cloze-detail").Should().Equal("하늘 넓어요.");
        cloze.Filling().Should().BeFalse();
        cloze.Has("cloze-type-instead").Should().BeFalse();
        await Task.Delay(100);
        cloze.Text().Should().Contain("Sentence 1 of 3");

        await cloze.ClickAsync("cloze-next");
        cloze.Text().Should().Contain("Sentence 2 of 3").And.Contain("Choose the missing word", "the mode stays for the round");
        (await cloze.Fixture.RowsAsync<VocabularyLearningContext>()).Should().ContainSingle().Which.WasCorrect.Should().BeFalse();
    }

    [Fact]
    public async Task Choices_KeepTheirTextAndTheirPlace_AndNothingSaysTheAnswerBefore()
    {
        await using var cloze = await OpenAsync();
        await cloze.ClickAsync("cloze-show-choices");
        string[] Said() => [.. Enumerable.Range(0, 5).Select(at => cloze.Texts("span", $"cloze-choice-{at}-text").Single())];
        var before = Said();
        // The places that are kept for the answer are filled with letters that stand for the longest choice.
        cloze.Page().Should().NotContain("바다가 넓어요").And.NotContain("The missing word is");
        cloze.Has("cloze-hear").Should().BeFalse();

        await cloze.ChooseAsync("하늘");

        Said().Should().Equal(before);
        Enumerable.Range(0, 5).Select(at => cloze.Attribute($"cloze-choice-{at}", "aria-disabled")).Should().OnlyContain(off => off == "true");
        await cloze.ChooseAsync("바다가");
        (await cloze.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle("a choice does nothing once one is taken");
    }

    [Fact]
    public async Task ARightAnswer_GoesOnAfterTheLearnersDelay()
    {
        await using var cloze = await OpenAsync(delayMs: 40);

        await cloze.AnswerAsync("바다가");

        await cloze.UntilAsync(() => cloze.Text().Contains("Sentence 2 of 3"));
        cloze.Has(Field).Should().BeTrue();
    }

    [Fact]
    public async Task NextDuringTheDelay_GoesOnOnce()
    {
        await using var cloze = await OpenAsync(delayMs: 1000);
        await cloze.AnswerAsync("바다가");

        await cloze.ClickAsync("cloze-next");
        await Task.Delay(1300);

        cloze.Text().Should().Contain("Sentence 2 of 3", "the delay that was cut short does not go on as well");
    }

    [Fact]
    public async Task LeavingDuringTheDelay_EndsIt()
    {
        await using var cloze = await OpenAsync(delayMs: 1000);
        await cloze.AnswerAsync("바다가");

        await cloze.Fixture.Renderer.InvokeAsync(cloze.Component, "GoBack");
        await Task.Delay(1300);

        cloze.Fixture.Navigation.Visited.Should().Equal("/");
        cloze.Text().Should().Contain("Sentence 1 of 3");
        cloze.Fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task APrerender_AsksForNoSentences()
    {
        await using var fixture = await CreateAsync();
        await using var prerender = new HtmlRenderer(fixture.Services, fixture.Services.GetRequiredService<ILoggerFactory>());

        var page = await prerender.Dispatcher.InvokeAsync(async () => (await prerender.RenderComponentAsync<ClozePage>()).ToHtmlString());

        page.Should().Contain("Writing 8 sentences with your words").And.Contain("aria-busy=\"true\"");
        Regex.Match(page, @"data-testid=""cloze-loading-announcement"">([^<]*)<").Groups[1].Value.Should().BeEmpty("what a page says before it is live is not read out");
        fixture.Ai.Prompts.Should().BeEmpty();
    }

    [Fact]
    public async Task LeavingWhileSentencesAreWritten_SaysNothingWhenTheyFail()
    {
        await using var fixture = await CreateAsync();
        fixture.Ai.Hold();
        var rendering = fixture.Renderer.RenderAsync<ClozePage>();
        await fixture.Ai.Started.WaitAsync(TimeSpan.FromSeconds(10));
        fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");

        await fixture.Renderer.RemoveAsync(0);
        fixture.Ai.Release();
        await rendering.WaitAsync(TimeSpan.FromSeconds(10));

        fixture.Toasts.Should().BeEmpty();
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task EnterTwice_RecordsOneAnswer()
    {
        var store = new HeldActivities();
        await using var cloze = await OpenAsync(store: store);
        await cloze.TypeAsync("바다가");

        var first = cloze.SubmitAsync();
        await store.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // The browser sent it before the line was gone.
        await cloze.Fixture.Renderer.InvokeAsync(cloze.Component, "CheckAsync");
        store.Release.SetResult();
        await first;

        store.Saved.Should().Be(1);
        (await cloze.Fixture.RowsAsync<VocabularyLearningContext>()).Should().ContainSingle().Which.WasCorrect.Should().BeTrue();
    }

    [Fact]
    public async Task NextWhileTheAnswerIsSaved_WaitsForIt_AndAFailureIsShown()
    {
        var store = new HeldActivities { Answer = -1 };
        await using var cloze = await OpenAsync(store: store);
        await cloze.TypeAsync("바다가");
        var answering = cloze.SubmitAsync();
        await store.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var next = cloze.ClickAsync("cloze-next");
        var again = cloze.ClickAsync("cloze-next");
        cloze.Text().Should().Contain("Sentence 1 of 3");
        store.Release.SetResult();
        await Task.WhenAll(answering, next, again);

        cloze.Text().Should().Contain("Sentence 2 of 3", "two presses go on once");
        cloze.Fixture.Toasts.Should().ContainSingle(toast => toast.Type == ToastType.Error);
        store.Saved.Should().Be(1);
    }

    [Fact]
    public async Task HearingTheSentence_StopsTheCountdown_AndPlaysTheWholeSentence()
    {
        await using var cloze = await OpenAsync(delayMs: 1000);
        await cloze.AnswerAsync("바다가");

        await cloze.ClickAsync("cloze-hear");
        await Task.Delay(1300);

        cloze.Text().Should().Contain("Sentence 1 of 3", "it stays until Next");
        cloze.Filling().Should().BeFalse();
        cloze.Text().Should().NotContain("could not be played");
        cloze.Speech.SynthesisRequests.Should().ContainSingle().Which.Text.Should().Be("바다가 넓어요.");
        cloze.Js.Played.Should().ContainSingle();
        cloze.Attribute("cloze-hear", "aria-pressed").Should().Be("true");

        await cloze.ClickAsync("cloze-hear");
        cloze.Attribute("cloze-hear", "aria-pressed").Should().Be("false");
        await cloze.ClickAsync("cloze-hear");
        cloze.Speech.SynthesisCount.Should().Be(1, "the clip is kept");
    }

    [Fact]
    public async Task TypingAMissedWordAgain_DoesNotCutOffWhatIsBeingHeard()
    {
        await using var cloze = await OpenAsync(delayMs: 50);
        await cloze.AnswerAsync("산이");
        await cloze.ClickAsync("cloze-hear");
        await cloze.AnswerAsync("바다가");
        await Task.Delay(300);

        cloze.Text().Should().Contain("Sentence 1 of 3", "it stays until Next");
        cloze.Filling().Should().BeFalse();
        cloze.Attribute("cloze-hear", "aria-pressed").Should().Be("true");
    }

    [Fact]
    public async Task ASoundThatFails_SaysSo_AndNextStillGoesOn()
    {
        await using var cloze = await OpenAsync();
        cloze.Speech.Status = System.Net.HttpStatusCode.InternalServerError;
        await cloze.AnswerAsync("바다가");

        await cloze.ClickAsync("cloze-hear");
        cloze.Text().Should().Contain("The audio could not be played.");

        await cloze.ClickAsync("cloze-next");
        cloze.Text().Should().Contain("Sentence 2 of 3").And.NotContain("The audio could not be played.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GoingOnOrLeavingWhileASoundIsFetched_NeverPlaysIt(bool leaves)
    {
        await using var cloze = await OpenAsync();
        cloze.Speech.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await cloze.AnswerAsync("바다가");
        var hearing = cloze.ClickAsync("cloze-hear");
        await cloze.Speech.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await (leaves ? cloze.Fixture.Renderer.RemoveAsync(cloze.Id) : cloze.ClickAsync("cloze-next"));
        cloze.Speech.Hold.SetResult();
        await hearing.WaitAsync(TimeSpan.FromSeconds(10));

        cloze.Js.Played.Should().BeEmpty();
        cloze.Fixture.Renderer.Unhandled.Should().BeEmpty();
        (await cloze.Fixture.RowsAsync<StreamHistory>()).Should().ContainSingle("a clip that was paid for is kept");
    }

    [Fact]
    public async Task TheFinish_ListsWhatWasMissed_ThenWhatWasRight_AndAnotherRoundStartsAnew()
    {
        await using var cloze = await OpenAsync();
        await cloze.AnswerAsync("산이");
        await cloze.AnswerAsync("바다가");
        await cloze.ClickAsync("cloze-next");
        await cloze.ClickAsync("cloze-show-choices");
        await cloze.ChooseAsync("나무");
        await cloze.ClickAsync("cloze-next");
        await cloze.ClickAsync("cloze-type-instead");
        await cloze.AnswerAsync("학교에");
        await cloze.ClickAsync("cloze-next");

        var said = cloze.Text();
        said.Should().Contain("Cloze finished").And.Contain("1 of 3 right").And.Contain("바다 and 하늘 need another try.")
            .And.Contain("바다가 넓어요.").And.Contain("The sea is wide.").And.Contain("You wrote 산이")
            .And.Contain("하늘이 맑아요.").And.Contain("You chose 나무").And.Contain("1 right").And.Contain("학교에")
            .And.Contain("8 more sentences").And.NotContain("%");
        cloze.Has("cloze-finish").Should().BeTrue();

        await cloze.ClickAsync("cloze-more");
        cloze.Text().Should().Contain("Sentence 1 of 3").And.NotContain("You wrote");
        cloze.Fixture.Ai.Prompts.Should().HaveCount(2);
    }

    [Fact]
    public async Task Sam_SeesTheWord_OnlyOnceItIsAnswered()
    {
        await using var cloze = await OpenAsync();
        await cloze.TypeAsync("산이");

        var asked = Describe();
        asked.AnswerHidden.Should().BeTrue();
        asked.Items.Should().ContainSingle().Which.Label.Should().Be("______ 넓어요.");
        asked.Items[0].Detail.Should().BeNull();

        await cloze.SubmitAsync();
        var answered = Describe();
        answered.AnswerHidden.Should().BeFalse();
        (answered.Items[0].Label, answered.Items[0].Detail).Should().Be(("바다가 넓어요.", "바다가"));

        CoachScreenDescription Describe() => (CoachScreenDescription)cloze.Component.GetType()
            .GetMethod("DescribeForSam", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(cloze.Component, null)!;
    }

    private static ClozureDto Sentence(string sentence, string translation, string word, string asUsed) => new()
    {
        SentenceText = sentence, RecommendedTranslation = translation, VocabularyWord = word, VocabularyWordAsUsed = asUsed,
        VocabularyWordGuesses = [asUsed, "하늘", "구름", "나무", "산"],
    };

    private static async Task<ActivityPageFixture> CreateAsync(ActivityPageHarness.FakeSpeechHandler? speech = null, IJSRuntime? js = null, IUserActivityStore? store = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            ActivityPageFixture.WithLearnerScope(services);
            services.AddSingleton<ClozureService>();
            services.AddSingleton<StreamHistoryRepository>();
            services.AddSingleton(js ?? new ActivityPageHarness.RecordingJsRuntime());
            services.AddSingleton<IAudioPlayerFactory>(new ActivityPageHarness.FakeAudioFactory { CanPlayLocally = false });
            services.AddSingleton<ISpeechApiClient>(new SpeechApiClient((speech ?? new()).CreateClient()));
            if (store is not null)
                services.AddSingleton(store);
        });
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"), ("하늘", "sky"), ("학교", "school"), ("나무", "tree"));
        fixture.Ai.Respond = _ => new ClozureResponse
        {
            Sentences =
            [
                Sentence("바다가 넓어요.", "The sea is wide.", "바다", "바다가"),
                Sentence("하늘이 맑아요.", "The sky is clear.", "하늘", "하늘이"),
                Sentence("저는 학교에 가요.", "I go to school.", "학교", "학교에"),
            ],
        };
        return fixture;
    }

    private static async Task<OpenCloze> OpenAsync(int delayMs = 60_000, IUserActivityStore? store = null)
    {
        var speech = new ActivityPageHarness.FakeSpeechHandler();
        var js = new ActivityPageHarness.RecordingJsRuntime();
        var fixture = await CreateAsync(speech, js, store);
        var (id, page) = await fixture.Renderer.RenderAsync<ClozePage>();
        // Opening applied the learner's settings; a test's delay is shorter or longer than one can choose.
        fixture.Preferences.Set("vocab_quiz_auto_advance_duration", delayMs);
        fixture.Services.GetRequiredService<VocabularyQuizPreferences>().AutoAdvanceDuration.Should().Be(delayMs);
        return new(fixture, id, page, speech, js);
    }

    private sealed record OpenCloze(ActivityPageFixture Fixture, int Id, ClozePage Component,
        ActivityPageHarness.FakeSpeechHandler Speech, ActivityPageHarness.RecordingJsRuntime Js) : IAsyncDisposable
    {
        public string Text() => On(() => Fixture.Renderer.RenderedText(Id));
        public string Page() => On(() => Fixture.Renderer.Everything(Id));
        public bool Has(string id) => On(() => Fixture.Renderer.TryGetAttribute(Id, "id", id, "id", out _));
        public string? Attribute(string id, string name) =>
            On(() => Fixture.Renderer.TryGetAttribute(Id, "id", id, name, out var value) || Fixture.Renderer.TryGetAttribute(Id, "data-testid", id, name, out value) ? value : null);
        public List<string> Texts(string element, string testId) => On(() => Fixture.Renderer.ElementTexts(Id, element, "data-testid", id => id == testId));
        public string Announcement() => Texts("div", "cloze-announcement").Single();
        public bool Filling() => Attribute("cloze-next", "class")?.Contains("round-next-filling") == true;
        public Task ClickAsync(string id) => Fixture.Renderer.ClickElementAsync(Id, "id", id);
        public Task TypeAsync(string text) => Fixture.Renderer.TypeIntoAsync(Id, Field, text);
        public Task SubmitAsync() => Fixture.Renderer.ChangeElementAsync(Id, "cloze-text-form", null, "onsubmit");

        public async Task AnswerAsync(string text)
        {
            await TypeAsync(text);
            await SubmitAsync();
        }

        public Task ChooseAsync(string option)
        {
            var at = Enumerable.Range(0, 5).Single(i => Texts("span", $"cloze-choice-{i}-text").Single() == option);
            return Fixture.Renderer.ClickElementAsync(Id, "data-testid", $"cloze-choice-{at}");
        }

        public async Task UntilAsync(Func<bool> condition)
        {
            for (var i = 0; i < 500 && !condition(); i++)
                await Task.Delay(10);
            condition().Should().BeTrue();
        }

        private T On<T>(Func<T> read) => Fixture.Renderer.Dispatcher.InvokeAsync(read).GetAwaiter().GetResult();

        public ValueTask DisposeAsync() => Fixture.DisposeAsync();
    }

    /// <summary>Saves an activity row only when it is let go.</summary>
    private sealed class HeldActivities : IUserActivityStore
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Answer { get; init; } = 1;
        public int Saved { get; private set; }

        public async Task<int> SaveAsync(UserActivity item)
        {
            Saved++;
            Reached.TrySetResult();
            await Release.Task;
            return Answer;
        }
    }
}
