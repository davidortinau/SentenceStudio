using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// The sample sentence button of the web and MAUI quiz: on every target-language prompt, and for
/// a word with no stored sentence it has one written, saves it on the word as a suggestion and
/// shows it, in the target language only. Runs the real page in English and Korean.
/// </summary>
public sealed class VocabQuizSampleSentenceTests
{
    private const string Sentence = "물 한 병 주세요.";
    private const string Translation = "A bottle of water, please.";

    private static GeneratedExampleSentencesDto Reply => new()
    {
        Sentences = [new() { TargetSentence = $" {Sentence} ", NativeSentence = Translation, DifficultyLevel = 1 }]
    };

    private static Task<ActivityPageHarness> OpenTargetPromptQuizAsync(ScriptedAiGateway ai, string culture = "en") =>
        VocabQuizSentenceShortcutTests.OpenQuizAsync(
            culture: culture,
            configure: services => services.AddSingleton<IAiGatewayClient>(ai),
            beforeRender: h => h.Services.GetRequiredService<VocabularyQuizPreferences>()
                .DisplayDirection = "TargetToNative");

    [Theory]
    [InlineData("en", "Writing a sample sentence…", "In a sentence")]
    [InlineData("ko", "예문을 만드는 중…", "문장에서는")]
    public async Task WordWithoutSentences_HasOneWrittenSavedAndShown_InTheTargetLanguageOnly(
        string culture, string writingText, string panelHeading)
    {
        var ai = new ScriptedAiGateway { Respond = _ => Reply };
        await using var harness = await OpenTargetPromptQuizAsync(ai, culture);
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        var before = harness.Html();
        Button(before).Should().NotBeEmpty("the button is offered although the word has no stored sentence")
            .And.NotContain("disabled");
        before.Should().NotContain("id=\"quiz-sentence-hint-panel\"");

        ai.Hold();
        var tap = harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        await ai.Started.WaitAsync(TimeSpan.FromSeconds(10));

        var writing = harness.Html();
        Button(writing).Should().Contain("disabled").And.Contain("aria-busy=\"true\"");
        Panel(writing).Should().Contain("role=\"status\"").And.Contain(writingText);
        // A second tap while it is written asks for nothing more.
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");

        ai.Release();
        await tap.WaitAsync(TimeSpan.FromSeconds(10));

        var shown = harness.Html();
        Button(shown).Should().NotContain("disabled").And.Contain("aria-expanded=\"true\"");
        Panel(shown).Should().Contain(panelHeading).And.Contain(Sentence);
        shown.Should().NotContain(Translation, "the translation would give the answer away");
        ai.Prompts.Should().ContainSingle()
            .Which.Should().Contain($"\"{word.TargetLanguageTerm}\"").And.StartWith("Generate 1 example");

        var row = (await harness.WithDbAsync(db => db.ExampleSentences.AsNoTracking().ToListAsync()))
            .Should().ContainSingle().Subject;
        (row.VocabularyWordId, row.UserProfileId, row.Status, row.Source, row.TargetSentence, row.NativeSentence)
            .Should().Be((word.Id, ActivityPageHarness.OwnerA, ExampleSentenceStatus.Suggested,
                ExampleSentenceSource.AiGenerated, Sentence, Translation));

        // It is a stored sentence now: the button hides and shows it without another request.
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        harness.Html().Should().NotContain("id=\"quiz-sentence-hint-panel\"");
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        Panel(harness.Html()).Should().Contain(Sentence);
        ai.Prompts.Should().ContainSingle();
        harness.Toasts.Should().BeEmpty();
    }

    [Theory]
    [InlineData("en", "Couldn't write a sample sentence. Check your connection and try again.", "Retry")]
    [InlineData("ko", "예문을 만들지 못했습니다. 연결을 확인하고 다시 시도해 주세요.", "다시 시도")]
    public async Task WhenNoSentenceComesBack_TheFailureIsShownWithRetry_AndRetryWritesOne(
        string culture, string failureText, string retryLabel)
    {
        var ai = new ScriptedAiGateway { Respond = _ => null };
        await using var harness = await OpenTargetPromptQuizAsync(ai, culture);

        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");

        var failed = harness.Html();
        Panel(failed).Should().Contain("role=\"alert\"").And.Contain(failureText);
        failed.Should().MatchRegex($@"<button[^>]*id=""quiz-sentence-hint-retry""[^>]*>\s*{retryLabel}\s*</button>");
        Button(failed).Should().NotContain("disabled");
        (await harness.WithDbAsync(db => db.ExampleSentences.CountAsync())).Should().Be(0);

        ai.Respond = _ => Reply;
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");

        var shown = harness.Html();
        Panel(shown).Should().Contain(Sentence).And.NotContain(failureText);
        shown.Should().NotContain("id=\"quiz-sentence-hint-retry\"");
    }

