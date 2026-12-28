using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System.Net.Http.Json;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Contracts.Speech;

namespace SentenceStudio.Native.Adapters;

public interface INativeQuizSpeechSource
{
    /// <summary>The learner asked to try again: the next request is sent even right after the server did not answer.</summary>
    void TryServerAgain() { }

    Task<Stream?> SynthesizeAsync(
        string owner, string promptText, string voiceId, CancellationToken cancellationToken);
    Task<IReadOnlyList<NativeQuizVoice>> GetVoicesAsync(
        string owner, string language, CancellationToken cancellationToken);

    /// <summary>
    /// One phrase with character timings (POST /api/v1/speech/synthesize-timestamped with Text),
    /// in the voice settings /synthesize uses so it sounds the same. Null when the server answered
    /// without a clip (an older server refuses Text) or timing ran out of time shortly before; a
    /// connection failure or a timeout throws.
    /// </summary>
    Task<SynthesizeTimestampedResponse?> SynthesizeTimedAsync(
        string owner, string text, string voiceId, CancellationToken cancellationToken) =>
        Task.FromResult<SynthesizeTimestampedResponse?>(null);
}

/// <summary>An API voice (/api/v1/speech/voices). Gender is optional; How Do You Say shows it after the name.</summary>
public sealed record NativeQuizVoice(string Id, string Name, string Language, string? Gender = null);

internal sealed record NativeQuizVoiceResponse(IReadOnlyList<NativeQuizVoice> Voices);

