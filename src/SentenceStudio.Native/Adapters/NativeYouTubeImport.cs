using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Runs the source Media Import page's calls for one verified owner. The video's metadata and
/// captions come from the shared <see cref="IYouTubeImportService"/> (YoutubeExplode, on the
/// device as on MAUI); the cleanup and the AI polish from the shared
/// <see cref="TranscriptFormattingService"/>, whose AI goes through the owner-bound API gateway;
/// the resource is written by the shared <see cref="LearningResourceRepository"/> to the owner's
/// device database for that owner. Channels and the import history come from the API, which
/// scopes them to the signed-in learner. The owner must be the published device owner and the
/// profile pointer before each call, or nothing is read or written; reads are checked again after.
/// </summary>
public sealed class NativeYouTubeImport(
    IServiceProvider services,
    DeviceUserScopeProvider userScope,
    IPreferencesService preferences,
    NativePendingWrites pendingWrites,
    IYouTubeImportService youtube,
    TranscriptFormattingService formatting,
    ILoggerFactory loggers,
    INativeYouTubeApi? api = null,
    SentenceStudio.Native.Device.Library.DeviceResourceStore? device = null) : INativeYouTubeImport
{
    private readonly ILogger logger = loggers.CreateLogger<NativeYouTubeImport>();

    // VideoImportStatus is the only enum these bodies carry; the generic converter writes the
    // same names as the non-generic factory and needs no runtime code generation.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter<VideoImportStatus>() },
        TypeInfoResolver = NativeJsonContext.Default
    };

    public async Task<string?> GetTargetLanguageAsync(string owner, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        // The device data layer reads the owner's own database; otherwise the shared repository does.
        if (device is not null)
        {
            var language = await device.GetOwnerTargetLanguageAsync(owner, cancellationToken);
            RequireOwner(owner);
            return language;
        }
        using var scope = services.CreateScope();
        var profile = await scope.ServiceProvider.GetRequiredService<UserProfileRepository>()
            .GetByIdAsync(owner, cancellationToken);
        RequireOwner(owner);
        return profile?.TargetLanguage;
    }

    public async Task<string?> GetVideoTitleAsync(
        string owner, string videoUrl, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        var video = await youtube.GetVideoMetadataAsync(videoUrl, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(owner);
        return video?.Title;
    }

    public async Task<IReadOnlyList<TranscriptTrack>> GetTracksAsync(
        string owner, string videoUrl, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        var tracks = await youtube.GetAvailableTranscriptsAsync(videoUrl, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(owner);
        return tracks ?? [];
    }

    public async Task<string> DownloadTranscriptAsync(
        string owner, TranscriptTrack track, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(track);
        RequireOwner(owner);
        var raw = await youtube.DownloadTranscriptTextAsync(track, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(owner);
        return formatting.SmartCleanup(raw, track.LanguageCode);
    }

    public async Task<string> PolishAsync(
        string owner, string transcript, string? languageCode, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        string polished;
        try
        {
            // The AI request goes out as this page's owner: once the device belongs to someone
            // else it is refused before it is sent, never sent with the other owner's token.
            using (NativeOwnerCall.Bind(owner))
                polished = await formatting.PolishWithAiAsync(transcript, languageCode, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !IsActiveOwner(owner))
        {
            // The shared service reports every failure as its own; an owner change is a refusal.
            throw new UnauthorizedAccessException("YouTube import requires the current device owner.", ex);
        }
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(owner);
        return polished;
    }

    public async Task<NativeYouTubeSaved> SaveResourceAsync(
        string owner, NativeYouTubeResourceDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        RequireOwner(owner);
        var stamp = userScope.CaptureStamp();
        if (stamp.PublishedOwner != owner)
            throw new UnauthorizedAccessException("YouTube import requires the published device owner.");
        var resource = new LearningResource
        {
            Title = draft.Title,
            MediaUrl = draft.MediaUrl,
            Transcript = draft.Transcript,
            MediaType = "Video",
            Language = draft.Language
        };
        string? id;
        if (device is not null)
        {
            // One resource.create on the device data layer.
            var created = await device.SaveVideoResourceAsync(owner, resource, cancellationToken);
            id = created.ResourceId;
        }
        else
        {
            using var scope = services.CreateScope();
            // The owner is passed explicitly: the repository writes only for it (empty refuses).
            id = await scope.ServiceProvider.GetRequiredService<LearningResourceRepository>()
                .SaveResourceAsync(resource, owner);
        }
        if (string.IsNullOrEmpty(id))
            throw new InvalidOperationException("Save returned no valid resource ID");
        // The row is committed on this device; record it for sync like every native write.
        try
        {
            pendingWrites.MarkPending(owner);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "YouTube import saved but sync tracking was not confirmed.");
        }
        if (IsActiveOwner(owner))
            return new NativeYouTubeSaved(id);
        logger.LogWarning("YouTube import saved, but the device owner changed: no result to show.");
        return new NativeYouTubeSaved(null);
    }

    public Task<IReadOnlyList<MonitoredChannel>> ListChannelsAsync(
        string owner, CancellationToken cancellationToken) =>
        CallAsync<IReadOnlyList<MonitoredChannel>>(owner, async (client, token) =>
            await client.GetFromJsonAsync("api/channels", NativeJson.Info<List<MonitoredChannel>>(Json), token) ?? [],
            cancellationToken);

    public Task UpdateChannelAsync(string owner, MonitoredChannel channel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return CallAsync(owner, async (client, token) =>
        {
            using var response = await client.PutAsJsonAsync(
                $"api/channels/{Uri.EscapeDataString(channel.Id)}", channel,
                NativeJson.Info<MonitoredChannel>(Json), token);
            await EnsureSuccessAsync(response, token);
            return true;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<NativeYouTubeImportRecord>> ListImportsAsync(
        string owner, CancellationToken cancellationToken) =>
        CallAsync<IReadOnlyList<NativeYouTubeImportRecord>>(owner, async (client, token) =>
            await client.GetFromJsonAsync("api/imports", NativeJson.Info<List<NativeYouTubeImportRecord>>(Json), token)
                ?? [],
            cancellationToken);

    public Task<IReadOnlyList<NativeYouTubeImportRecord>> ListLatestImportsForVideosAsync(
        string owner, IReadOnlyCollection<string> videoIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        var ids = videoIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
        {
            RequireOwner(owner);
            return Task.FromResult<IReadOnlyList<NativeYouTubeImportRecord>>([]);
        }
        var query = string.Join("&", ids.Select(id => "videoId=" + Uri.EscapeDataString(id)));
        var asked = ids.ToHashSet(StringComparer.Ordinal);
        return CallAsync<IReadOnlyList<NativeYouTubeImportRecord>>(owner, async (client, token) =>
        {
            var rows = await client.GetFromJsonAsync(
                $"api/imports?{query}", NativeJson.Info<List<NativeYouTubeImportRecord>>(Json), token) ?? [];
            // Only the videos asked for (an API before this lookup answers with the history).
            return rows.Where(row => row.VideoId is { } id && asked.Contains(id)).ToList();
        }, cancellationToken);
    }

    public Task RetryImportAsync(string owner, string importId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(importId);
        return CallAsync(owner, async (client, token) =>
        {
            using var response = await client.PostAsync(
                $"api/imports/{Uri.EscapeDataString(importId)}/retry", content: null, token);
            await EnsureSuccessAsync(response, token);
            return true;
        }, cancellationToken);
    }

    public Task<NativeYouTubeChannelAdded> AddChannelAsync(string owner, MonitoredChannel channel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return CallAsync(owner, async (client, token) =>
        {
            using var response = await client.PostAsJsonAsync("api/channels", channel, NativeJson.Info<MonitoredChannel>(Json), token);
            await EnsureSuccessAsync(response, token);
            var body = await response.Content.ReadAsStringAsync(token);
            // Unresolved: the server answers with the saved channel's fields plus
            // metadataResolved = false and its resolutionError.
            var saved = NativeJson.Deserialize<MonitoredChannel>(body, Json)
                ?? throw new InvalidOperationException("The server returned no channel.");
            using var document = JsonDocument.Parse(body);
            var resolved = !document.RootElement.TryGetProperty("metadataResolved", out var flag)
                || flag.ValueKind != JsonValueKind.False;
            var error = document.RootElement.TryGetProperty("resolutionError", out var reason)
                && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;
            return new NativeYouTubeChannelAdded(saved, resolved, error);
        }, cancellationToken);
    }

    public async Task<(bool Resolved, string? Error)> ResolveChannelAsync(string owner,
        MonitoredChannel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        RequireOwner(owner);
        var result = await Channels().ResolveChannelMetadataAsync(channel, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(owner);
        return (result.Success, result.Error);
    }

    public async Task<IReadOnlyList<NativeYouTubeVideo>> GetRecentVideosAsync(string owner,
        MonitoredChannel channel, int maxResults, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        RequireOwner(owner);
        var videos = await Channels().GetRecentVideosAsync(channel, maxResults, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        RequireOwner(owner);
        return videos.Select(video => new NativeYouTubeVideo(video.VideoId, video.Title, video.Url)).ToList();
    }

    public Task StartImportAsync(string owner, NativeYouTubeImportRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.VideoUrl);
        return CallAsync(owner, async (client, token) =>
        {
            using var response = await client.PostAsJsonAsync("api/imports", request, NativeJson.Info<NativeYouTubeImportRequest>(Json), token);
            await EnsureSuccessAsync(response, token);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// The shared ChannelMonitorService for its YouTube calls only (resolving a channel, listing
    /// its uploads): they read and write no database.
    /// </summary>
    private ChannelMonitorService Channels() =>
        new(services, loggers.CreateLogger<ChannelMonitorService>());

    private async Task<T> CallAsync<T>(string owner,
        Func<HttpClient, CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        if (api is null)
            throw new InvalidOperationException("The native API is not configured.");
        var result = await api.CallAsync(owner, call, cancellationToken);
        RequireOwner(owner);
        return result;
    }

    /// <summary>A refused API call says why (the server's text), like the source's exception message.</summary>
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.IsSuccessStatusCode)
            return;
        var detail = (await response.Content.ReadAsStringAsync(token)).Trim().Trim('"');
        throw new HttpRequestException(
            string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
            inner: null, response.StatusCode);
    }

    private void RequireOwner(string owner)
    {
        if (!IsActiveOwner(owner))
        {
            logger.LogWarning("YouTube import refused an absent or changed owner.");
            throw new UnauthorizedAccessException("YouTube import requires the current device owner.");
        }
    }

    private bool IsActiveOwner(string owner) =>
        !string.IsNullOrWhiteSpace(owner)
        && userScope.TryGetUserProfileId(out var active)
        && string.Equals(active, owner, StringComparison.Ordinal)
        && string.Equals(
            preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
            owner, StringComparison.Ordinal);
}

/// <summary>An API call as one owner (the owner-bound bearer client).</summary>
public interface INativeYouTubeApi
{
    Task<T> CallAsync<T>(string owner, Func<HttpClient, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken);
}

/// <summary>
/// The API as one owner, like the Sam client: a per-call client whose bearer handler re-verifies,
/// for every request, that the device scope, the profile pointer, the signed-in state and the
/// token's owner claim all name the owner the caller asked for, and that the request goes to the
/// configured API origin. A result that arrives after the owner changed is discarded by throwing.
/// </summary>
public sealed class OwnerBoundNativeYouTubeApi(
    IAuthService auth,
    IPreferencesService preferences,
    DeviceUserScopeProvider scope,
    IHttpMessageHandlerFactory handlers,
    Uri apiRoot) : INativeYouTubeApi
{
    internal const string ClientName = "NativeOwnerYouTubeClient";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    public async Task<T> CallAsync<T>(string owner,
        Func<HttpClient, CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();
        var stamp = scope.CaptureStamp();
        bool HasOwner() =>
            !string.IsNullOrWhiteSpace(owner)
            && string.Equals(stamp.PublishedOwner, owner, StringComparison.Ordinal)
            && scope.IsCurrent(stamp)
            && scope.TryGetUserProfileId(out var active)
            && string.Equals(active, owner, StringComparison.Ordinal)
            && string.Equals(
                preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
                owner, StringComparison.Ordinal)
            && auth.IsSignedIn;

        if (!HasOwner())
            throw new UnauthorizedAccessException(
                "YouTube import requests require a current authenticated owner.");

        var guard = new OwnerBoundNativeAiBearerHandler(auth, apiRoot, owner, HasOwner)
        {
            InnerHandler = handlers.CreateHandler(ClientName)
        };
        using var client = new HttpClient(guard, disposeHandler: false)
        {
            BaseAddress = apiRoot,
            Timeout = RequestTimeout
        };
        var result = await call(client, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasOwner())
            throw new UnauthorizedAccessException(
                "YouTube import owner changed before the result could be applied.");
        return result;
    }
}

public static class NativeYouTubeImportRegistration
{
    /// <summary>The API side of YouTube import (channels, history) for a head with an API origin.</summary>
    public static IServiceCollection AddOwnerBoundNativeYouTubeApi(
        this IServiceCollection services, Uri apiRoot)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (apiRoot is not { IsAbsoluteUri: true }
            || apiRoot.Scheme != Uri.UriSchemeHttp
                && apiRoot.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("A valid native API origin is required.", nameof(apiRoot));
        services.AddHttpClient(OwnerBoundNativeYouTubeApi.ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false
            });
        services.TryAddSingleton<INativeYouTubeApi>(provider =>
            new OwnerBoundNativeYouTubeApi(
                provider.GetRequiredService<IAuthService>(),
                provider.GetRequiredService<IPreferencesService>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<IHttpMessageHandlerFactory>(),
                apiRoot));
        return services;
    }
}
