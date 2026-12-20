namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// Told that a device write queued a change for the owner, so the host can show "sync pending"
/// and confirm it. The native heads answer it with NativePendingWrites.
/// </summary>
public interface IDevicePendingWrites
{
    void MarkPending(string owner);
}
