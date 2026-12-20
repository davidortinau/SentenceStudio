using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using YoutubeExplode;
using YoutubeExplode.Channels;
namespace SentenceStudio.Services;

/// <summary>The learner's monitored channels as the media pages use them; the web answers it with
/// <see cref="ChannelMonitorService"/>, a device through the API.</summary>
public interface IChannelMonitor
{
    Task<List<MonitoredChannel>> GetAllAsync(string userProfileId);
    Task<MonitoredChannel?> GetByIdAsync(string id);
    Task<(MonitoredChannel Channel, bool MetadataResolved, string? Error)> AddAsync(MonitoredChannel channel);
    Task UpdateAsync(MonitoredChannel channel);
    Task<(bool Success, string? Error)> ResolveChannelMetadataAsync(MonitoredChannel channel, CancellationToken cancellationToken = default);
    Task<List<(string VideoId, string Title, string Url)>> GetRecentVideosAsync(
        MonitoredChannel channel, int maxResults = 20, CancellationToken cancellationToken = default);
    Task<VideoImportStatus?> GetVideoImportStatusAsync(string videoId, string userProfileId);
}
