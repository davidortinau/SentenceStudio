using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ElevenLabs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Speech;
using SentenceStudio.Data;
using SentenceStudio.Models;
using SentenceStudio.Services;
using SentenceStudio.Services.Speech;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Source ElevenLabsSpeechService.GenerateTimestampedAudioAsync through the
/// owner-bound API (POST /api/v1/speech/synthesize-timestamped, which itself
/// scopes the resource by the caller). The source default voice "jiyoung",
/// stability 0.5, similarity 0.75 and speed 1.0 are kept, and so is its
/// AppData cache key (timestamped_{resource}_{voice}_{speed:F1}.mp3/.json).
/// </summary>
public sealed class NativeReadingAudioSource(
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    IHttpMessageHandlerFactory handlers,
    IFileSystemService files,
    ILogger<NativeReadingAudioSource> logger,
    Uri apiRoot,
    NativeServerReachability? reachability = null) : INativeReadingAudioSource
{
    public const string SourceVoice = "jiyoung";
    private const int MaxAudioBytes = 32 * 1024 * 1024;

    /// <summary>The server allows up to five minutes for a long transcript.</summary>
    public static TimeSpan Timeout { get; } = TimeSpan.FromMinutes(5);

    public async Task<TimestampedAudio?> GetAsync(
        string owner, LearningResource resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        var stamp = scope.CaptureStamp();
        bool HasOwner() =>
            !string.IsNullOrWhiteSpace(owner)
            && stamp.PublishedOwner == owner && scope.IsCurrent(stamp)
            && scope.TryGetUserProfileId(out var active) && active == owner
            && preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty) == owner
            && auth.IsSignedIn;
        if (!HasOwner() || resource.UserProfileId != owner
            || string.IsNullOrEmpty(resource.Transcript) || string.IsNullOrWhiteSpace(resource.Id))
            throw new UnauthorizedAccessException("Reading audio needs the resource's active owner.");

        var key = $"timestamped_{resource.Id}_{SourceVoice}_{1.0f:F1}";
        var audioPath = Path.Combine(files.AppDataDirectory, key + ".mp3");
        var metaPath = Path.Combine(files.AppDataDirectory, key + ".json");
        if (await ReadCacheAsync(audioPath, metaPath, resource.Transcript, cancellationToken) is { } cached)
            return cached;

        var bearer = new OwnerBoundNativeAiBearerHandler(auth, apiRoot, owner, HasOwner)
        {
            InnerHandler = handlers.CreateHandler(OwnerBoundNativeAiGateway.ClientName)
        };
        using var client = new HttpClient(bearer, disposeHandler: false)
        {
            BaseAddress = apiRoot,
            Timeout = Timeout
        };
        SynthesizeTimestampedResponse? response;
        try
        {
            using var reply = await client.PostAsJsonAsync("/api/v1/speech/synthesize-timestamped",
                new SynthesizeTimestampedRequest
                {
                    ResourceId = resource.Id,
                    VoiceId = SourceVoice,
                    Stability = 0.5f,
                    SimilarityBoost = 0.75f,
                    Speed = 1.0f
                }, NativeJson.Info<SynthesizeTimestampedRequest>(NativeJson.Web), cancellationToken);
            reachability?.RecordResponse();
            if (!reply.IsSuccessStatusCode)
            {
                logger.LogWarning("Timestamped speech returned {Status}.", (int)reply.StatusCode);
                return null;
            }
            response = await reply.Content.ReadFromJsonAsync(NativeJson.Info<SynthesizeTimestampedResponse>(NativeJson.Web), cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            reachability?.RecordFailure();
            throw;
        }
        if (!HasOwner())
            throw new UnauthorizedAccessException("Reading audio owner changed during synthesis.");
        if (response is null || !TryDecode(response.AudioUrl, out var bytes))
            return null;
        // The API synthesized its own copy of the transcript; timings for other text would not line
        // up with what this device shows, so such a clip is neither played nor kept.
        var use = TimestampedSpeech.Classify(response, resource.Transcript);
        if (use == TimestampedClipUse.Reject)
        {
            logger.LogWarning("Timestamped speech is for a different transcript than this device has; not used.");
            return null;
        }

        var characters = TimestampedSpeech.ToCharacters(response.Characters ?? []);
        var audio = new TimestampedAudio
        {
            AudioData = bytes,
            Characters = characters,
            FullTranscript = resource.Transcript,
            Duration = response.DurationSeconds
        };
        // An older server (no fingerprint or voice) or the API's default voice instead of the source
        // voice: play it, but do not keep it under this resource and voice.
        if (use == TimestampedClipUse.Keep)
            await WriteCacheAsync(audioPath, metaPath, audio, cancellationToken);
        else
            logger.LogWarning(
                "Timestamped speech was not cached (transcript verified: {Verified}, voice used: {VoiceUsed}, substituted: {Substituted}).",
                !string.IsNullOrEmpty(response.TranscriptSha256), response.VoiceId ?? "not reported",
                response.VoiceSubstituted?.ToString() ?? "not reported");
        return audio;
    }

    internal static bool TryDecode(string? dataUri, out byte[] bytes)
    {
        bytes = [];
        const string prefix = "base64,";
        var start = dataUri?.IndexOf(prefix, StringComparison.Ordinal) ?? -1;
        if (dataUri is null || !dataUri.StartsWith("data:audio/", StringComparison.Ordinal) || start < 0)
            return false;
        try
        {
            bytes = Convert.FromBase64String(dataUri[(start + prefix.Length)..]);
            return bytes.Length is > 0 and <= MaxAudioBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>ElevenLabs characters from second timings (the shared <see cref="TimestampedSpeech"/> helper).</summary>
    internal static TimestampedTranscriptCharacter[] ToCharacters(
        IEnumerable<(string Character, double Start, double End)> items) =>
        TimestampedSpeech.ToCharacters(items);

    private async Task<TimestampedAudio?> ReadCacheAsync(
        string audioPath, string metaPath, string transcript, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(audioPath) || !File.Exists(metaPath))
                return null;
            var meta = NativeJson.Deserialize<CacheMeta>(
                await File.ReadAllTextAsync(metaPath, cancellationToken), NativeJson.Default);
            var bytes = await File.ReadAllBytesAsync(audioPath, cancellationToken);
            // A transcript edit invalidates the cached timings.
            // A clip made before the API stopped speaking section titles and speaker names
            // (issue 873) is made again once.
            if (meta is null || meta.Transcript != transcript || !meta.SpokenLinesOnly || bytes.Length == 0)
                return null;
            return new TimestampedAudio
            {
                AudioData = bytes,
                Characters = CacheMeta.FromCache(meta.Characters),
                FullTranscript = transcript,
                Duration = meta.Duration
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Cached reading audio could not be read; generating again.");
            return null;
        }
    }

    private async Task WriteCacheAsync(
        string audioPath, string metaPath, TimestampedAudio audio, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllBytesAsync(audioPath, audio.AudioData, cancellationToken);
            await File.WriteAllTextAsync(metaPath, NativeJson.Serialize(new CacheMeta
            {
                Characters = CacheMeta.ToCache(audio.Characters),
                Duration = audio.Duration,
                Transcript = audio.FullTranscript,
                SpokenLinesOnly = true
            }, NativeJson.Default), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Source: continue without caching.
            logger.LogWarning(ex, "Reading audio could not be cached.");
        }
    }

    internal sealed class CacheMeta
    {
        public CachedCharacter[]? Characters { get; set; }
        public double Duration { get; set; }
        public string Transcript { get; set; } = string.Empty;
        public bool SpokenLinesOnly { get; set; }

        internal static CachedCharacter[] ToCache(TimestampedTranscriptCharacter[]? characters) =>
            (characters ?? []).Select(c => new CachedCharacter
            {
                Character = c.Character,
                StartTime = c.StartTime,
                EndTime = c.EndTime
            }).ToArray();

        internal static TimestampedTranscriptCharacter[] FromCache(CachedCharacter[]? characters) =>
            TimestampedSpeech.ToCharacters((characters ?? []).Select(c => (c.Character ?? string.Empty, c.StartTime, c.EndTime)));
    }

    // The ElevenLabs character type has private setters that the JSON source generator cannot set,
    // so the cache file stores this copy. The property names match the earlier cache files.
    internal sealed class CachedCharacter
    {
        [JsonPropertyName("character")]
        public string? Character { get; set; }

        [JsonPropertyName("character_start_times_seconds")]
        public double StartTime { get; set; }

        [JsonPropertyName("character_end_times_seconds")]
        public double EndTime { get; set; }
    }
}

public static class NativeReadingAudioRegistration
{
    public static IServiceCollection AddOwnerBoundNativeReadingAudio(
        this IServiceCollection services, Uri apiRoot)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!apiRoot.IsAbsoluteUri || apiRoot.Scheme is not ("http" or "https"))
            throw new ArgumentException("Reading audio needs the configured API origin.", nameof(apiRoot));
        services.Replace(ServiceDescriptor.Singleton<INativeReadingAudioSource>(sp =>
            new NativeReadingAudioSource(
                sp.GetRequiredService<IAuthService>(),
                sp.GetRequiredService<IPreferencesService>(),
                sp.GetRequiredService<DeviceUserScopeProvider>(),
                sp.GetRequiredService<IHttpMessageHandlerFactory>(),
                sp.GetRequiredService<IFileSystemService>(),
                sp.GetRequiredService<ILogger<NativeReadingAudioSource>>(),
                apiRoot,
                sp.GetService<NativeServerReachability>())));
        return services;
    }
}
