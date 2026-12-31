using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using ScenePage = SentenceStudio.WebUI.Pages.Scene;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Backports B6 (Describe a Scene scored words against whatever profile was active when the
/// grade came back, from a vocabulary list loaded for an implicit owner) and B10 (a failed AI
/// grade was saved as a 0% card and a 0% activity row).
/// </summary>
public sealed class SceneGradeRecordingTests
{
    private const string GradeFailed = "Could not grade your description. Please try again.";

    private static GradeResponse Grade(double accuracy, params string[] usedWords) => new()
    {
        Accuracy = accuracy,
        Fluency = 70,
        VocabularyAnalysis = usedWords.Select(word => new VocabularyAnalysis
        {
            DictionaryForm = word,
            UsedForm = word,
            UsageCorrect = true
        }).ToList()
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Grade_AiFailsOrReturnsNoGrade_ShowsGradeFailedAndRecordsNothing(bool fails)
    {
        await using var scene = await OpenAsync();
        scene.Fixture.Ai.Respond = _ => fails ? throw new HttpRequestException("AI unavailable") : null;

        await scene.WriteAsync("바다가 보여요");

        scene.Text().Should().Contain(GradeFailed);
        scene.Line().Should().Be("바다가 보여요");
        scene.Has("feedback").Should().BeFalse("a failed grade is not a 0% result");
        (await scene.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty("a failed grade is not a 0% activity row");
        (await scene.Fixture.RowsAsync<VocabularyProgress>()).Should().BeEmpty();
    }

    [Fact]
    public async Task Grade_RecordsTheOwnersActivityAndScoresOnlyTheOwnersWords()
    {
        List<VocabularyWord> ownerWords = [];
        await using var scene = await OpenAsync(async fixture =>
        {
            (_, ownerWords) = await fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea"));
            await fixture.SeedResourceAsync(ActivityPageFixture.OwnerB, ("하늘", "sky"));
        });
        var fixture = scene.Fixture;
        fixture.Ai.Respond = _ => Grade(85, "바다", "하늘");

        await scene.WriteAsync("바다와 하늘이 보여요");

        var activity = (await fixture.RowsAsync<UserActivity>()).Should().ContainSingle().Subject;
        activity.UserProfileId.Should().Be(ActivityPageFixture.OwnerA);
        activity.Input.Should().Be("바다와 하늘이 보여요");
        activity.Accuracy.Should().Be(85);
        var progress = (await fixture.RowsAsync<VocabularyProgress>()).Should().ContainSingle(
            "another learner's word is never scored, even when the AI names it").Subject;
        progress.UserId.Should().Be(ActivityPageFixture.OwnerA);
        progress.VocabularyWordId.Should().Be(ownerWords[0].Id);
        scene.Has("notice").Should().BeFalse("everything was saved");
    }

    [Fact]
    public async Task Grade_ProfileChangesWhileGrading_RecordsNothingForEitherLearner()
    {
        await using var scene = await OpenAsync(fixture => fixture.SeedResourceAsync(ActivityPageFixture.OwnerA, ("바다", "sea")));
        scene.Fixture.Ai.Respond = _ => Grade(90, "바다");
        scene.Fixture.Ai.Hold();
        await scene.TypeAsync("바다가 넓어요");

        var grading = scene.SubmitAsync();
        await scene.Fixture.Ai.Started;
        scene.Fixture.Preferences.ActiveId = ActivityPageFixture.OwnerB;
        scene.Fixture.Ai.Release();
        await grading;

        (await scene.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
        (await scene.Fixture.RowsAsync<VocabularyProgress>()).Should().BeEmpty(
            "the first learner's words are never scored for the learner who is active when the grade lands");
        scene.Has("feedback").Should().BeFalse();
    }

    [Fact]
    public async Task Grade_InFlight_KeepsItsPicture()
    {
        await using var scene = await OpenAsync();
        scene.Fixture.Ai.Respond = _ => Grade(75);
        scene.Fixture.Ai.Hold();
        await scene.TypeAsync("해변이에요");

        var grading = scene.SubmitAsync();
        await scene.Fixture.Ai.Started;
        foreach (var way in new[] { "LookCloser", "AnotherPicture", "OpenGallery", "NextPicture" })
            await scene.Fixture.Renderer.InvokeAsync(scene.Component, way);
        scene.Has("input").Should().BeTrue("the picture cannot change while a sentence about it is graded");
        scene.Has("look").Should().BeFalse();
        scene.Fixture.Ai.Release();
        await grading;

        scene.Has("feedback").Should().BeTrue();
        (await scene.Fixture.RowsAsync<UserActivity>()).Should().ContainSingle();
    }

    [Fact]
    public async Task Grade_InFlightWhenTheLearnerLeaves_RecordsNothing()
    {
        await using var scene = await OpenAsync();
        scene.Fixture.Ai.Respond = _ => Grade(95);
        scene.Fixture.Ai.Hold();
        await scene.TypeAsync("떠나기 전에");

        var grading = scene.SubmitAsync();
        await scene.Fixture.Ai.Started;
        await scene.Fixture.Renderer.InvokeAsync(scene.Component, "GoBack");
        scene.Fixture.Ai.Release();
        await grading;

        scene.Fixture.Navigation.Visited.Should().ContainSingle();
        (await scene.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    [Fact]
    public async Task NoActiveProfile_LoadsNothingAndGradesNothing()
    {
        await using var fixture = await CreateFixtureAsync();
        fixture.Preferences.ActiveId = string.Empty;
        var (_, page) = await fixture.Renderer.RenderAsync<ScenePage>();
        fixture.Toasts.Should().Contain(t => t.Text == "No active user profile. Please select a profile first.");
        await fixture.Renderer.Dispatcher.InvokeAsync(() => Members.Set(page, "userInput", "누구?"));

        await fixture.Renderer.InvokeAsync(page, "SubmitDescription");

        fixture.Ai.Prompts.Should().BeEmpty();
        Members.Get<List<VocabularyWord>>(page, "userVocabulary").Should().BeEmpty();
        (await fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    private static async Task<ActivityPageFixture> CreateFixtureAsync()
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            OpenActivity.Services(services);
            services.AddSingleton<SceneImageService>();
        });
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.SceneImages.Add(new SceneImage
        {
            Url = "https://example.invalid/beach.jpg",
            Description = "a beach",
            UserProfileId = ActivityPageFixture.OwnerA
        });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Opens the page on the owner's one picture, with the line to write on.</summary>
    private static async Task<OpenActivity> OpenAsync(Func<ActivityPageFixture, Task>? seed = null)
    {
        var fixture = await CreateFixtureAsync();
        if (seed is not null)
            await seed(fixture);
        var scene = await OpenActivity.OpenAsync<ScenePage>(fixture, "scene", "OpenAsync");
        Members.Get<string>(scene.Component, "imageUrl").Should().Be("https://example.invalid/beach.jpg");
        await scene.ClickAsync("write");
        return scene;
    }
}
