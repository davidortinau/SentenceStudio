using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Speech;
using SentenceStudio.Services.Speech;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>
/// Non-UI platform audio player for one prepared clip (AVAudioPlayer on iOS,
/// MediaPlayer on Android). Rate is applied at playback, preserving pitch.
/// Implementations raise <see cref="Ended"/> when a clip plays to its end.
/// </summary>
public interface INativeShadowingPlayer : IDisposable
{
    /// <summary>Replaces any loaded clip. False when the bytes cannot be decoded.</summary>
    bool Load(byte[] audio);
    bool Play(float rate);
    void Pause();
    /// <summary>Seeks to a fraction 0..1 of the duration.</summary>
    void Seek(double fraction);
    /// <summary>Stops playback and releases the loaded clip.</summary>
    void Stop();
    bool IsLoaded { get; }
    bool IsPlaying { get; }
    double DurationSeconds { get; }
    double PositionSeconds { get; }
    event Action? Ended;

    /// <summary>
    /// Shadowing's section end: the player pauses itself when playback reaches
    /// <paramref name="endFraction"/> (0..1 of the duration) and raises <see cref="RangeEnded"/>;
    /// null plays to the clip end. The player stops at B, not the presenter's position tick,
    /// which is too coarse. A player without it plays on, and the presenter's tick stops it.
    /// </summary>
    void SetRangeEnd(double? endFraction) { }

    /// <summary>Raised once when playback reaches the range end set by <see cref="SetRangeEnd"/>.</summary>
    event Action? RangeEnded { add { } remove { } }
}

/// <summary>
/// The loudness of a clip as <paramref name="barCount"/> bar heights 0..1, so the Shadowing
/// waveform shows where the words fall. Null when the clip cannot be measured; the
/// placeholder bars are drawn then.
/// </summary>
public interface INativeClipWaveform
{
    Task<float[]?> MeasureAsync(byte[] audio, int barCount, CancellationToken cancellationToken);
}

/// <summary>The shared MP3 decoder (NAudio with the managed NLayer decoder) on every head.</summary>
internal sealed class NativeClipWaveform(AudioAnalyzer analyzer, ILogger<NativeClipWaveform> logger)
    : INativeClipWaveform
{
    public async Task<float[]?> MeasureAsync(byte[] audio, int barCount, CancellationToken cancellationToken)
    {
        if (audio.Length == 0 || barCount <= 0)
            return null;
        try
        {
            using var stream = new MemoryStream(audio, writable: false);
            var values = await analyzer.GetWaveformAsync(stream, barCount, cancellationToken)
                .ConfigureAwait(false);
            return ShadowingSectionRules.NormalizeBars(values);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The clip still plays; the placeholder bars are drawn instead.
            logger.LogWarning("Shadowing could not measure the clip's waveform: {Failure}.", ex.GetType().Name);
            return null;
        }
    }
}

/// <summary>Default when a head has no player: every sentence reports failed audio.</summary>
internal sealed class UnavailableNativeShadowingPlayer : INativeShadowingPlayer
{
    public bool Load(byte[] audio) => false;
    public bool Play(float rate) => false;
    public void Pause() { }
    public void Seek(double fraction) { }
    public void Stop() { }
    public bool IsLoaded => false;
    public bool IsPlaying => false;
    public double DurationSeconds => 0;
    public double PositionSeconds => 0;
    public event Action? Ended { add { } remove { } }
    public void Dispose() { }
}

public enum NativeSpeechClipStatus { Ready, Offline, Failed }

/// <summary>
/// A clip, and for Shadowing the provider's character timings of the same synthesis (null when
/// the clip has none: an older cached clip whose new synthesis failed, or another activity).
/// </summary>
public sealed record NativeSpeechClip(
    NativeSpeechClipStatus Status, byte[]? Audio = null, IReadOnlyList<CharacterTimestamp>? Timings = null);

/// <summary>
/// The timings of a cached Shadowing clip, beside it in AudioCache as "&lt;clip&gt;.timings.json".
/// Device-only: the history entry syncs, this file does not.
/// </summary>
internal sealed class NativeShadowingTimingsFile
{
    /// <summary>The phrase's fingerprint (<see cref="TimestampedSpeech.TranscriptSha256"/>).</summary>
    public string TextSha256 { get; set; } = string.Empty;
    public List<CharacterTimestamp> Characters { get; set; } = [];
}

public interface INativeShadowingSpeech
{
    /// <summary>The learner asked for the audio again: the next fetch reaches the server even right after it did not answer.</summary>
    void TryServerAgain() { }