public sealed class NativeQuizSpeechSource(
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    IHttpMessageHandlerFactory handlers,
    ILogger<SpeechGatewayClient> logger,
    Uri apiRoot,
    TimeSpan? timeout = null,
    NativeServerReachability? reachability = null,
    TimeSpan? timedTimeout = null) : INativeQuizSpeechSource
{
    // After a timed phrase ran out of time, the next ones skip the timing for a while instead of
    // each waiting it out. Kept apart from the server's own reachability: plain speech still works.
    private readonly NativeServerReachability _timing = new();

    /// <summary>Bounded wait for synthesized prompt audio or the voice list.</summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(10);

    private TimeSpan SpeechTimeout => timeout ?? DefaultTimeout;

    public void TryServerAgain() => reachability?.Forget();

    public async Task<Stream?> SynthesizeAsync(
        string owner, string promptText, string voiceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stamp = scope.CaptureStamp();
        bool HasOwner() =>
            !string.IsNullOrWhiteSpace(owner)
            && string.Equals(stamp.PublishedOwner, owner, StringComparison.Ordinal)
            && scope.IsCurrent(stamp)
            && scope.TryGetUserProfileId(out var active)
            && string.Equals(active, owner, StringComparison.Ordinal)
            && string.Equals(
                preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
                owner, StringComparison.Ordinal)
            && auth.IsSignedIn;

        if (!HasOwner() || string.IsNullOrWhiteSpace(promptText)
            || string.IsNullOrWhiteSpace(voiceId))
            throw new UnauthorizedAccessException("Quiz speech needs an authenticated owner and a prompt.");

        FailFastWhenRecentlyUnreachable();
        using var client = CreateClient(owner, HasOwner);
        var gateway = new SpeechGatewayClient(new SpeechApiClient(client), logger);
        var audio = await ObserveAsync(() => gateway.SynthesizeAsync(
            promptText, voiceId, cancellationToken: cancellationToken), cancellationToken);
        if (!HasOwner())
        {
            audio?.Dispose();
            throw new UnauthorizedAccessException("Quiz speech owner changed during synthesis.");
        }
        return audio;
    }

    public async Task<SynthesizeTimestampedResponse?> SynthesizeTimedAsync(
        string owner, string text, string voiceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stamp = scope.CaptureStamp();
        bool HasOwner() =>
            !string.IsNullOrWhiteSpace(owner)
            && stamp.PublishedOwner == owner && scope.IsCurrent(stamp)
            && scope.TryGetUserProfileId(out var active) && active == owner
            && preferences.Get(ActiveProfile.PreferenceKey, string.Empty) == owner
            && auth.IsSignedIn;
        if (!HasOwner() || string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(voiceId))
            throw new UnauthorizedAccessException("Timed speech needs an authenticated owner and a phrase.");

        FailFastWhenRecentlyUnreachable();
        if (_timing.IsRecentlyUnreachable)
            return null;
        // Timing a phrase is slower than speaking it (a voice lookup, then synthesis with
        // alignment), so it gets its own wait; Shadowing has no question waiting on it.
        using var client = CreateClient(owner, HasOwner, timedTimeout ?? TimedSpeechTimeout);
        var response = await ObserveAsync(async () =>
        {
            using var reply = await client.PostAsJsonAsync("/api/v1/speech/synthesize-timestamped",
                new SynthesizeTimestampedRequest
                {
                    Text = text,
                    VoiceId = voiceId,
                    // /synthesize's defaults, so a timed phrase sounds like an untimed one.
                    Stability = 0.75f,
                    SimilarityBoost = 0.75f,
                    Speed = 1.0f
                }, NativeJson.Info<SynthesizeTimestampedRequest>(NativeJson.Web), cancellationToken);
            if (!reply.IsSuccessStatusCode)
            {
                logger.LogWarning("Timed speech returned {Status}.", (int)reply.StatusCode);
                return null;
            }
            return await reply.Content.ReadFromJsonAsync(
                NativeJson.Info<SynthesizeTimestampedResponse>(NativeJson.Web), cancellationToken);
        }, cancellationToken, onTimeout: _timing);
        if (!HasOwner())
            throw new UnauthorizedAccessException("Timed speech owner changed during synthesis.");
        return response;
    }

    public async Task<IReadOnlyList<NativeQuizVoice>> GetVoicesAsync(
        string owner, string language, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (language is not ("Korean" or "English" or "French" or "German" or "Spanish"))
            return [];
        var stamp = scope.CaptureStamp();
        bool HasOwner() =>
            !string.IsNullOrWhiteSpace(owner)
            && stamp.PublishedOwner == owner && scope.IsCurrent(stamp)
            && scope.TryGetUserProfileId(out var active) && active == owner
            && preferences.Get(ActiveProfile.PreferenceKey, string.Empty) == owner
            && auth.IsSignedIn;
        if (!HasOwner())
            throw new UnauthorizedAccessException("Voice discovery requires the active owner.");

        FailFastWhenRecentlyUnreachable();
        using var client = CreateClient(owner, HasOwner);
        var response = await ObserveAsync(() => client.GetFromJsonAsync(
            "/api/v1/speech/voices?language=" + language,
            NativeJson.Info<NativeQuizVoiceResponse>(NativeJson.Web), cancellationToken), cancellationToken);
        if (!HasOwner())
            throw new UnauthorizedAccessException("Voice discovery owner changed.");
        return response?.Voices ?? [];
    }

    /// <summary>
    /// Right after the server failed to answer (for example the pre-quiz sync timed out),
    /// take the existing no-audio / connection-error fallback now rather than after
    /// another full speech timeout.
    /// </summary>
    private void FailFastWhenRecentlyUnreachable()
    {
        if (reachability?.IsRecentlyUnreachable == true)
            throw new HttpRequestException(
                "Speech skipped: the server did not answer a recent request.",
                new TimeoutException());
    }

    // onTimeout: what a request that ran out of time says is not answering, when that is not the server.
    private async Task<T> ObserveAsync<T>(
        Func<Task<T>> send, CancellationToken cancellationToken, NativeServerReachability? onTimeout = null)
    {
        try
        {
            var result = await send();
            reachability?.RecordResponse();
            return result;
        }
        catch (HttpRequestException ex)
        {
            // A status code is an answer; only a connection failure opens the window.
            if (ex.StatusCode is null)
                reachability?.RecordFailure();
            else
                reachability?.RecordResponse();
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The HttpClient timeout elapsed: the server did not answer in time.
            (onTimeout ?? reachability)?.RecordFailure();
            throw;
        }
    }

    /// <summary>The wait for a timed phrase (<see cref="SynthesizeTimedAsync"/>).</summary>
    public static TimeSpan TimedSpeechTimeout { get; } = TimeSpan.FromSeconds(30);

    private HttpClient CreateClient(string owner, Func<bool> hasOwner, TimeSpan? wait = null)
    {
        var bearer = new OwnerBoundNativeAiBearerHandler(auth, apiRoot, owner, hasOwner)
        {
            InnerHandler = handlers.CreateHandler(OwnerBoundNativeAiGateway.ClientName)
        };
        // The handler factory owns the pooled inner pipeline. The quiz waits for autoplayed
        // prompt audio before presenting each question, so an unanswered request must fall
        // back to the existing no-audio state quickly rather than after 30 seconds.
        return new HttpClient(bearer, disposeHandler: false)
        {
            BaseAddress = apiRoot,
            Timeout = wait ?? SpeechTimeout
        };
    }
}

public static class NativeQuizSpeechRegistration
{
    public static IServiceCollection AddOwnerBoundNativeQuizSpeech(
        this IServiceCollection services, Uri apiRoot)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!apiRoot.IsAbsoluteUri
            || apiRoot.Scheme is not ("http" or "https"))
            throw new ArgumentException("Speech needs the configured API origin.", nameof(apiRoot));

        services.TryAddSingleton<INativeQuizSpeechSource>(sp =>
            new NativeQuizSpeechSource(
                sp.GetRequiredService<IAuthService>(),
                sp.GetRequiredService<IPreferencesService>(),
                sp.GetRequiredService<DeviceUserScopeProvider>(),
                sp.GetRequiredService<IHttpMessageHandlerFactory>(),
                sp.GetRequiredService<ILogger<SpeechGatewayClient>>(),
                apiRoot,
                reachability: sp.GetRequiredService<NativeServerReachability>()));
        services.TryAddSingleton<NativeServerReachability>();
        return services;
    }
}
