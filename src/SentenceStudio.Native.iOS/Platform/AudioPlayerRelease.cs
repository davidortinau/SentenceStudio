using AVFoundation;
using CoreFoundation;
using Foundation;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>Lets go of an AVAudioPlayer that is done with.</summary>
internal static class AudioPlayerRelease
{
    /// <summary>
    /// Stops the player now and disposes it on the main queue afterwards. AVAudioPlayer reports the
    /// end of a clip on the main thread, and the iOS bindings end the app when the player is disposed
    /// before that report has returned, which is what starting the next clip from it would do.
    /// The caller has already taken its own handlers off the player.
    /// </summary>
    public static void StopAndRelease(AVAudioPlayer player, NSData? data)
    {
        player.Stop();
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            player.Dispose();
            data?.Dispose();
        });
    }
}
