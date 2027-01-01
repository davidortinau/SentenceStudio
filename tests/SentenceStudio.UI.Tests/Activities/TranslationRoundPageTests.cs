using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using TranslationPage = SentenceStudio.WebUI.Pages.Translation;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>Translation on the real page: the start, typing and tiles, passing a sentence, and the finish.</summary>
public sealed class TranslationRoundPageTests
{
    [Fact]
    public async Task ARound_GoesFromTheStartToAFinish_ThatCountsOnlyWhatWasGraded()
    {
        await using var translation = await OpenAsync();
        translation.Texts("h2", "start-title").Should().Equal("Translate 3 sentences into Korean");
        translation.Text().Should().Contain("Words you will need").And.Contain("바다").And.Contain("sea").And.Contain("Fixture resource");
        translation.Page().Should().NotContain("바다가 파래요", "the sentence is what is asked for");
        translation.ForSam().Items.Should().BeEmpty();
        await translation.ClickAsync("start");

        translation.Text().Should().Contain("Sentence 1 of 3").And.Contain("Write it in Korean.");
        translation.Texts("h2", "prompt").Should().Equal("The sea is blue.");
        translation.ForSam().AnswerHidden.Should().BeTrue();
        translation.Fixture.Ai.Respond = _ => OpenActivity.Grade("바다가 파래요.", accuracy: 100, usedWords: "바다");
        await translation.WriteAsync("바다를 파래요.");
        translation.Texts("h2", "feedback-title").Should().Equal("One thing to change");
        translation.Texts("div", "feedback-corrected-meaning").Should().Equal(["The sea is blue."], "the activity knows better than the grader what was to be said");
        translation.ForSam().Items.Single().Detail.Should().Be("바다가 파래요.");
        await translation.ClickAsync("next");

        translation.Has("check").Should().BeFalse("an empty line can only be passed");
        await translation.ClickAsync("skip");
        translation.Text().Should().Contain("Sentence 3 of 3");
        translation.Fixture.Ai.Respond = _ => OpenActivity.Grade("하늘이 맑아요.");
        await translation.WriteAsync("하늘이 맑아요.");
        await translation.ClickAsync("next");

        translation.Texts("h2", "finish-title").Should().Equal("1 of 2 needed no change");
        translation.Texts("span", "finish-right-text").Should().Equal("하늘이 맑아요.");
        translation.Page().Should().NotContain("바다에 가요", "a skipped sentence is not counted");
        translation.Text().Should().Contain("5 new sentences").And.Contain("Same 3 again").And.Contain("Finish");
        (await translation.Fixture.RowsAsync<UserActivity>()).Select(row => (row.Activity, row.Input)).Should().BeEquivalentTo(
            [("Translation", "바다를 파래요."), ("Translation", "하늘이 맑아요.")]);
        (await translation.Fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle().Which.TotalAttempts.Should().Be(1);

        translation.Fixture.Ai.Prompts.Clear();
        await translation.ClickAsync("repeat");
        translation.Text().Should().Contain("Sentence 1 of 3").And.Contain("The sea is blue.");
        translation.Has("start").Should().BeFalse();
        translation.Fixture.Ai.Prompts.Should().BeEmpty("nothing is written again");
    }

    [Fact]
    public async Task EverySentenceSkipped_FinishesWithNothingChecked()
    {
        await using var translation = await OpenAsync(start: true);

        for (var i = 0; i < 3; i++)
            await translation.ClickAsync("skip");

        translation.Texts("h2", "finish-title").Should().Equal("Nothing was checked this time");
        translation.Has("finish-average").Should().BeFalse();
        (await translation.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    [Fact]
    public async Task ATile_GoesOnTheLine_AndComesBackOut()
    {
        await using var translation = await OpenAsync(start: true);
        await translation.ClickAsync("mode");
        translation.Text().Should().Contain("Tap the words in order.").And.Contain("Type it instead");
        var first = Tile(translation, "바다가");
        var second = Tile(translation, "파래요");

        await translation.ClickAsync(first);
        await translation.ClickAsync(second);
        translation.Line().Should().Be("바다가 파래요");
        translation.Attribute(first, "class").Should().Contain("word-chip-used");
        translation.Attribute(first, "aria-label").Should().Be("바다가, used");
        await translation.ClickAsync(first);
        translation.Line().Should().Be("파래요");
        translation.Attribute(first, "class").Should().NotContain("word-chip-used");

        await translation.TypeAsync("파래요 바다가");
        translation.Attribute(first, "class").Should().Contain("word-chip-used", "typing a word uses its tile as well");
        await translation.ClickAsync("mode");
        translation.Has("tiles").Should().BeFalse();
        translation.Line().Should().Be("파래요 바다가");
    }

    [Fact]
    public async Task AFailedGrade_KeepsTheSentence_AndOffersToPassIt()
    {
        await using var translation = await OpenAsync(start: true);
        translation.Fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");
        await translation.TypeAsync("바다가 파래요");
        translation.Has("skip").Should().BeFalse();

        await translation.SubmitAsync();

        translation.Has("notice").Should().BeTrue();
        translation.Line().Should().Be("바다가 파래요");
        translation.Has("check").Should().BeTrue();
        await translation.ClickAsync("skip");
        translation.Text().Should().Contain("Sentence 2 of 3");
        translation.Has("notice").Should().BeFalse();
        (await translation.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    [Fact]
    public async Task WhileItIsGraded_NothingElseCanBeDone_AndItIsGradedOnce()
    {
        await using var translation = await OpenAsync(start: true);
        translation.Fixture.Ai.Prompts.Clear();
        translation.Fixture.Ai.Respond = _ => OpenActivity.Grade("바다가 파래요");
        translation.Fixture.Ai.Hold();
        await translation.TypeAsync("바다가 파래요");

        var grading = translation.SubmitAsync();
        await translation.Fixture.Ai.Started;
        await translation.SubmitAsync();
        translation.Text().Should().Contain("Checking your sentence");
        translation.Line().Should().Be("바다가 파래요");
        translation.Has("skip").Should().BeFalse();
        translation.Has("mode").Should().BeFalse();
        translation.Fixture.Ai.Release();
        await grading;

        translation.Fixture.Ai.Prompts.Should().ContainSingle();
        (await translation.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle();
    }

    [Fact]
    public async Task NoSentences_SaysSo_AndGoesBack()
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        await using var translation = await OpenActivity.OpenAsync<TranslationPage>(fixture, "translation", "LoadSentences");

        translation.Texts("p", "empty").Should().Equal("No sentences available.");
        await translation.ClickAsync("back");
        fixture.Navigation.Visited.Should().Equal("/");
    }

    [Fact]
    public async Task SentencesThatCannotBeLoaded_AreAnError_NotAnEmptyActivity()
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (_, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");
        await using var translation = await OpenActivity.OpenAsync<TranslationPage>(fixture, "translation", "LoadSentences", ("FocusVocabularyIdsParam", words[0].Id));

        translation.Has("notice").Should().BeTrue();
        translation.Has("back").Should().BeTrue();
    }

    private static string Tile(OpenActivity translation, string word) =>
        Enumerable.Range(0, 2).Select(at => $"tile-{at}").Single(id => translation.Texts("button", id).Single() == word);

    private static async Task<OpenActivity> OpenAsync(bool start = false)
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (resource, words) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        fixture.Ai.Respond = _ => new TranslationResponse
        {
            Sentences =
            [
                new() { SentenceText = "바다가 파래요.", RecommendedTranslation = "The sea is blue.", TranslationVocabulary = ["바다"] },
                new() { SentenceText = "바다에 가요.", RecommendedTranslation = "I go to the sea.", TranslationVocabulary = ["바다"] },
                new() { SentenceText = "하늘이 맑아요.", RecommendedTranslation = "The sky is clear.", TranslationVocabulary = ["하늘"] },
            ],
        };
        var translation = await OpenActivity.OpenAsync<TranslationPage>(fixture, "translation", "LoadSentences",
            ("ResourceIdParam", resource.Id), ("FocusVocabularyIdsParam", words[0].Id));
        if (start)
            await translation.ClickAsync("start");
        return translation;
    }
}
