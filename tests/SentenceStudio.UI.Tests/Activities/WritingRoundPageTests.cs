using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;
using WritingPage = SentenceStudio.WebUI.Pages.Writing;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Writing on the real page: a sentence, its feedback on a screen of its own, and after three a finish with all of them.
/// </summary>
public sealed class WritingRoundPageTests
{
    [Fact]
    public async Task ThreeSentences_EndInAFinishWithAllOfThem_AndRecordOneRowEach()
    {
        await using var writing = await OpenAsync();
        writing.Text().Should().Contain("Sentence 1").And.Contain("Write a sentence with any of these words");

        writing.Fixture.Ai.Respond = _ => OpenActivity.Grade("친구가 약속에 늦었어요", "My friend was late.", usedWords: "약속");
        await writing.WriteAsync("친구가 약속을 늦었어요");
        writing.Texts("h2", "feedback-title").Should().Equal("One thing to change");
        writing.Attribute("feedback-wrote", "aria-label").Should().Be("친구가 약속을 늦었어요");
        writing.Attribute("feedback-corrected", "aria-label").Should().Be("친구가 약속에 늦었어요");
        writing.Texts("div", "feedback-corrected-meaning").Should().Equal("My friend was late.");
        writing.Texts("p", "feedback-scores").Should().Equal("Accuracy 100%, fluency 90%");
        writing.Announcement().Should().StartWith("One thing to change. You wrote: 친구가 약속을 늦었어요");
        writing.Has("input").Should().BeFalse("the feedback has its own screen");
        writing.Has("finish").Should().BeFalse("the finish comes after three");

        foreach (var sentence in new[] { "책을 빌렸어요", "날씨가 좋아요" })
        {
            writing.Fixture.Ai.Respond = _ => OpenActivity.Grade(sentence);
            await writing.ClickAsync("another");
            writing.Line().Should().BeNullOrEmpty();
            await writing.WriteAsync(sentence);
            writing.Texts("h2", "feedback-title").Should().Equal("Nothing to change");
        }
        await writing.ClickAsync("finish");

        writing.Texts("h2", "finish-title").Should().Equal("You wrote 3 sentences");
        writing.Attribute("finish-change-text", "aria-label").Should().Be("친구가 약속에 늦었어요");
        writing.Texts("div", "finish-change-wrote").Should().Equal("You wrote 약속을");
        writing.Texts("span", "finish-right-text").Should().Equal("책을 빌렸어요", "날씨가 좋아요");
        (await writing.Fixture.RowsAsync<UserActivity>()).Select(row => (row.Activity, row.Input, row.Accuracy, row.Fluency)).Should().BeEquivalentTo(
        [
            ("Writer", "친구가 약속을 늦었어요", 100.0, 90.0), ("Writer", "책을 빌렸어요", 100.0, 90.0), ("Writer", "날씨가 좋아요", 100.0, 90.0),
        ]);
        (await writing.Fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle().Which.TotalAttempts.Should().Be(1);

        await writing.ClickAsync("continue");
        writing.Text().Should().Contain("Sentence 1").And.Contain("Write a sentence with any of these words");
    }

    [Fact]
    public async Task AFourthSentence_CanBeBegun_AndTheFinishIsStillThere()
    {
        await using var writing = await OpenAsync();
        for (var i = 0; i < 3; i++)
        {
            if (i > 0)
                await writing.ClickAsync("another");
            await writing.WriteAsync("책을 읽어요");
        }
        await writing.ClickAsync("another");

        writing.Text().Should().Contain("Sentence 4");
        writing.Has("finish").Should().BeTrue();
        writing.Has("translate").Should().BeFalse("there is nothing to see in English yet");
        await writing.TypeAsync("책");
        writing.Has("finish").Should().BeFalse();
        writing.Has("translate").Should().BeTrue();
    }

    [Fact]
    public async Task WhileItIsGraded_TheSentenceStays_AndIsGradedOnce()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Hold();
        await writing.TypeAsync("책을 읽어요");

        var grading = writing.SubmitAsync();
        await writing.Fixture.Ai.Started;
        writing.Line().Should().Be("책을 읽어요");
        writing.Attribute("input", "readonly").Should().Be("True");
        writing.Text().Should().Contain("Checking your sentence");
        writing.Has("translate").Should().BeFalse();
        await writing.TypeAsync("typed while grading");
        await writing.SubmitAsync();
        writing.Fixture.Ai.Release();
        await grading;

        writing.Fixture.Ai.Prompts.Should().ContainSingle();
        (await writing.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle().Which.Input.Should().Be("책을 읽어요");
        writing.Texts("div", "feedback-wrote").Should().Equal("책을 읽어요");
    }

    [Fact]
    public async Task AFailedGrade_KeepsTheSentence_RecordsNothing_AndCanBeCheckedAgain()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => throw new HttpRequestException("AI unavailable");

        await writing.WriteAsync("책을 읽어요");

        writing.Attribute("notice", "role").Should().Be("alert");
        writing.Text().Should().Contain("Error grading your sentence.");
        writing.Line().Should().Be("책을 읽어요");
        writing.Attribute("input", "readonly").Should().NotBe("True");
        (await writing.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();

        writing.Fixture.Ai.Respond = _ => OpenActivity.Grade("책을 읽어요");
        await writing.SubmitAsync();
        writing.Has("notice").Should().BeFalse();
        writing.Texts("h2", "feedback-title").Should().Equal("Nothing to change");
    }

    [Fact]
    public async Task AnOlderServersGrade_ShowsTheSuggestion_WithNothingMarked()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => new GradeResponse
        {
            Accuracy = 70, Fluency = 60, GrammarNotes = new GrammarNotes { Explanation = "Use 에.", RecommendedTranslation = "친구가 약속에 늦었어요." },
            VocabularyAnalysis = [],
        };

        await writing.WriteAsync("친구가 약속을 늦었어요");

        writing.Texts("h2", "feedback-title").Should().Equal("Compare the two");
        writing.Texts("div", "feedback-suggested").Should().Equal("친구가 약속에 늦었어요.");
        writing.Texts("p", "feedback-reason").Should().Equal("Use 에.");
        writing.Has("feedback-corrected").Should().BeFalse();
    }