    [Fact]
    public async Task ASentenceWrittenAfterTheQuizMovedOn_IsSavedForTheWord_NotShownOnTheNextQuestion()
    {
        var ai = new ScriptedAiGateway { Respond = _ => Reply };
        await using var harness = await OpenTargetPromptQuizAsync(ai);
        var first = harness.Get<VocabularyQuizItem>("currentItem").Word.Id;

        ai.Hold();
        var tap = harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        await ai.Started.WaitAsync(TimeSpan.FromSeconds(10));
        harness.Set("currentTurnInRound", 1);
        await harness.DispatchAsync("LoadCurrentItem", false);
        harness.Get<VocabularyQuizItem>("currentItem").Word.Id.Should().NotBe(first);
        Button(harness.Html()).Should().NotContain("disabled", "the next question has its own button");

        ai.Release();
        await tap.WaitAsync(TimeSpan.FromSeconds(10));

        var next = harness.Html();
        next.Should().NotContain(Sentence).And.NotContain("id=\"quiz-sentence-hint-panel\"");
        (await harness.WithDbAsync(db => db.ExampleSentences.AsNoTracking().SingleAsync()))
            .VocabularyWordId.Should().Be(first);
    }

    [Fact]
    public async Task StoredSentencesThePageDidNotLoad_AreShown_AndNoneIsWrittenOnTop()
    {
        var ai = new ScriptedAiGateway { Respond = _ => Reply };
        await using var harness = await OpenTargetPromptQuizAsync(ai);
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        // Kept after the page read the batch's sentences (as when that read failed).
        await harness.WithDbAsync(async db =>
        {
            db.ExampleSentences.Add(new ExampleSentence
            {
                VocabularyWordId = word.Id,
                UserProfileId = ActivityPageHarness.OwnerA,
                TargetSentence = "kept by the learner",
                NativeSentence = Translation,
                Status = ExampleSentenceStatus.Curated,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            return await db.SaveChangesAsync();
        });

        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");

        Panel(harness.Html()).Should().Contain("kept by the learner");
        ai.Prompts.Should().BeEmpty("the word has a sentence of its own");
        (await harness.WithDbAsync(db => db.ExampleSentences.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task AnOpenSentence_StaysAsItIsAfterARightAnswer_AndGivesItsPlaceToAMixUp()
    {
        var ai = new ScriptedAiGateway { Respond = _ => Reply };
        await using var harness = await OpenTargetPromptQuizAsync(ai);
        harness.Set("userMode", "MultipleChoice");
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        var open = Panel(harness.Html());
        open.Should().Contain("In a sentence").And.Contain(Sentence).And.Contain("aria-labelledby=\"quiz-sentence-hint-panel-label\"");

        await harness.DispatchAsync("SelectMultipleChoice", harness.Get<string>("correctAnswer"));
        var right = harness.Html();
        Panel(right).Should().Be(open, "it is the same piece before and after");
        Regex.Matches(right, Regex.Escape(Sentence)).Count.Should().Be(1);
        Button(right).Should().Contain("disabled").And.Contain("aria-expanded=\"true\"").And.Contain("aria-controls=\"quiz-sentence-hint-panel\"");

        await harness.DispatchAsync("NextItem");
        harness.Set("userMode", "MultipleChoice");
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        Panel(harness.Html()).Should().Contain(Sentence);
        var word = harness.Get<VocabularyQuizItem>("currentItem").Word;
        await harness.DispatchAsync("SelectMultipleChoice", harness.Get<List<VocabularyWord>>("distractorScope").First(other => other.Id != word.Id).NativeLanguageTerm);
        var wrong = harness.Html();
        Panel(wrong).Should().BeEmpty();
        wrong.Should().Contain("data-testid=\"quiz-mixed-up\"").And.NotContain(Sentence);
        Button(wrong).Should().Contain("aria-expanded=\"false\"");
    }

    [Fact]
    public async Task ARightAnswer_ShowsTheWordInASentence_InTheSamePiece()
    {
        var ai = new ScriptedAiGateway { Respond = _ => Reply };
        await using var harness = await OpenTargetPromptQuizAsync(ai);
        harness.Set("userMode", "MultipleChoice");
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");
        var open = Panel(harness.Html());
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");

        await harness.DispatchAsync("SelectMultipleChoice", harness.Get<string>("correctAnswer"));

        Panel(harness.Html()).Should().Be(open);
    }

    [Fact]
    public async Task ANativeLanguagePrompt_HasNoSampleSentenceButton()
    {
        var ai = new ScriptedAiGateway { Respond = _ => Reply };
        await using var harness = await VocabQuizSentenceShortcutTests.OpenQuizAsync(
            configure: services => services.AddSingleton<IAiGatewayClient>(ai));

        Button(harness.Html()).Should().BeEmpty();
        await harness.DispatchAsync("ToggleSentenceHintPanelAsync");

        ai.Prompts.Should().BeEmpty();
        harness.Html().Should().NotContain("id=\"quiz-sentence-hint-panel\"");
    }

    private static string Button(string html) =>
        Regex.Match(html, @"<button[^>]*id=""quiz-sentence-hint-button""[^>]*>").Value;

    private static string Panel(string html) =>
        Regex.Match(html, @"<(?<tag>div|section)[^>]*id=""quiz-sentence-hint-panel""[^>]*>.*?</\k<tag>>",
            RegexOptions.Singleline).Value;
}
