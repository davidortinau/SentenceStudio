using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using ScenePage = SentenceStudio.WebUI.Pages.Scene;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Describe a Scene on the real page: the picture first, then the line and the feedback with it, and a finish that
/// comes before any other picture.
/// </summary>
public sealed class SceneRoundPageTests
{
    private const string Beach = "beach";
    private const string Park = "park";

    [Fact]
    public async Task ThePictureIsShownWhole_AndNoNameSaysWhatIsInIt()
    {
        await using var scene = await OpenAsync(Beach, Park);

        scene.Attribute("picture", "src").Should().StartWith("https://example.invalid/");
        scene.Attribute("picture", "alt").Should().Be("The picture to describe");
        await scene.ClickAsync("open-gallery");
        scene.Attribute("gallery-item-1", "aria-label").Should().StartWith("Picture 1");
        scene.Text().Should().NotContain("a secret");
        scene.Page().Should().NotContain("a secret", "the description of a picture is the answer");
    }

    [Fact]
    public async Task ASentence_IsGradedAgainstThePicture_AndTheFinishListsThem()
    {
        await using var scene = await OpenAsync(Beach);
        await scene.ClickAsync("write");
        scene.Text().Should().Contain("Sentence 1").And.Contain("Write what you see");
        scene.Has("picture").Should().BeTrue("the picture stays with the line");
        scene.Fixture.Ai.Respond = _ =>
        {
            var grade = OpenActivity.Grade("여자가 커피를 마셔요", "The woman is drinking coffee.", accuracy: 60);
            (grade.LookAt, grade.TrueSentence, grade.TrueSentenceMeaning) = ("picture", "여자가 책을 읽어요", "The woman is reading a book.");
            return grade;
        };
        await scene.WriteAsync("여자가 커피를 마셔요");

        scene.Texts("h2", "feedback-title").Should().Equal("Look at the picture again");
        scene.Has("picture").Should().BeTrue();
        scene.Has("feedback-corrected").Should().BeFalse("the sentence was right, only not of this picture");
        scene.ForSam().Items.Single().Detail.Should().Be("여자가 책을 읽어요");
        await scene.ClickAsync("another");
        scene.Text().Should().Contain("Sentence 2");
        scene.Fixture.Ai.Respond = _ => OpenActivity.Grade("날씨가 좋아요");
        await scene.WriteAsync(" 날씨가 좋아요 ");
        await scene.ClickAsync("finish");

        scene.Texts("h2", "finish-title").Should().Equal("You described it in 2 sentences");
        scene.Has("finish-right").Should().BeTrue();
        scene.Has("picture").Should().BeTrue();
        (await scene.Fixture.RowsAsync<UserActivity>()).Select(row => (row.Activity, row.Input, row.Accuracy)).Should().BeEquivalentTo(
            [("SceneDescription", "여자가 커피를 마셔요", 60.0), ("SceneDescription", "날씨가 좋아요", 100.0)]);
    }