    [Fact]
    public async Task TheMeaning_StandsUnderTheLine_UntilTheSentenceChanges()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => "I read a book.";
        await writing.TypeAsync("책을 읽어요");
        writing.Text().Should().Contain("See it in English");

        await writing.ClickAsync("translate");

        writing.Text().Should().Contain("In English, this says");
        writing.Texts("div", "meaning-text").Should().Equal("I read a book.");
        writing.Announcement().Should().Be("In English, this says: I read a book.");
        writing.Has("translate").Should().BeFalse("it is on screen already");
        await writing.TypeAsync("책을 읽어");
        writing.Has("meaning").Should().BeFalse();
        writing.Has("translate").Should().BeTrue();
        writing.Fixture.Toasts.Should().BeEmpty();
    }

    [Fact]
    public async Task AMeaningForASentenceThatChanged_IsNotShown()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => "I read a book.";
        writing.Fixture.Ai.Hold();
        await writing.TypeAsync("책을 읽어요");

        var translating = writing.ClickAsync("translate");
        await writing.Fixture.Ai.Started;
        await writing.TypeAsync("책을 샀어요");
        writing.Fixture.Ai.Release();
        await translating;

        writing.Has("meaning").Should().BeFalse();
        (await writing.Fixture.RowsAsync<VocabularyLookup>()).Should().ContainSingle("it was looked up all the same").Which.Text.Should().Be("책을 읽어요");
    }

    [Fact]
    public async Task AWord_GoesToTheEndOfTheLine_AndTakesTheMeaningAway()
    {
        await using var writing = await OpenAsync();
        writing.Fixture.Ai.Respond = _ => "today";
        await writing.TypeAsync("오늘 ");
        await writing.ClickAsync("translate");
        writing.Has("meaning").Should().BeTrue();

        await writing.ClickAsync("word-0");

        writing.Line().Should().Be("오늘 " + writing.Texts("button", "word-0").Single());
        writing.Has("meaning").Should().BeFalse();
    }

    [Fact]
    public async Task ASaveThatFails_SaysSoBesideTheFeedback()
    {
        await using var writing = await OpenAsync(services => services.AddSingleton<IUserActivityStore>(new RefusingActivities()));

        await writing.WriteAsync("책을 읽어요");

        writing.Texts("h2", "feedback-title").Should().Equal("Nothing to change");
        writing.Attribute("notice", "role").Should().Be("alert");
    }

    [Fact]
    public async Task Sam_SeesTheSentence_AndTheCorrectedOneOnceItIsShown()
    {
        await using var writing = await OpenAsync();
        writing.ForSam().Items.Should().BeEmpty();
        await writing.TypeAsync("약속을 늦었어요");
        writing.ForSam().Items.Should().ContainSingle().Which.Detail.Should().BeNull();

        writing.Fixture.Ai.Respond = _ => OpenActivity.Grade("약속에 늦었어요");
        await writing.SubmitAsync();

        var shown = writing.ForSam().Items.Should().ContainSingle().Subject;
        (shown.Label, shown.Detail).Should().Be(("약속을 늦었어요", "약속에 늦었어요"));
    }

    private static async Task<OpenActivity> OpenAsync(Action<IServiceCollection>? configure = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            OpenActivity.Services(services);
            configure?.Invoke(services);
        });
        var (resource, _) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("약속", "promise"), ("책", "book"), ("친구", "friend"), ("날씨", "weather"));
        fixture.Ai.Respond = _ => OpenActivity.Grade("책을 읽어요");
        return await OpenActivity.OpenAsync<WritingPage>(fixture, "writing", "LoadVocabulary", ("ResourceIdParam", resource.Id));
    }

    private sealed class RefusingActivities : IUserActivityStore
    {
        public Task<int> SaveAsync(UserActivity item) => Task.FromResult(-1);
    }
}
