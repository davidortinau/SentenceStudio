using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using WritingPage = SentenceStudio.WebUI.Pages.Writing;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Backports B7/B36 (the Writing translate helper saved every AI translation as an unowned,
/// resource-less VocabularyWord) and B33 (a grade in flight could land after the learner moved
/// on, recording the wrong sentence or landing in the next session).
/// </summary>
public sealed class WritingGradeAndTranslateTests
{
    private static GradeResponse Grade(double accuracy) => new()
    {
        Accuracy = accuracy,
        Fluency = 70,
        VocabularyAnalysis = new List<VocabularyAnalysis>()
    };

    [Fact]
    public async Task Translate_AiAnswer_IsShownButNoVocabularyWordIsSaved()
    {
        await using var writing = await OpenAsync();
        var wordsBefore = (await writing.Fixture.RowsAsync<VocabularyWord>()).Count;
        writing.Fixture.Ai.Respond = _ => "the sea is blue";
        await writing.TypeAsync("바다가 파래요");

        await writing.ClickAsync("translate");

        writing.Texts("div", "meaning-text").Should().Equal("the sea is blue");
        (await writing.Fixture.RowsAsync<VocabularyWord>()).Should().HaveCount(wordsBefore,
            "a lookup is not a vocabulary word (it had no owner resource and blocked device sync)");
    }

    [Fact]
    public async Task Translate_AiFails_ShowsTranslationFailed()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");
        await writing.TypeAsync("구름");

        await writing.ClickAsync("translate");

        writing.Text().Should().Contain("Translation failed.");
        writing.Has("meaning").Should().BeFalse();
        writing.Line().Should().Be("구름");
    }

    [Fact]
    public async Task Grade_InFlight_TheFinishWaits_SoTheGradeCountsInItsOwnSession()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => Grade(80);
        for (var i = 0; i < 3; i++)
        {
            await writing.WriteAsync("문장");
            await writing.ClickAsync("another");
        }
        writing.Fixture.Ai.Hold();
        await writing.TypeAsync("넷째 문장");

        var grading = writing.SubmitAsync();
        await writing.Fixture.Ai.Started;
        await writing.Fixture.Renderer.InvokeAsync(writing.Component, "ShowSummary");
        writing.Has("finish-title").Should().BeFalse("the finish waits for the grade");
        writing.Fixture.Ai.Release();
        await grading;
        await writing.ClickAsync("finish");

        writing.Texts("h2", "finish-title").Should().Equal("You wrote 4 sentences");
        (await writing.Fixture.RowsAsync<UserActivity>()).Should().HaveCount(4);
    }

    [Fact]
    public async Task Grade_InFlightWhenTheLearnerLeaves_RecordsNothing()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => Grade(95);
        writing.Fixture.Ai.Hold();
        await writing.TypeAsync("떠나기 전에");

        var grading = writing.SubmitAsync();
        await writing.Fixture.Ai.Started;
        await writing.Fixture.Renderer.InvokeAsync(writing.Component, "GoBack");
        writing.Fixture.Ai.Release();
        await grading;

        writing.Fixture.Navigation.Visited.Should().ContainSingle();
        (await writing.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
        writing.Has("feedback").Should().BeFalse();
    }

    [Fact]
    public async Task NoActiveProfile_LoadsNothingAndGradesNothing()
    {
        await using var fixture = await ActivityPageFixture.CreateAsync();
        fixture.Preferences.ActiveId = string.Empty;
        var (_, page) = await fixture.Renderer.RenderAsync<WritingPage>();
        fixture.Toasts.Should().Contain(t => t.Text == "No active user profile. Please select a profile first.");
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", "누구?"));

        await fixture.Renderer.InvokeAsync(page, "GradeMe");
        await fixture.Renderer.InvokeAsync(page, "TranslateInput");

        fixture.Ai.Prompts.Should().BeEmpty();
        (await fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    private static async Task<OpenActivity> OpenAsync()
    {
        var fixture = await ActivityPageFixture.CreateAsync(OpenActivity.Services);
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
        return await OpenActivity.OpenAsync<WritingPage>(fixture, "writing", "LoadVocabulary", ("ResourceIdParam", resource.Id));
    }
}