    [Fact]
    public async Task LookCloser_KeepsWhatIsTyped()
    {
        await using var scene = await OpenAsync(Beach);
        await scene.ClickAsync("write");
        await scene.TypeAsync("바다가");

        await scene.ClickAsync("look");
        scene.Has("input").Should().BeFalse();
        await scene.ClickAsync("write");

        scene.Line().Should().Be("바다가");
        (await scene.Fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
    }

    [Fact]
    public async Task WhatWasTyped_DoesNotGoOnToAnotherPicture()
    {
        await using var scene = await OpenAsync(Beach, Park);
        await scene.ClickAsync("write");
        await scene.TypeAsync("바다가");
        await scene.ClickAsync("look");

        await scene.ClickAsync("new");
        await scene.ClickAsync("write");

        scene.Line().Should().BeEmpty();
    }

    [Fact]
    public async Task ClosingTheGallery_BeforeADeleteIsDone_DoesNotLeaveAPictureThatIsGone()
    {
        var images = new SlowToDelete();
        await using var scene = await OpenAsync(services => services.AddSingleton<ISceneImageStore>(images));
        await scene.ClickAsync("open-gallery");
        await scene.ClickAsync("gallery-select");
        await scene.ClickAsync("gallery-item-1");
        var deleting = scene.ClickAsync("gallery-delete");
        await scene.ClickAsync("gallery-close");

        images.Deleted.SetResult(1);
        await deleting;

        scene.Has("write").Should().BeFalse();
        scene.Has("empty").Should().BeTrue();
    }

    [Fact]
    public async Task AnotherPicture_AfterASentence_GoesThroughTheFinish()
    {
        await using var scene = await OpenAsync(Beach, Park);
        var first = scene.Attribute("picture", "src");
        await scene.ClickAsync("new");
        var second = scene.Attribute("picture", "src");
        second.Should().NotBe(first, "with nothing written it is simply another one");
        await DescribeAsync(scene);

        await scene.ClickAsync("new");
        scene.Has("finish-title").Should().BeTrue();
        scene.Attribute("picture", "src").Should().Be(second);
        await scene.ClickAsync("next");

        scene.Attribute("picture", "src").Should().Be(first);
        await scene.ClickAsync("write");
        scene.Text().Should().Contain("Sentence 1", "the sentences were about the other picture");
    }

    [Fact]
    public async Task AChosenPicture_AfterASentence_ComesAfterTheFinish()
    {
        await using var scene = await OpenAsync(Beach, Park);
        var first = scene.Attribute("picture", "src");
        await DescribeAsync(scene);
        await scene.ClickAsync("open-gallery");
        var other = Enumerable.Range(1, 2).Single(at => scene.Attribute($"gallery-item-{at}", "aria-label")!.EndsWith(at.ToString()));

        await scene.ClickAsync($"gallery-item-{other}");
        scene.Texts("h2", "finish-title").Should().Equal("You described it in 1 sentence");
        scene.Attribute("picture", "src").Should().Be(first);
        await scene.ClickAsync("next");

        scene.Attribute("picture", "src").Should().NotBe(first);
        scene.Has("write").Should().BeTrue();
    }

    [Fact]
    public async Task TheOnlyPicture_SaysSo()
    {
        await using var scene = await OpenAsync(Beach);

        await scene.ClickAsync("new");

        scene.Text().Should().Contain("This is your only picture.");
        scene.Has("picture").Should().BeTrue();
    }

    [Fact]
    public async Task DeletingThePictureOnScreen_LeavesTheFinishOfItsSentences()
    {
        await using var scene = await OpenAsync(Beach);
        await DescribeAsync(scene);
        await scene.ClickAsync("open-gallery");
        await scene.ClickAsync("gallery-select");
        await scene.ClickAsync("gallery-item-1");
        scene.Attribute("gallery-item-1", "aria-pressed").Should().Be("true");
        scene.Texts("button", "gallery-delete").Should().Equal("Delete (1)");
        await scene.ClickAsync("gallery-delete");
        scene.Text().Should().Contain("Deleted 1 image(s).");

        await scene.ClickAsync("gallery-close");

        scene.Has("finish-title").Should().BeTrue();
        await scene.ClickAsync("next");
        scene.Has("empty").Should().BeTrue();
        scene.Has("open-gallery").Should().BeTrue();
    }

    [Theory]
    [InlineData("not a link", "Enter an https:// image URL.", 1)]
    [InlineData("http://example.invalid/a.jpg", "Enter an https:// image URL.", 1)]
    [InlineData(" https://example.invalid/a.jpg ", "Image added to gallery.", 2)]
    public async Task APastedLink_IsAddedWhenItCanShow(string link, string said, int pictures)
    {
        await using var scene = await OpenAsync(Beach);
        await scene.ClickAsync("open-gallery");
        await scene.ClickAsync("gallery-paste");

        await scene.Fixture.Renderer.TypeIntoAsync(scene.Id, "scene-gallery-url", link);
        await scene.Fixture.Renderer.ChangeElementAsync(scene.Id, "scene-gallery-form", null, "onsubmit");

        scene.Text().Should().Contain(said);
        (await scene.Fixture.RowsAsync<SceneImage>()).Should().HaveCount(pictures);
    }

    [Fact]
    public async Task ALinkThatIsNotSaved_IsNotCalledAdded()
    {
        await using var scene = await OpenAsync(services => services.AddSingleton<ISceneImageStore, RefusingImages>(), Beach);
        await scene.ClickAsync("open-gallery");
        await scene.ClickAsync("gallery-paste");
        await scene.Fixture.Renderer.TypeIntoAsync(scene.Id, "scene-gallery-url", "https://example.invalid/a.jpg");
        await scene.Fixture.Renderer.ChangeElementAsync(scene.Id, "scene-gallery-form", null, "onsubmit");

        scene.Text().Should().Contain("Could not save image.");
        scene.Attribute("gallery-url", "value").Should().Be("https://example.invalid/a.jpg");
    }

    [Fact]
    public async Task APictureThatDoesNotLoad_SaysSo_UntilThereIsAnother()
    {
        await using var scene = await OpenAsync(Beach, Park);

        await scene.Fixture.Renderer.ChangeElementAsync(scene.Id, "scene-picture", null, "onerror");

        scene.Text().Should().Contain("The image could not be loaded.");
        scene.Has("picture").Should().BeFalse();
        await scene.ClickAsync("new");
        scene.Has("picture").Should().BeTrue("another one can be looked at");
    }

    [Fact]
    public async Task WithoutPictures_ItSaysSo()
    {
        await using var scene = await OpenAsync();

        scene.Texts("p", "empty").Should().Equal("No scene images available.");
        await scene.ClickAsync("open-gallery");
        scene.Has("gallery-empty").Should().BeTrue();
    }

    private static async Task DescribeAsync(OpenActivity scene)
    {
        await scene.ClickAsync("write");
        await scene.WriteAsync("날씨가 좋아요");
        await scene.ClickAsync("another");
        await scene.ClickAsync("look");
    }

    private static Task<OpenActivity> OpenAsync(params string[] pictures) => OpenAsync(null, pictures);

    private static async Task<OpenActivity> OpenAsync(Action<IServiceCollection>? configure, params string[] pictures)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            OpenActivity.Services(services);
            services.AddSingleton<SceneImageService>();
            configure?.Invoke(services);
        });
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.SceneImages.AddRange(pictures.Select(name => new SceneImage
            {
                Url = $"https://example.invalid/{name}.jpg", Description = $"a secret {name}", UserProfileId = ActivityPageFixture.OwnerA,
            }));
            await db.SaveChangesAsync();
        }
        fixture.Ai.Respond = _ => OpenActivity.Grade("날씨가 좋아요");
        return await OpenActivity.OpenAsync<ScenePage>(fixture, "scene", "OpenAsync");
    }

    /// <summary>One picture, which is gone only once the test says so.</summary>
    private sealed class SlowToDelete : ISceneImageStore
    {
        private readonly List<SceneImage> _images = [new() { Id = "one", Url = "https://example.invalid/one.jpg" }];
        public TaskCompletionSource<int> Deleted { get; } = new();

        public Task<List<SceneImage>> ListAsync() => Task.FromResult(_images.ToList());
        public Task<SceneImage?> GetRandomAsync() => Task.FromResult(_images.FirstOrDefault());
        public Task<int> SaveAsync(SceneImage item) => Task.FromResult(-1);

        public async Task<int> DeleteAsync(SceneImage item)
        {
            var deleted = await Deleted.Task;
            _images.Clear();
            return deleted;
        }
    }

    /// <summary>One picture, and a database that takes no more.</summary>
    private sealed class RefusingImages : ISceneImageStore
    {
        private readonly SceneImage _only = new() { Id = "one", Url = "https://example.invalid/one.jpg" };

        public Task<List<SceneImage>> ListAsync() => Task.FromResult(new List<SceneImage> { _only });
        public Task<SceneImage?> GetRandomAsync() => Task.FromResult<SceneImage?>(_only);
        public Task<int> SaveAsync(SceneImage item) => Task.FromResult(-1);
        public Task<int> DeleteAsync(SceneImage item) => Task.FromResult(-1);
    }
}
