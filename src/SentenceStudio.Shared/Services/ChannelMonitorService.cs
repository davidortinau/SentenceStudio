using Microsoft.EntityFrameworkCore;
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

/// <summary>
/// CRUD + channel discovery for MonitoredChannels.
/// Uses YoutubeExplode to resolve handles and list channel videos.
/// </summary>
public class ChannelMonitorService : IChannelMonitor
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ChannelMonitorService> _logger;
    private readonly SyncService? _syncService;
    private readonly YouTubeChannelLookup _lookup;

    public ChannelMonitorService(
        IServiceProvider serviceProvider,
        ILogger<ChannelMonitorService> logger,
        SyncService? syncService = null)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _syncService = syncService;
        _lookup = new YouTubeChannelLookup(logger);
    }

    // ────────────────────────── CRUD ──────────────────────────

    public async Task<List<MonitoredChannel>> GetAllAsync(string userProfileId)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.MonitoredChannels
            .Where(c => c.UserProfileId == userProfileId)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<MonitoredChannel?> GetByIdAsync(string id)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.MonitoredChannels.FindAsync(id);
    }

    /// <summary>
    /// Add a channel. Returns (channel, metadataResolved, errorMessage).
    /// The channel is always saved even if metadata resolution fails,
    /// so the user can retry later.
    /// </summary>
    public async Task<(MonitoredChannel Channel, bool MetadataResolved, string? Error)> AddAsync(MonitoredChannel channel)
    {
        bool resolved = false;
        string? error = null;

        // Resolve channel metadata from YouTube if we have a URL
        if (!string.IsNullOrWhiteSpace(channel.ChannelUrl))
        {
            (resolved, error) = await ResolveChannelMetadataAsync(channel);
        }

        channel.CreatedAt = DateTime.UtcNow;
        channel.UpdatedAt = DateTime.UtcNow;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.MonitoredChannels.Add(channel);
        await db.SaveChangesAsync();

        _syncService?.TriggerSyncAsync().ConfigureAwait(false);

        _logger.LogInformation("Added monitored channel {Name} ({Handle}), metadata resolved: {Resolved}",
            channel.ChannelName, channel.ChannelHandle, resolved);
        return (channel, resolved, error);
    }

    public async Task UpdateAsync(MonitoredChannel channel)
    {
        channel.UpdatedAt = DateTime.UtcNow;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.MonitoredChannels.Update(channel);
        await db.SaveChangesAsync();

        _syncService?.TriggerSyncAsync().ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var channel = await db.MonitoredChannels.FindAsync(id);
        if (channel != null)
        {
            db.MonitoredChannels.Remove(channel);
            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            _logger.LogInformation("Deleted monitored channel {Id}", id);
        }
    }

    // ────────────────────── Channel Discovery ──────────────────────

    /// <summary>Resolve a channel URL/handle into full metadata (<see cref="YouTubeChannelLookup"/>).</summary>
    public Task<(bool Success, string? Error)> ResolveChannelMetadataAsync(MonitoredChannel channel,
        CancellationToken cancellationToken = default) =>
        _lookup.ResolveChannelMetadataAsync(channel, cancellationToken);

    /// <summary>Lists recent videos of a channel (<see cref="YouTubeChannelLookup"/>).</summary>
    public Task<List<(string VideoId, string Title, string Url)>> GetRecentVideosAsync(
        MonitoredChannel channel, int maxResults = 20, CancellationToken cancellationToken = default) =>
        _lookup.GetRecentVideosAsync(channel, maxResults, cancellationToken);

    /// <summary>
    /// Returns channels that are active and due for a check.
    /// </summary>
    public async Task<List<MonitoredChannel>> GetChannelsDueForCheckAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = DateTime.UtcNow;

        return await db.MonitoredChannels
            .Where(c => c.IsActive)
            .Where(c => c.LastCheckedAt == null ||
                        c.LastCheckedAt.Value.AddHours(c.CheckIntervalHours) <= now)
            .ToListAsync();
    }

    /// <summary>
    /// Marks a channel as just checked.
    /// </summary>
    public async Task MarkCheckedAsync(string channelId)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var channel = await db.MonitoredChannels.FindAsync(channelId);
        if (channel != null)
        {
            channel.LastCheckedAt = DateTime.UtcNow;
            channel.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the import status for a video, or null if it hasn't been imported.
    /// </summary>
    public async Task<VideoImportStatus?> GetVideoImportStatusAsync(string videoId, string userProfileId)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var import = await db.VideoImports
            .Where(vi => vi.VideoId == videoId && vi.UserProfileId == userProfileId)
            .OrderByDescending(vi => vi.CreatedAt)
            .FirstOrDefaultAsync();
        return import?.Status;
    }

    /// <summary>
    /// Checks if a video has already been successfully imported for this user.
    /// Only counts Completed imports — not Failed or in-progress.
    /// </summary>
    public async Task<bool> IsVideoAlreadyImportedAsync(string videoId, string userProfileId)
    {
        var status = await GetVideoImportStatusAsync(videoId, userProfileId);
        return status == VideoImportStatus.Completed;
    }
}
