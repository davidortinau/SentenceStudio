using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.SharedUi;

/// <summary>
/// The shared media pages' channels and video imports on a device: the API holds both for the
/// signed-in learner (as on the native heads, <c>NativeYouTubeImport</c>), and the server runs each
/// import. Resolving a channel and listing its uploads run here (<see cref="YouTubeChannelLookup"/>).
/// </summary>
public sealed class ApiYouTubeLibrary(
    IHttpClientFactory clients, IUserScopeProvider scope, ILogger<ApiYouTubeLibrary> logger)
    : IChannelMonitor, IVideoImportPipeline
{
    public const string HttpClientName = "DeviceYouTubeApi";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter<VideoImportStatus>() },
    };

    private readonly YouTubeChannelLookup _lookup = new(logger);

    public async Task<List<MonitoredChannel>> GetAllAsync(string userProfileId)
    {
        if (!IsSignedIn(userProfileId))
            return [];
        return await Client().GetFromJsonAsync<List<MonitoredChannel>>("api/channels", Json).ConfigureAwait(false) ?? [];
    }

    public async Task<MonitoredChannel?> GetByIdAsync(string id) =>
        scope.TryGetUserProfileId(out var owner)
            ? (await GetAllAsync(owner).ConfigureAwait(false)).FirstOrDefault(channel => channel.Id == id)
            : null;

    public async Task<(MonitoredChannel Channel, bool MetadataResolved, string? Error)> AddAsync(MonitoredChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        RequireOwner();
        using var response = await Client().PostAsJsonAsync("api/channels", channel, Json).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        var saved = JsonSerializer.Deserialize<MonitoredChannel>(body, Json)
            ?? throw new InvalidOperationException("The server returned no channel.");
        using var document = JsonDocument.Parse(body);
        // Unresolved: the server adds metadataResolved = false and its resolutionError.
        var resolved = !document.RootElement.TryGetProperty("metadataResolved", out var flag)
            || flag.ValueKind != JsonValueKind.False;
        var error = document.RootElement.TryGetProperty("resolutionError", out var reason)
            && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;
        return (saved, resolved, error);
    }

    public async Task UpdateAsync(MonitoredChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        RequireOwner();
        using var response = await Client().PutAsJsonAsync($"api/channels/{Uri.EscapeDataString(channel.Id)}", channel, Json)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
    }

    public Task<(bool Success, string? Error)> ResolveChannelMetadataAsync(MonitoredChannel channel,
        CancellationToken cancellationToken = default) =>
        _lookup.ResolveChannelMetadataAsync(channel, cancellationToken);

    public Task<List<(string VideoId, string Title, string Url)>> GetRecentVideosAsync(MonitoredChannel channel,
        int maxResults = 20, CancellationToken cancellationToken = default) =>
        _lookup.GetRecentVideosAsync(channel, maxResults, cancellationToken);

    public async Task<VideoImportStatus?> GetVideoImportStatusAsync(string videoId, string userProfileId) =>
        (await LatestForVideoAsync(videoId, userProfileId).ConfigureAwait(false))?.Status;

    public async Task<VideoImport> ImportFromUrlAsync(string videoUrl, string userProfileId, string? language = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoUrl);
        if (!IsSignedIn(userProfileId))
            throw new UnauthorizedAccessException("Video imports are started only for the signed-in learner.");
        var import = new VideoImport { UserProfileId = userProfileId, VideoUrl = videoUrl, Language = language, CreatedAt = DateTime.UtcNow };
        await StartAsync(import).ConfigureAwait(false);
        return import;
    }

    public async Task<List<VideoImport>> GetImportHistoryAsync(string userProfileId, int limit = 50)
    {
        if (!IsSignedIn(userProfileId))
            return [];
        var rows = await Client().GetFromJsonAsync<List<NativeYouTubeImportRecord>>("api/imports", Json).ConfigureAwait(false) ?? [];
        return rows.OrderByDescending(row => row.CreatedAt).Take(limit).Select(row => ToImport(row, userProfileId)).ToList();
    }

    public async Task RetryImportAsync(string importId, string userProfileId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(importId);
        if (!IsSignedIn(userProfileId))
            throw new UnauthorizedAccessException("Video imports are retried only for the signed-in learner.");
        using var response = await Client().PostAsync($"api/imports/{Uri.EscapeDataString(importId)}/retry", content: null)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
    }

    /// <summary>The server runs the imports and owns their state; a device holds none to mark.</summary>
    public Task<int> CleanupStaleImportsAsync(string userProfileId, TimeSpan? staleThreshold = null) => Task.FromResult(0);

    public async Task<VideoImport?> GetFailedImportForVideoAsync(string videoId, string userProfileId) =>
        await LatestForVideoAsync(videoId, userProfileId).ConfigureAwait(false) is { Status: VideoImportStatus.Failed } failed
            ? failed
            : null;

    public async Task RunPipelineAsync(VideoImport import)
    {
        ArgumentNullException.ThrowIfNull(import);
        if (!IsSignedIn(import.UserProfileId))
            throw new UnauthorizedAccessException("Video imports are started only for the signed-in learner.");
        await StartAsync(import).ConfigureAwait(false);
    }

    private async Task StartAsync(VideoImport import)
    {
        var request = new NativeYouTubeImportRequest(import.VideoUrl ?? string.Empty, import.Language,
            import.MonitoredChannelId, import.VideoId, import.VideoTitle);
        using var response = await Client().PostAsJsonAsync("api/imports", request, Json).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
    }

    private async Task<VideoImport?> LatestForVideoAsync(string videoId, string userProfileId)
    {
        if (string.IsNullOrWhiteSpace(videoId) || !IsSignedIn(userProfileId))
            return null;
        var rows = await Client().GetFromJsonAsync<List<NativeYouTubeImportRecord>>(
            $"api/imports?videoId={Uri.EscapeDataString(videoId)}", Json).ConfigureAwait(false) ?? [];
        // Only the video asked for (an API before this lookup answers with the whole history).
        return rows.Where(row => row.VideoId == videoId).OrderByDescending(row => row.CreatedAt)
            .Select(row => ToImport(row, userProfileId)).FirstOrDefault();
    }

    private static VideoImport ToImport(NativeYouTubeImportRecord row, string owner) => new()
    {
        Id = row.Id, UserProfileId = owner, VideoId = row.VideoId, VideoTitle = row.VideoTitle, VideoUrl = row.VideoUrl,
        MonitoredChannelId = row.MonitoredChannelId, Status = row.Status, ErrorMessage = row.ErrorMessage,
        LearningResourceId = row.LearningResourceId, CreatedAt = row.CreatedAt ?? DateTime.MinValue,
        CompletedAt = row.CompletedAt,
    };

    private HttpClient Client() => clients.CreateClient(HttpClientName);

    private bool IsSignedIn(string? userProfileId) =>
        !string.IsNullOrWhiteSpace(userProfileId) && scope.TryGetUserProfileId(out var owner)
        && string.Equals(owner, userProfileId, StringComparison.Ordinal);

    private void RequireOwner()
    {
        if (!scope.TryGetUserProfileId(out _))
            throw new UnauthorizedAccessException("Channels are saved only for the signed-in learner.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        throw new HttpRequestException(
            $"The server refused the request ({(int)response.StatusCode}): {body}", null, response.StatusCode);
    }
}
