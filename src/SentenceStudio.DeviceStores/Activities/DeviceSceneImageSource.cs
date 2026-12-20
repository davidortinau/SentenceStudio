using SentenceStudio.Contracts.Media;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// The shared Scene page's image sources on a device (MAUI): a link is its URL; a stored photo is
/// the device's copy (downloaded once through the device sync) as a data URL, so it shows offline.
/// </summary>
public sealed class DeviceSceneImageSource(IDeviceScenePhotoLoader photos, IUserScopeProvider scope) : ISceneImageSource
{
    public async Task<string?> SourceAsync(SceneImage image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!ScenePhotos.IsStored(image.Url))
            return LinkSceneImageSource.Link(image);
        if (!scope.TryGetUserProfileId(out var owner) || string.IsNullOrWhiteSpace(owner)
            || await photos.LoadAsync(owner, image.Id, image.Url!, cancellationToken).ConfigureAwait(false)
                is not { Length: > 0 } bytes
            || ScenePhotos.DetectExtension(bytes) is not { } extension)
            return null;
        return $"data:{ScenePhotos.ContentType(extension)};base64,{Convert.ToBase64String(bytes)}";
    }
}
