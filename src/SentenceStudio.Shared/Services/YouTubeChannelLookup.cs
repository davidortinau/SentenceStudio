using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Models;
using YoutubeExplode;
using YoutubeExplode.Channels;

namespace SentenceStudio.Services;

/// <summary>
/// A channel's YouTube side through YoutubeExplode: resolving its handle or URL and listing its
/// uploads. It reads and writes no database, so every host can use it.
/// </summary>
public sealed class YouTubeChannelLookup(ILogger logger)
{
    private readonly ILogger _logger = logger;
    private readonly YoutubeClient _youtube = new();

    /// <summary>
    /// Resolve a channel URL/handle into full metadata via YoutubeExplode.
    /// Returns (success, errorMessage) so callers can surface failures.
    /// </summary>
    public async Task<(bool Success, string? Error)> ResolveChannelMetadataAsync(MonitoredChannel channel,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var url = channel.ChannelUrl!.Trim();
            Channel ytChannel;

            if (url.Contains("/@") || url.StartsWith("@"))
            {
                // Handle-based URL — extract bare handle (no @ or /)
                var handle = url.Contains("/@")
                    ? url.Substring(url.IndexOf("/@") + 2)  // skip the "/@"
                    : url.TrimStart('@');
                // Strip any trailing path segments (e.g. /@handle/videos)
                var slashIdx = handle.IndexOf('/');
                if (slashIdx > 0) handle = handle[..slashIdx];
                ytChannel = await _youtube.Channels.GetByHandleAsync(handle, cancellationToken);
            }
            else if (url.Contains("/channel/"))
            {
                var channelId = ChannelId.Parse(url);
                ytChannel = await _youtube.Channels.GetAsync(channelId, cancellationToken);
            }
            else
            {
                // Try as a slug or custom URL
                ytChannel = await _youtube.Channels.GetBySlugAsync(url.Split('/').Last(), cancellationToken);
            }

            channel.ChannelName = ytChannel.Title;
            channel.YouTubeChannelId = ytChannel.Id.Value;
            channel.ChannelUrl = ytChannel.Url;

            _logger.LogInformation("Resolved channel: {Name} ({Id})", ytChannel.Title, ytChannel.Id);
            return (true, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller left: not a resolution failure.
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not resolve channel metadata for {Url}", channel.ChannelUrl);
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Lists recent video IDs from a channel. Returns (videoId, title, url) tuples.
    /// </summary>
    public async Task<List<(string VideoId, string Title, string Url)>> GetRecentVideosAsync(
        MonitoredChannel channel,
        int maxResults = 20,
        CancellationToken cancellationToken = default)
    {
        var results = new List<(string, string, string)>();

        try
        {
            var channelId = new ChannelId(channel.YouTubeChannelId
                ?? throw new InvalidOperationException("Channel has no YouTube ID"));

            await foreach (var video in _youtube.Channels.GetUploadsAsync(channelId, cancellationToken))
            {
                // Skip Shorts (≤60s duration) — they're unsupported (no transcripts)
                if (video.Duration.HasValue && video.Duration.Value.TotalSeconds <= 60)
                {
                    _logger.LogDebug("Skipping Short: {Title} ({Duration}s)", video.Title, video.Duration.Value.TotalSeconds);
                    continue;
                }

                results.Add((video.Id.Value, video.Title, video.Url));

                if (results.Count >= maxResults)
                    break;

                // Small delay to avoid hammering YouTube
                await Task.Delay(200, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller left: no partial list.
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list videos for channel {Name}", channel.ChannelName);
        }

        return results;
    }
}
