using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SentenceStudio.Contracts.Media;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Media;

namespace SentenceStudio.WebApp.Tests.Media;

/// <summary>
/// The web's way to a stored scene photo: the page points at the app's own route, and the route
/// serves the photo only to a signed-in learner, through the API client (which carries that
/// learner's token).
/// </summary>
public sealed class WebScenePhotosTests
{
    private static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0];

    [Fact]
    public async Task The_page_source_is_the_route_for_a_stored_photo_the_link_for_a_link_and_none_for_a_device_photo()
    {
        var source = new WebScenePhotos.Source();
        var id = Guid.NewGuid();

        (await source.SourceAsync(new SceneImage { Id = id.ToString(), Url = ScenePhotos.Url(id, "png") }, default))
            .Should().Be($"/media/scene-images/{id}");
        (await source.SourceAsync(new SceneImage { Url = "https://example.invalid/a.jpg" }, default))
            .Should().Be("https://example.invalid/a.jpg");
        (await source.SourceAsync(new SceneImage { Url = SceneImage.DevicePhotoScheme + $"{id:N}.png" }, default))
            .Should().BeNull();
    }

    [Fact]
    public async Task The_route_serves_a_signed_in_learners_photo_and_nobody_elses()
    {
        var api = new FakeApi();
        var id = Guid.NewGuid().ToString();
        api.Photos[id] = (Png, "image/png");
        await using var app = await StartAsync(api);
        var client = app.GetTestClient();

        var anonymous = await client.GetAsync($"/media/scene-images/{id}");
        anonymous.IsSuccessStatusCode.Should().BeFalse();
        api.Asked.Should().BeEmpty("nothing is fetched for a visitor who is not signed in");

        client.DefaultRequestHeaders.Add(TestAuth.Header, "learner");
        var served = await client.GetAsync($"/media/scene-images/{id}");
        served.StatusCode.Should().Be(HttpStatusCode.OK);
        served.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await served.Content.ReadAsByteArrayAsync()).Should().Equal(Png);

        (await client.GetAsync($"/media/scene-images/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task<WebApplication> StartAsync(FakeApi api)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IScenePhotoApi>(api);
        builder.Services.AddAuthentication(TestAuth.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
        builder.Services.AddAuthorization();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapScenePhotoRoute();
        await app.StartAsync();
        return app;
    }

    private sealed class FakeApi : IScenePhotoApi
    {
        public Dictionary<string, (byte[] Content, string ContentType)> Photos { get; } = [];
        public List<string> Asked { get; } = [];

        public Task<(byte[] Content, string ContentType)?> GetAsync(string id, CancellationToken cancellationToken)
        {
            Asked.Add(id);
            return Task.FromResult(Photos.TryGetValue(id, out var photo) ? photo : ((byte[], string)?)null);
        }

        public Task DeleteAsync(string id, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Scheme = "Test";
        public const string Header = "X-Test-User";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers.TryGetValue(Header, out var user)
                ? AuthenticateResult.Success(new AuthenticationTicket(
                    new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], Scheme)),
                    Scheme))
                : AuthenticateResult.NoResult());
    }
}
