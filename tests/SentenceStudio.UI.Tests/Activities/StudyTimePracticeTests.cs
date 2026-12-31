using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;
using SentenceStudio.WebUI.Pages;
using SentenceStudio.WebUI.Services;
using ClozePage = SentenceStudio.WebUI.Pages.Cloze;
using TranslationPage = SentenceStudio.WebUI.Pages.Translation;
using WritingPage = SentenceStudio.WebUI.Pages.Writing;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Every activity that can be a step past the study time says when it was practiced and when a round is
/// over, so a longer study time is offered then and not before. The offer's own rules are tested with Study.
/// </summary>
public sealed class StudyTimePracticeTests
{
    [Fact]
    public async Task Cloze_OffersOverTheSummary_AfterAnAnswer()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<ClozureService>();
            // An answered sentence can be heard.
            services.AddSingleton<SentenceStudio.Data.StreamHistoryRepository>();
        });
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        fixture.Ai.Respond = _ => new ClozureResponse
        {
            Sentences = [new() { SentenceText = "바다가 넓어요.", RecommendedTranslation = "t", VocabularyWord = "바다", VocabularyWordAsUsed = "바다가", VocabularyWordGuesses = ["바다가"] }],
        };
        var (id, page) = await fixture.Renderer.RenderAsync<ClozePage>();
        var visit = await OpenedAsync(fixture, page);

        await fixture.Renderer.InvokeAsync(page, "NextAsync");
        fixture.Renderer.RenderedText(id).Should().Contain("Sentence 1 of 1", "nothing is passed without an answer");
        visit.Offer.Should().BeNull();
        await fixture.Renderer.ClickElementAsync(id, "id", "cloze-show-choices");
        await fixture.Renderer.ClickElementAsync(id, "data-testid", "cloze-choice-0");
        visit.Offer.Should().BeNull("the round is still going on");
        await fixture.Renderer.ClickElementAsync(id, "id", "cloze-next");

        visit.Offer.Should().NotBeNull();
    }

    [Fact]
    public async Task Writing_OffersOverTheFinish_AfterThreeGrades()
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        await using var writing = await OpenActivity.OpenAsync<WritingPage>(fixture, "writing", "LoadVocabulary", ("ResourceIdParam", resource.Id));
        fixture.Ai.Respond = _ => new GradeResponse { Accuracy = 90, Fluency = 90 };
        var visit = await OpenedAsync(fixture, writing.Component);

        for (var i = 0; i < 3; i++)
        {
            await fixture.Renderer.InvokeAsync(writing.Component, "ShowSummary");
            writing.Has("finish-title").Should().BeFalse("the finish comes after three sentences");
            if (i > 0)
                await writing.ClickAsync("another");
            await writing.WriteAsync("바다가 좋아요");
        }
        visit.Offer.Should().BeNull();
        await writing.ClickAsync("finish");

        visit.Offer.Should().NotBeNull();
    }

    [Fact]
    public async Task Translation_OffersOverTheSummary_AfterAGrade()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        var (_, page) = await fixture.Renderer.RenderAsync<TranslationPage>();
        fixture.Ai.Respond = type => type == typeof(TranslationResponse)
            ? new TranslationResponse { Sentences = [new() { SentenceText = "바다에 가요.", RecommendedTranslation = "I go to the sea.", TranslationVocabulary = ["바다"] }] }
            : new GradeResponse { Accuracy = 90, Fluency = 90 };
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "FocusVocabularyIdsParam", words[0].Id));
        await fixture.Renderer.InvokeAsync(page, "LoadSentences");
        await fixture.Renderer.InvokeAsync(page, "StartFromIntro");
        var visit = await OpenedAsync(fixture, page);

        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", "I go to the sea."));
        await fixture.Renderer.InvokeAsync(page, "GradeMe");
        visit.Offer.Should().BeNull();
        await fixture.Renderer.InvokeAsync(page, "NextSentence");

        visit.Offer.Should().NotBeNull();
    }

    [Fact]
    public async Task Shadowing_CountsASentenceTheLearnerPlayed_NotTheOneThatStartedByItself()
    {
        await using var harness = await ActivityPageHarness.CreateAsync(services =>
        {
            services.AddSingleton(ActivityPageHarness.Unreached<ShadowingService>());
            services.AddSingleton(ActivityPageHarness.Unreached<IProgressService>());
        });
        harness.Audio.CanPlayLocally = false;
        await harness.RenderAsync<Shadowing>();
        var sentence = new ShadowingSentence { TargetLanguageText = "안녕하세요", NativeLanguageText = "Hello" };
        harness.Set("sentences", new List<ShadowingSentence> { sentence });
        harness.Set("currentSentence", sentence);
        harness.Set("currentIndex", 0);
        harness.Set("voiceId", "voice-1");
        harness.Set("PlanItemId", "extra");
        var visit = Open(harness.Services, ActivityPageHarness.OwnerA);

        await harness.DispatchAsync("GenerateAudioForCurrent");
        harness.Get<bool>("isAudioPlaying").Should().BeTrue();
        visit.RoundOver("extra");
        visit.Offer.Should().BeNull();
        await harness.DispatchAsync("StopAudioAsync");
        await harness.DispatchAsync("PlayAsync", PlayOf(harness));
        visit.Returned();

        visit.Offer.Should().NotBeNull();
    }

    [Fact]
    public async Task TheQuiz_OffersOverTheSummary_AfterAnAnswer()
    {
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync();
        harness.Set("PlanItemId", "extra");
        var visit = Open(harness.Services, ActivityPageHarness.OwnerA);
        harness.Set("userMode", "Text");
        harness.Set("userInput", harness.Get<string>("correctAnswer"));

        await harness.DispatchAsync("CheckAnswer");
        visit.Offer.Should().BeNull("the round is still going on");
        for (var i = 0; i < 6 && !harness.Get<bool>("showSessionSummary"); i++)
            await harness.DispatchAsync("NextItem");

        harness.Get<bool>("showSessionSummary").Should().BeTrue();
        visit.Offer.Should().NotBeNull();
    }

    private static Func<Task> PlayOf(ActivityPageHarness harness) => () => harness.DispatchAsync("TogglePlayback");

    private static async Task<StudyTimeVisit> OpenedAsync(ActivityPageFixture fixture, object page)
    {
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "PlanItemId", "extra"));
        return Open(fixture.Services, ActivityPageFixture.OwnerA);
    }

    private static StudyTimeVisit Open(IServiceProvider services, string owner)
    {
        var visit = services.GetRequiredService<StudyTimeVisit>();
        visit.Open(new(owner, "Korean", "extra", PlanActivityType.Cloze, 10, 20, 30));
        return visit;
    }
}
