#nullable enable

namespace SentenceStudio.Abstractions;

public enum VoiceRecordingStart
{
    Started,
    /// <summary>The learner, or the system, refused the microphone.</summary>
    Denied,
    /// <summary>No microphone, or it could not be opened.</summary>
    Failed,
}

/// <summary>
/// Records the learner's voice to be played back to them. One recording at a time, held in memory on
/// the learner's own device (in the browser, on the web) and never sent anywhere.
/// </summary>
public interface IVoiceRecorder
{
    /// <summary>The recording played to its end.</summary>
    event Action? PlaybackEnded;

    /// <summary>Asks for the microphone if need be, which can take as long as the learner likes, and records.</summary>
    Task<VoiceRecordingStart> StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops and keeps what was said, in place of an earlier recording. False when nothing was recorded.</summary>
    Task<bool> StopAsync();

    /// <summary>Plays the recording. False when there is none or it cannot be played.</summary>
    Task<bool> PlayAsync();

    Task StopPlaybackAsync();

    /// <summary>Stops everything and forgets the recording. The recorder can be used again after it.</summary>
    Task DiscardAsync();
}
