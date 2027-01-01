using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services.Timer;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using ReadingPage = SentenceStudio.WebUI.Pages.Reading;
using VideoPage = SentenceStudio.WebUI.Pages.VideoWatching;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// /reading and /video-watching opened by their address: with no resource, or with one they cannot use, the page
/// asks which of the learner's own to open, and no time is counted before there is one.
/// </summary>
public sealed class ActivityResourceChoicePageTests
{
    private const string Mine = ActivityPageFixture.OwnerA;
    private const string Theirs = ActivityPageFixture.OwnerB;
    private const string Story = "안녕하세요. 오늘은 날씨가 좋아요.";
    private const string Video = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";

    [Theory]
    [InlineData(typeof(ReadingPage), "Choose something to read")]
    [InlineData(typeof(VideoPage), "Choose a video")]
    public async Task WithNoResource_OffersOnlyTheLearnersOwnThatWork_AndCountsNoTime(Type page, string title)
    {
        await using var opened = await Opened.CreateAsync(page);
        var mine = await opened.SeedAsync(Mine, "Mine");
        var theirs = await opened.SeedAsync(Theirs, "Theirs");
        var words = await opened.SeedAsync(Mine, "Only words", works: false);

        await opened.OpenAsync(null);

        opened.Text().Should().Contain(title).And.Contain("Mine").And.NotContain("Theirs").And.NotContain("Only words");
        opened.Has(Option(mine)).Should().BeTrue();
        opened.Has(Option(theirs)).Should().BeFalse();
        opened.Has(Option(words)).Should().BeFalse();
        await opened.NothingWasRecordedAsync();
    }

