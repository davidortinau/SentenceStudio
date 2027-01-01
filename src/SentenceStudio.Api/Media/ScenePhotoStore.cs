using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SentenceStudio.Api.Media;

/// <summary>
/// Describe a Scene photos, one blob per photo under the learner's own prefix. Every call names
/// the owner, so no call can reach another learner's photo. Implementations throw on a storage
/// failure; a missing photo is not a failure.
/// </summary>
public interface IScenePhotoStore
{
    /// <summary>Stores the photo, replacing one under the same name.</summary>
    Task WriteAsync(string owner, string fileName, byte[] content, string contentType, CancellationToken cancellationToken);

    /// <summary>The photo and its content type, or null when none is stored under the name.</summary>
    Task<(byte[] Content, string ContentType)?> ReadAsync(string owner, string fileName, CancellationToken cancellationToken);

    /// <summary>Removes every stored file of the photo with this row ID, whatever its format.</summary>
    Task DeleteAsync(string owner, Guid id, CancellationToken cancellationToken);

    /// <summary>Removes every photo of the learner, for the deletion of their account.</summary>
    Task DeleteAllAsync(string owner, CancellationToken cancellationToken);
}

/// <summary>
/// Photos in the media container (Azurite locally) under <c>scene-images/{owner:N}/{id:N}.{ext}</c>.
/// Blobs carry only a content type, no metadata. The container is made at the first write when it
/// does not exist yet (Aspire also declares it).
/// </summary>
public sealed class AzureBlobScenePhotoStore(BlobContainerClient container, ILogger<AzureBlobScenePhotoStore> logger)
    : IScenePhotoStore
{
    public const string Prefix = "scene-images/";
    private int _containerChecked;

    public static string BlobName(string owner, string fileName) => $"{OwnerPrefix(owner)}{fileName}";

    private static string OwnerPrefix(string owner) =>
        Guid.TryParse(owner, out var id)
            ? $"{Prefix}{id:N}/"
            : throw new UnauthorizedAccessException("A scene photo belongs to a signed-in learner.");

    public async Task WriteAsync(string owner, string fileName, byte[] content, string contentType,
        CancellationToken cancellationToken)
    {
        var name = BlobName(owner, fileName);
        await EnsureContainerAsync(cancellationToken);
        await container.GetBlobClient(name).UploadAsync(BinaryData.FromBytes(content),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            cancellationToken);
    }

    public async Task<(byte[] Content, string ContentType)?> ReadAsync(string owner, string fileName,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(BlobName(owner, fileName))
                .DownloadContentAsync(cancellationToken);
            return (response.Value.Content.ToArray(), response.Value.Details.ContentType);
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == BlobErrorCode.BlobNotFound
            || ex.ErrorCode == BlobErrorCode.ContainerNotFound)
        {
            return null;
        }
    }

    public Task DeleteAsync(string owner, Guid id, CancellationToken cancellationToken) =>
        DeleteUnderAsync($"{OwnerPrefix(owner)}{id:N}.", cancellationToken);

    public Task DeleteAllAsync(string owner, CancellationToken cancellationToken) => DeleteUnderAsync(OwnerPrefix(owner), cancellationToken);

    private async Task DeleteUnderAsync(string prefix, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var blob in container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken))
                await container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == BlobErrorCode.ContainerNotFound)
        {
            // Nothing was ever stored.
        }
    }

    /// <summary>
    /// Makes the container once per process. A refusal (an identity that may write blobs but not
    /// make containers) is logged and the write goes ahead: the container usually exists already.
    /// </summary>
    private async Task EnsureContainerAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _containerChecked) == 1)
            return;
        try
        {
            await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
            Volatile.Write(ref _containerChecked, 1);
        }
        catch (RequestFailedException ex)
        {
            logger.LogWarning("Scene photos: the media container could not be checked or made ({Code}); writing anyway.",
                ex.ErrorCode ?? ex.Status.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Volatile.Write(ref _containerChecked, 1);
        }
    }
}

public static class ScenePhotoStorageServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IScenePhotoStore"/> over the media container. With no container
    /// configured (or under tests) nothing is registered and the photo endpoints answer 503, so a
    /// device keeps its photos queued.
    /// </summary>
    public static IServiceCollection AddScenePhotoStorage(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        var options = new BlobClientOptions();
        // Photo writes are idempotent (one name per photo), so the SDK's retries are safe.
        options.Retry.MaxRetries = 2;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(30);
        var (container, description) = MediaContainer.Create(configuration, environment, options);
        if (container is not null)
            services.TryAddSingleton<IScenePhotoStore>(sp => new AzureBlobScenePhotoStore(container,
                sp.GetRequiredService<ILogger<AzureBlobScenePhotoStore>>()));
        services.AddSingleton(new ScenePhotoStorageDescription(
            container is null ? $"disabled {description}" : $"enabled {description} Prefix={AzureBlobScenePhotoStore.Prefix}"));
        return services;
    }
}

/// <summary>How the photo storage was set up, logged once at startup.</summary>
public sealed record ScenePhotoStorageDescription(string Text);