    /// <summary>
    /// Target-language audio for <paramref name="text"/> with the owner's voice for
    /// <paramref name="language"/>: the owner's cached clip first, else API synthesis
    /// (cached for next time). Offline when uncached and the server is unreachable.
    /// </summary>
    Task<NativeSpeechClip> GetAsync(
        string owner, string text, string language, CancellationToken cancellationToken);

    /// <summary>
    /// The same, for a specific stored voice (a history entry's own voice). A synced history
    /// entry whose clip is not on this device is synthesized again and the entry points at the
    /// new clip (docs/sync-all-tables-plan.md D4).
    /// </summary>
    Task<NativeSpeechClip> GetForVoiceAsync(
        string owner, string text, string language, string? voiceId,
        CancellationToken cancellationToken) =>
        GetAsync(owner, text, language, cancellationToken);

    /// <summary>
    /// Shadowing's clip with its character timings: a cached clip with its timings file; else one
    /// timed synthesis, which replaces a cached clip that has none so audio and timings match; else
    /// the clip without timings (a cached one, or the untimed path when the server cannot time).
    /// </summary>
    Task<NativeSpeechClip> GetTimedAsync(
        string owner, string text, string language, CancellationToken cancellationToken) =>
        GetAsync(owner, text, language, cancellationToken);
}

