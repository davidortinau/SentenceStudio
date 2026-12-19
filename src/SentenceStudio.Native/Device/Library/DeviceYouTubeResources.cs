using SentenceStudio.Native.Features.Import;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>YouTube import on the device data layer: the profile's target language and the video
/// resource, written as one <c>resource.create</c> by <see cref="DeviceResourceStore"/>.</summary>
public sealed class DeviceYouTubeResources(DeviceResourceStore store) : INativeYouTubeResources
{
    public Task<string?> GetTargetLanguageAsync(string owner, CancellationToken cancellationToken) =>
        store.GetOwnerTargetLanguageAsync(owner, cancellationToken);

    public async Task<string?> SaveVideoResourceAsync(
        string owner, LearningResource resource, CancellationToken cancellationToken) =>
        (await store.SaveVideoResourceAsync(owner, resource, cancellationToken)).ResourceId;
}
