using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Media;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using ScenePage = SentenceStudio.WebUI.Pages.Scene;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// The Scene page shows a photo kept in media storage through the client's own image source (the
/// web's route, a device's offline copy), and a link as itself; with no way to a photo it shows a
/// placeholder rather than a broken image.
/// </summary>
public sealed class ScenePhotoSourceTests
{
    private static readonly string PhotoId = Guid.NewGuid().ToString();
    private static readonly string PhotoUrl = ScenePhotos.Url(Guid.Parse(PhotoId), "jpg");
    private const string Link = "https://example.invalid/beach.jpg";

    [Fact]
    public async Task A_stored_photo_shows_through_the_clients_source_and_a_link_as_itself()
    {
        var source = new RecordingSource();
        await using var fixture = await CreateFixtureAsync(source);
        var (_, page) = await fixture.Renderer.RenderAsync<ScenePage>();

        Members.Get<string?>(page, "imageSrc").Should().Be($"/photo/{PhotoId}");
        await AddLinkAsync(fixture);
        await fixture.Renderer.InvokeAsync(page, "OpenGallery");

        var sources = Members.Get<Dictionary<string, string?>>(page, "gallerySources");
        sources.Should().HaveCount(2);
        sources[PhotoId].Should().Be($"/photo/{PhotoId}");
        sources.Values.Should().Contain(Link);
        source.Asked.Should().Contain(PhotoId);
    }

    [Fact]
    public async Task Without_a_way_to_the_photo_the_page_shows_a_placeholder()
    {
        await using var fixture = await CreateFixtureAsync(source: null);
        var (_, page) = await fixture.Renderer.RenderAsync<ScenePage>();

        Members.Get<string>(page, "imageUrl").Should().Be(PhotoUrl);
        Members.Get<string?>(page, "imageSrc").Should().BeNull();
        await AddLinkAsync(fixture);
        await fixture.Renderer.InvokeAsync(page, "OpenGallery");
        var sources = Members.Get<Dictionary<string, string?>>(page, "gallerySources");
        sources[PhotoId].Should().BeNull();
        sources.Values.Should().Contain(Link);
    }

    [Fact]
    public async Task Removing_a_stored_photo_on_the_web_goes_through_the_api_and_a_link_stays_local()
    {
        var api = new RecordingApi();
        await using var fixture = await CreateFixtureAsync(source: null, api);
        await AddLinkAsync(fixture);
        var store = fixture.Services.GetRequiredService<SceneImageService>();
        var images = await store.ListAsync();

        (await store.DeleteAsync(images.Single(image => image.Id == PhotoId))).Should().Be(1);
        (await store.DeleteAsync(images.Single(image => image.Url == Link))).Should().Be(1);

        api.Removed.Should().Equal(PhotoId);
        (await store.ListAsync()).Should().ContainSingle().Which.Id.Should().Be(PhotoId,
            "the API removes the photo's row (a stand-in here); the link's row is removed directly");
    }

    private static async Task<ActivityPageFixture> CreateFixtureAsync(ISceneImageSource? source, IScenePhotoApi? api = null)
    {
        var fixture = await ActivityPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<DeviceUserScopeProvider>();
            services.AddSingleton<IUserScopeProvider>(sp => sp.GetRequiredService<DeviceUserScopeProvider>());
            services.AddSingleton<SceneImageService>();
            if (source is not null)
                services.AddSingleton(source);
            if (api is not null)
                services.AddSingleton(api);
        });
        // Only the photo at first, so the page opens on it.
        await AddAsync(fixture, new SceneImage { Id = PhotoId, Url = PhotoUrl, UserProfileId = ActivityPageFixture.OwnerA });
        return fixture;
    }

    private static async Task AddAsync(ActivityPageFixture fixture, SceneImage image)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.SceneImages.Add(image);
        await db.SaveChangesAsync();
    }

    private static Task AddLinkAsync(ActivityPageFixture fixture) =>
        AddAsync(fixture, new SceneImage { Url = Link, UserProfileId = ActivityPageFixture.OwnerA });

    private sealed class RecordingApi : IScenePhotoApi
    {
        public List<string> Removed { get; } = [];

        public Task<(byte[] Content, string ContentType)?> GetAsync(string id, CancellationToken cancellationToken) =>
            Task.FromResult<(byte[], string)?>(null);

        public Task DeleteAsync(string id, CancellationToken cancellationToken)
        {
            Removed.Add(id);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingSource : ISceneImageSource
    {
        public List<string> Asked { get; } = [];

        public Task<string?> SourceAsync(SceneImage image, CancellationToken cancellationToken)
        {
            Asked.Add(image.Id);
            return Task.FromResult(ScenePhotos.IsStored(image.Url) ? $"/photo/{image.Id}" : image.Url);
        }
    }
}