/// <summary>
/// The native TTS path used by the quiz (activities.md 1.6): owner-scoped
/// StreamHistory cache under AppData/AudioCache, then the owner-bound
/// /api/v1/speech/synthesize call. Synthesized audio is cached per phrase and
/// voice; speed is not part of the cache key because it is applied at playback.
/// </summary>
public sealed class NativeShadowingSpeech(
    NativeActivityOwner owner,
    IConnectivityService connectivity,
    IFileSystemService files,
    SpeechVoicePreferences voices,
    IStreamHistoryStore history,
    ILogger<NativeShadowingSpeech> logger,
    INativeQuizSpeechSource? speech = null,
    IAuthService? auth = null) : INativeShadowingSpeech
{
    private const int MaxAudioBytes = 8 * 1024 * 1024;

    public void TryServerAgain() => speech?.TryServerAgain();

    public Task<NativeSpeechClip> GetAsync(
        string userId, string text, string language, CancellationToken cancellationToken) =>
        GetCoreAsync(userId, text, voices.GetVoiceForLanguage(language), cancellationToken);

    public async Task<NativeSpeechClip> GetTimedAsync(
        string userId, string text, string language, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var voice = voices.GetVoiceForLanguage(language);
        if (string.IsNullOrWhiteSpace(text) || !owner.IsActive(userId))
            return new(NativeSpeechClipStatus.Failed);
        var cached = await history.GetStreamHistoryByPhraseAndVoiceAsync(text, voice);
        if (!owner.IsActive(userId))
            return new(NativeSpeechClipStatus.Failed);
        var ownEntry = cached?.UserProfileId == userId ? cached : null;
        var cachedPath = ownEntry is null ? null
            : CachedAudioPath(ownEntry.AudioFilePath) ?? CachedAudioPath(StreamHistory.RegeneratedClipFileName(ownEntry.Id));
        byte[]? cachedAudio = null;
        if (cachedPath is not null)
        {
            try
            {
                await using var stream = File.OpenRead(cachedPath);
                cachedAudio = await ReadLimitedAsync(stream, cancellationToken);
                if (cachedAudio is { Length: > 0 } && await ReadTimingsAsync(cachedPath, text, cancellationToken) is { } timings)
                    return new(NativeSpeechClipStatus.Ready, cachedAudio, timings);
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Shadowing could not read a cached clip; synthesizing again.");
                cachedAudio = null;
            }
        }

        if (connectivity.IsInternetAvailable && speech is not null && auth?.IsSignedIn == true)
        {
            SynthesizeTimestampedResponse? response = null;
            try
            {
                response = await speech.SynthesizeTimedAsync(userId, text, voice, cancellationToken);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null)
            {
                logger.LogWarning("Shadowing timed speech: the server was unreachable.");
                return cachedAudio is { Length: > 0 }
                    ? new(NativeSpeechClipStatus.Ready, cachedAudio)
                    : new(NativeSpeechClipStatus.Offline);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The server is up but slow: the cached clip, else the untimed path below.
                logger.LogWarning("Shadowing timed speech timed out.");
            }
            catch (Exception ex) when (ex is HttpRequestException or UnauthorizedAccessException
                or InvalidOperationException or System.Text.Json.JsonException)
            {
                // The phrase is learner content; only the failure type is logged.
                logger.LogWarning("Shadowing timed speech failed: {Failure}.", ex.GetType().Name);
            }
            if (!owner.IsActive(userId))
                return new(NativeSpeechClipStatus.Failed);
            if (response is not null && NativeReadingAudioSource.TryDecode(response.AudioUrl, out var audio)
                && response.Characters is { Count: > 0 } characters)
            {
                var use = TimestampedSpeech.Classify(response, text);
                if (use == TimestampedClipUse.Reject)
                    logger.LogWarning("Shadowing timed speech was for other text than the sentence; not used.");
                else if (!ShadowingSectionRules.TimingsMatch(text, characters.Select(c => c.Char)))
                {
                    // Timings that do not spell the sentence would never give words; keep nothing.
                    logger.LogWarning("Shadowing timed speech characters do not match the sentence; played untimed.");
                    return new(NativeSpeechClipStatus.Ready, audio);
                }
                else
                {
                    if (use == TimestampedClipUse.Keep)
                        await KeepTimedAsync(userId, text, voice, ownEntry, cachedPath, audio, characters, cancellationToken);
                    else
                        logger.LogWarning("Shadowing played a timed clip not confirmed in the requested voice without caching it.");
                    return new(NativeSpeechClipStatus.Ready, audio, characters);
                }
            }
        }

        // No timings to be had: the cached clip as it is, or the untimed path.
        return cachedAudio is { Length: > 0 }
            ? new(NativeSpeechClipStatus.Ready, cachedAudio)
            : await GetCoreAsync(userId, text, voice, cancellationToken);
    }

    // The clip and its timings replace a cached clip without timings in place (the history entry,
    // synced, stays as it is), or go where the untimed path would put a new clip.
    private async Task KeepTimedAsync(
        string userId, string text, string voice, StreamHistory? ownEntry, string? cachedPath,
        byte[] audio, IReadOnlyList<CharacterTimestamp> characters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var directory = Path.Combine(files.AppDataDirectory, "AudioCache");
            Directory.CreateDirectory(directory);
            var path = cachedPath
                ?? (ownEntry is not null
                    ? Path.Combine(directory, StreamHistory.RegeneratedClipFileName(ownEntry.Id))
                    : Path.Combine(directory, $"shadow_{Guid.NewGuid():N}.mp3"));
            // Timings first, then the clip: a clip whose timings file is missing is timed again,
            // never paired with another clip's timings.
            if (!DeleteTimings(path))
                return;
            await File.WriteAllBytesAsync(path, audio, CancellationToken.None);
            await File.WriteAllTextAsync(TimingsPath(path), NativeJson.Serialize(new NativeShadowingTimingsFile
            {
                TextSha256 = TimestampedSpeech.TranscriptSha256(text),
                Characters = [.. characters]
            }, NativeJson.Default), CancellationToken.None);
            if (ownEntry is null && owner.IsActive(userId))
                await history.SaveStreamHistoryAsync(new StreamHistory
                {
                    UserProfileId = userId,
                    Phrase = text,
                    VoiceId = voice,
                    AudioFilePath = path,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The clip still plays with its timings this time.
            logger.LogWarning(ex, "Shadowing could not cache a timed clip.");
        }
    }

    private async Task<IReadOnlyList<CharacterTimestamp>?> ReadTimingsAsync(
        string clipPath, string text, CancellationToken cancellationToken)
    {
        var path = TimingsPath(clipPath);
        if (!File.Exists(path))
            return null;
        try
        {
            var file = NativeJson.Deserialize<NativeShadowingTimingsFile>(
                await File.ReadAllTextAsync(path, cancellationToken), NativeJson.Default);
            return file is { Characters.Count: > 0 }
                && string.Equals(file.TextSha256, TimestampedSpeech.TranscriptSha256(text), StringComparison.OrdinalIgnoreCase)
                    ? file.Characters : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            logger.LogWarning("Shadowing could not read a clip's timings: {Failure}.", ex.GetType().Name);
            return null;
        }
    }

    private static string TimingsPath(string clipPath) => clipPath + ".timings.json";

    private bool DeleteTimings(string clipPath)
    {
        try
        {
            File.Delete(TimingsPath(clipPath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Shadowing could not remove old clip timings: {Failure}.", ex.GetType().Name);
            return false;
        }
    }

    public Task<NativeSpeechClip> GetForVoiceAsync(
        string userId, string text, string language, string? voiceId,
        CancellationToken cancellationToken) =>
        GetCoreAsync(userId, text,
            string.IsNullOrWhiteSpace(voiceId) ? voices.GetVoiceForLanguage(language) : voiceId,
            cancellationToken);

    private async Task<NativeSpeechClip> GetCoreAsync(
        string userId, string text, string voice, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text) || !owner.IsActive(userId))
            return new(NativeSpeechClipStatus.Failed);
        var cached = await history.GetStreamHistoryByPhraseAndVoiceAsync(text, voice);
        if (!owner.IsActive(userId))
            return new(NativeSpeechClipStatus.Failed);
        if (cached?.UserProfileId == userId
            && (CachedAudioPath(cached.AudioFilePath)
                ?? CachedAudioPath(StreamHistory.RegeneratedClipFileName(cached.Id))) is { } cachedPath)
        {
            try
            {
                await using var stream = File.OpenRead(cachedPath);
                if (await ReadLimitedAsync(stream, cancellationToken) is { Length: > 0 } bytes)
                    return new(NativeSpeechClipStatus.Ready, bytes);
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Shadowing could not read a cached clip; synthesizing again.");
            }
        }

        if (!connectivity.IsInternetAvailable || speech is null || auth?.IsSignedIn != true)
            return new(NativeSpeechClipStatus.Offline);
        byte[]? audio;
        bool mustNotKeep;
        try
        {
            using var stream = await speech.SynthesizeAsync(userId, text, voice, cancellationToken);
            audio = stream is null ? null : await ReadLimitedAsync(stream, cancellationToken);
            mustNotKeep = SentenceStudio.Services.Api.SpeechClipStream.MustNotKeep(stream);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            logger.LogWarning("Shadowing speech server was unreachable.");
            return new(NativeSpeechClipStatus.Offline);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Shadowing speech synthesis timed out.");
            return new(NativeSpeechClipStatus.Offline);
        }
        catch (Exception ex) when (ex is HttpRequestException or UnauthorizedAccessException
            or InvalidOperationException or System.Text.Json.JsonException)
        {
            // The synthesized text is learner content; only the failure type is logged.
            logger.LogError("Shadowing speech synthesis failed: {Failure}.", ex.GetType().Name);
            return new(NativeSpeechClipStatus.Failed);
        }
        if (audio is not { Length: > 0 } || !owner.IsActive(userId))
            return new(NativeSpeechClipStatus.Failed);
        if (mustNotKeep)
        {
            // The API did not confirm this voice (its default voice, or an older server that does
            // not say): play it, but keep no file or entry that would later serve it as this voice.
            logger.LogWarning("Shadowing played a clip not confirmed in the requested voice without caching it.");
            return new(NativeSpeechClipStatus.Ready, audio);
        }

        // The cache write belongs to the caller's operation: once that is cancelled (Back, a
        // closed page, a disposed presenter) nothing is written, and once started it is not cut
        // short, so no partial clip and no clip without its history entry is left behind.
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var directory = Path.Combine(files.AppDataDirectory, "AudioCache");
            Directory.CreateDirectory(directory);
            if (cached?.UserProfileId == userId)
            {
                // The owner's entry exists but its clip is not on this device (another device
                // made it): keep this copy under the entry's derived name and leave the synced
                // entry unchanged, so devices do not keep sending each other to synthesize again.
                await File.WriteAllBytesAsync(
                    Path.Combine(directory, StreamHistory.RegeneratedClipFileName(cached.Id)),
                    audio, CancellationToken.None);
                return new(NativeSpeechClipStatus.Ready, audio);
            }
            var path = Path.Combine(directory, $"shadow_{Guid.NewGuid():N}.mp3");
            await File.WriteAllBytesAsync(path, audio, CancellationToken.None);
            if (owner.IsActive(userId))
                await history.SaveStreamHistoryAsync(new StreamHistory
                    {
                        UserProfileId = userId,
                        Phrase = text,
                        VoiceId = voice,
                        AudioFilePath = path,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The clip still plays without a cache entry.
            logger.LogWarning(ex, "Shadowing could not cache a synthesized clip.");
        }
        return new(NativeSpeechClipStatus.Ready, audio);
    }

    /// <summary>
    /// The cached clip inside the current AudioCache directory. iOS moves the app
    /// sandbox between installs, so a stored absolute path is resolved by its file
    /// name under today's AppData directory; nothing outside that directory is read.
    /// </summary>
    private string? CachedAudioPath(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return null;
        try
        {
            var directory = Path.GetFullPath(Path.Combine(files.AppDataDirectory, "AudioCache"));
            var name = Path.GetFileName(stored);
            if (string.IsNullOrWhiteSpace(name))
                return null;
            var path = Path.GetFullPath(Path.Combine(directory, name));
            return path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && File.Exists(path)
                && new FileInfo(path).Length is > 0 and <= MaxAudioBytes
                    ? path : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException
            or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<byte[]?> ReadLimitedAsync(
        Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxAudioBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