    [Theory]
    [InlineData(typeof(ReadingPage), "Reading")]
    [InlineData(typeof(VideoPage), "VideoWatching")]
    public async Task ThePickedOne_GoesIntoTheAddress_AndOpensThere(Type page, string activity)
    {
        await using var opened = await Opened.CreateAsync(page);
        var mine = await opened.SeedAsync(Mine, "Mine");
        await opened.OpenAsync(null);

        await opened.ClickAsync(Option(mine));

        opened.Fixture.Navigation.Visited.Should().ContainSingle().Which.Should().EndWith($"?resourceId={mine}");
        opened.Timer.IsActive.Should().BeFalse("it is opened from the address");

        await opened.SetAddressAsync(mine);

        opened.Has("activity-resource-choice").Should().BeFalse();
        opened.Text().Should().Contain("Mine");
        opened.Timer.CurrentActivityType.Should().Be(activity);
        opened.Fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(ReadingPage))]
    [InlineData(typeof(VideoPage))]
    public async Task WhatNoLongerWorksWhenPicked_IsRefused_AndTakenOffTheList(Type page)
    {
        await using var opened = await Opened.CreateAsync(page);
        var gone = await opened.SeedAsync(Mine, "Given away");
        var kept = await opened.SeedAsync(Mine, "Kept");
        await opened.OpenAsync(null);
        await opened.ChangeAsync(gone, resource => resource.UserProfileId = Theirs);

        await opened.ClickAsync(Option(gone));

        opened.Fixture.Navigation.Visited.Should().BeEmpty();
        opened.Has("activity-resource-problem").Should().BeTrue();
        opened.Has(Option(gone)).Should().BeFalse();
        opened.Has(Option(kept)).Should().BeTrue();
        await opened.NothingWasRecordedAsync();
    }

    [Theory]
    [InlineData(typeof(ReadingPage))]
    [InlineData(typeof(VideoPage))]
    public async Task AnotherLearnersResourceInTheAddress_IsNotShown_AndTheLearnersOwnAreOffered(Type page)
    {
        await using var opened = await Opened.CreateAsync(page);
        var mine = await opened.SeedAsync(Mine, "Mine");
        var theirs = await opened.SeedAsync(Theirs, "Theirs");

        await opened.OpenAsync(theirs);

        opened.Text().Should().Contain("Resource not found").And.Contain("Mine").And.NotContain("Theirs");
        opened.Has(Option(mine)).Should().BeTrue();
        await opened.NothingWasRecordedAsync();
    }

    [Theory]
    [InlineData(typeof(ReadingPage))]
    [InlineData(typeof(VideoPage))]
    public async Task AnotherLearnerSigningInMeanwhile_IsOfferedTheirOwn_AndNotWhatWasOnTheList(Type page)
    {
        await using var opened = await Opened.CreateAsync(page);
        var mine = await opened.SeedAsync(Mine, "Mine");
        await opened.SeedAsync(Theirs, "Theirs");
        await opened.OpenAsync(null);
        opened.Fixture.Preferences.ActiveId = Theirs;

        await opened.ClickAsync(Option(mine));

        opened.Fixture.Navigation.Visited.Should().BeEmpty();
        opened.Text().Should().Contain("Theirs").And.NotContain("Mine");
        await opened.NothingWasRecordedAsync();
    }

    [Theory]
    [InlineData(typeof(ReadingPage))]
    [InlineData(typeof(VideoPage))]
    public async Task WithNobodySignedIn_NothingIsOffered(Type page)
    {
        await using var opened = await Opened.CreateAsync(page);
        await opened.SeedAsync(Mine, "Mine");
        opened.Fixture.Preferences.ActiveId = string.Empty;

        await opened.OpenAsync(null);

        opened.Text().Should().NotContain("Mine");
        opened.Has("activity-resource-problem").Should().BeTrue();
        opened.Has("activity-resource-back").Should().BeTrue();
        await opened.NothingWasRecordedAsync();
    }

    [Theory]
    [InlineData(typeof(ReadingPage), "Add something to read")]
    [InlineData(typeof(VideoPage), "Add a video to watch")]
    public async Task WithNothingThatWorks_ItIsAddedThere_AndOpensInThePage(Type page, string title)
    {
        await using var opened = await Opened.CreateAsync(page);
        await opened.SeedAsync(Mine, "Only words", works: false);
        await opened.SeedAsync(Theirs, "Theirs");
        await opened.OpenAsync(null);

        opened.Text().Should().Contain(title).And.NotContain("Theirs");
        await opened.NothingWasRecordedAsync();
        if (page == typeof(ReadingPage))
        {
            await opened.TypeAsync("material-written", Story);
            await opened.ClickAsync("material-add");
        }
        else
        {
            await opened.TypeAsync("material-link", "https://youtu.be/dQw4w9WgXcQ?si=abc");
            await opened.SubmitAsync("material-link-form");
        }

        var made = (await opened.Fixture.RowsAsync<LearningResource>()).Single(row => row.Title is not ("Only words" or "Theirs"));
        made.UserProfileId.Should().Be(Mine);
        opened.Fixture.Navigation.Visited.Should().ContainSingle().Which.Should().EndWith($"?resourceId={made.Id}");
        await opened.SetAddressAsync(made.Id);
        opened.Has("material").Should().BeFalse();
        opened.Text().Should().Contain(made.Title);
        opened.Timer.IsActive.Should().BeTrue();
    }

    [Theory]
    [InlineData(typeof(ReadingPage))]
    [InlineData(typeof(VideoPage))]
    public async Task AResourceThatDoesNotWork_WithNoOther_SaysWhy_AndOffersToAdd(Type page)
    {
        await using var opened = await Opened.CreateAsync(page);
        var words = await opened.SeedAsync(Mine, "Only words", works: false);

        await opened.OpenAsync(words);

        opened.Has("activity-resource-problem").Should().BeTrue();
        opened.Has("material").Should().BeTrue();
        await opened.NothingWasRecordedAsync();
    }

    [Theory]
    [InlineData(typeof(ReadingPage))]
    [InlineData(typeof(VideoPage))]
    public async Task APlanStepWhoseResourceDoesNotWork_SaysSo_AndAsksForNoOther(Type page)
    {
        await using var opened = await Opened.CreateAsync(page);
        await opened.SeedAsync(Mine, "Mine");
        var words = await opened.SeedAsync(Mine, "Only words", works: false);

        await opened.OpenAsync(words, planItemId: "step-1");

        opened.Has("activity-resource-choice").Should().BeFalse();
        opened.Has(page == typeof(ReadingPage) ? "reading-error" : "video-error").Should().BeTrue();
        await opened.NothingWasRecordedAsync();
    }

    [Fact]
    public async Task AVideoThatIsOpen_GivesWayToAnotherInTheAddress_AndStaysWhenTheAddressLosesIt()
    {
        await using var opened = await Opened.CreateAsync(typeof(VideoPage));
        var first = await opened.SeedAsync(Mine, "First video");
        var second = await opened.SeedAsync(Mine, "Second video");
        await opened.OpenAsync(first);

        await opened.SetAddressAsync(second);
        opened.Text().Should().Contain("Second video").And.NotContain("First video");

        await opened.SetAddressAsync(null);
        opened.Text().Should().Contain("Second video");
        opened.Timer.IsActive.Should().BeTrue();
    }

    private static string Option(string resourceId) => $"study-resource-option-{resourceId}";

    /// <summary>One of the two pages over scratch SQLite with two learners.</summary>
    private sealed class Opened(ActivityPageFixture fixture, Type page) : IAsyncDisposable
    {
        private int id;
        private IComponent component = null!;

        public ActivityPageFixture Fixture => fixture;
        public IActivityTimerService Timer => fixture.Services.GetRequiredService<IActivityTimerService>();

        public static async Task<Opened> CreateAsync(Type page) => new(await ActivityPageFixture.CreateAsync(services =>
        {
            OpenActivity.Services(services);
            services.AddSingleton<IAudioPlayerFactory>(new ActivityPageHarness.FakeAudioFactory());
            services.AddTransient<SentenceStudio.Services.VideoWatchingService>();
        }), page);

        /// <summary>A resource the page can open, or only a list of words.</summary>
        public async Task<string> SeedAsync(string owner, string title, bool works = true)
        {
            var (resource, _) = await fixture.SeedResourceAsync(owner, ("하늘", "sky"));
            await ChangeAsync(resource.Id, row =>
            {
                row.Title = title;
                row.Transcript = works && page == typeof(ReadingPage) ? Story : null;
                row.MediaUrl = works && page == typeof(VideoPage) ? Video : null;
            });
            return resource.Id;
        }

        public async Task ChangeAsync(string resourceId, Action<LearningResource> change)
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            change(await db.LearningResources.SingleAsync(row => row.Id == resourceId));
            await db.SaveChangesAsync();
        }

        /// <summary>The renderer has no address, so the page is first opened by one with no resource.</summary>
        public async Task OpenAsync(string? resourceId, string? planItemId = null)
        {
            if (page == typeof(ReadingPage))
                (id, component) = await fixture.Renderer.RenderAsync<ReadingPage>();
            else
                (id, component) = await fixture.Renderer.RenderAsync<VideoPage>();
            if (resourceId is not null)
                await SetAddressAsync(resourceId, planItemId);
            fixture.Renderer.Unhandled.Should().BeEmpty();
        }

        /// <summary>What the router does when the address of the open page changes.</summary>
        public async Task SetAddressAsync(string? resourceId, string? planItemId = null)
        {
            await fixture.Renderer.Dispatcher.InvokeAsync(() =>
            {
                Members.Set(component, "ResourceIdParam", resourceId);
                Members.Set(component, "PlanItemId", planItemId);
            });
            await fixture.Renderer.InvokeAsync(component, "OnParametersSetAsync");
            await fixture.Renderer.InvokeAsync(component, "StateHasChanged");
        }

        public Task ClickAsync(string testId) => fixture.Renderer.ClickElementAsync(id, "data-testid", testId);

        public Task TypeAsync(string id, string text) => fixture.Renderer.TypeIntoAsync(this.id, id, text);

        public Task SubmitAsync(string form) => fixture.Renderer.ChangeElementAsync(id, form, null, "onsubmit");

        public string Text() => On(() => fixture.Renderer.RenderedText(id));

        public bool Has(string testId) => On(() => fixture.Renderer.TryGetAttribute(id, "data-testid", testId, "data-testid", out _));

        /// <summary>No session was started, and nothing was written for either learner.</summary>
        public async Task NothingWasRecordedAsync()
        {
            Timer.IsActive.Should().BeFalse();
            (await fixture.RowsAsync<UserActivity>()).Should().BeEmpty();
            (await fixture.RowsAsync<DailyPlanCompletion>()).Should().BeEmpty();
            fixture.Renderer.Unhandled.Should().BeEmpty();
        }

        private T On<T>(Func<T> read) => fixture.Renderer.Dispatcher.InvokeAsync(read).GetAwaiter().GetResult();

        public ValueTask DisposeAsync() => fixture.DisposeAsync();
    }
}
