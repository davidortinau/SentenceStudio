namespace SentenceStudio.DeviceData.Media;

/// <summary>
/// Stored scene photos for the signed-in learner (<see cref="DeviceScenePhotos.LoadAsync"/>), over
/// the device sync's own connection and token. The device sync services implement it.
/// </summary>
public interface IDeviceScenePhotoLoader
{
    /// <summary>The photo of row <paramref name="id"/>: this device's copy, else downloaded; null when it cannot be had now.</summary>
    Task<byte[]?> LoadAsync(string owner, string id, string url, CancellationToken cancellationToken);
}
