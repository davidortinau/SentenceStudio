using System.Collections.Concurrent;
using SentenceStudio.Api.Media;

namespace SentenceStudio.Api.Tests.Media;

/// <summary>
/// Scene photos in memory under the blob names the real store uses, so a test can see exactly
/// which learner's prefix a photo went to. The real store is covered against Azurite.
/// </summary>
public sealed class InMemoryScenePhotoStore : IScenePhotoStore
{
    public ConcurrentDictionary<string, (byte[] Content, string ContentType)> Blobs { get; } = new(StringComparer.Ordinal);

    public Task WriteAsync(string owner, string fileName, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        Blobs[AzureBlobScenePhotoStore.BlobName(owner, fileName)] = (content, contentType);
        return Task.CompletedTask;
    }

    public Task<(byte[] Content, string ContentType)?> ReadAsync(string owner, string fileName, CancellationToken cancellationToken) =>
        Task.FromResult(Blobs.TryGetValue(AzureBlobScenePhotoStore.BlobName(owner, fileName), out var blob)
            ? blob
            : ((byte[], string)?)null);

    public Task DeleteAsync(string owner, Guid id, CancellationToken cancellationToken)
    {
        var prefix = AzureBlobScenePhotoStore.BlobName(owner, $"{id:N}.");
        foreach (var name in Blobs.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            Blobs.TryRemove(name, out _);
        return Task.CompletedTask;
    }

    public Task DeleteAllAsync(string owner, CancellationToken cancellationToken)
    {
        var prefix = AzureBlobScenePhotoStore.BlobName(owner, string.Empty);
        foreach (var name in Blobs.Keys.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            Blobs.TryRemove(name, out _);
        return Task.CompletedTask;
    }
}
