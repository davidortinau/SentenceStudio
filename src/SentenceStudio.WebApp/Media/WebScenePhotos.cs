using SentenceStudio.Contracts.Media;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.WebApp.Media;

/// <summary>
/// Describe a Scene photos on the web: the page's <c>&lt;img&gt;</c> points at this app's own
/// route, which fetches the photo from the API as the signed-in learner (cookie in, bearer out).
/// The browser never holds a token and never reaches storage.
/// </summary>
public static class WebScenePhotos
{
    public const string RoutePrefix = "/media/scene-images/";

    public static IEndpointRouteBuilder MapScenePhotoRoute(this IEndpointRouteBuilder app)
    {
        app.MapGet(RoutePrefix + "{id}", async (string id, IScenePhotoApi photos, HttpResponse response,
                CancellationToken cancellationToken) =>
            {
                if (await photos.GetAsync(id, cancellationToken) is not { } photo)
                    return Results.NotFound();
                // A photo's ID always names the same bytes; only this browser keeps it.
                response.Headers.CacheControl = "private, max-age=86400";
                return Results.File(photo.Content, photo.ContentType);
            })
            .RequireAuthorization();
        return app;
    }

    /// <summary>The Scene page's sources on the web: links as they are, stored photos through <see cref="RoutePrefix"/>.</summary>
    public sealed class Source : ISceneImageSource
    {
        public Task<string?> SourceAsync(SceneImage image, CancellationToken cancellationToken) =>
            Task.FromResult(ScenePhotos.IsStored(image.Url)
                ? RoutePrefix + Uri.EscapeDataString(image.Id)
                : LinkSceneImageSource.Link(image));
    }
}
