#nullable enable
using System.Net;
using System.Net.Http;
using SentenceStudio.Contracts.Media;

namespace SentenceStudio.Services.Api;

public sealed class ScenePhotoApiClient(HttpClient httpClient) : IScenePhotoApi
{
    public async Task<(byte[] Content, string ContentType)?> GetAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("/" + ScenePhotos.Path(id), HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > ScenePhotos.MaxBytes)
            return null;
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return ScenePhotos.DetectExtension(bytes) is { } extension
            ? (bytes, ScenePhotos.ContentType(extension)!)
            : null;
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await httpClient.DeleteAsync("/" + ScenePhotos.Path(id), cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
