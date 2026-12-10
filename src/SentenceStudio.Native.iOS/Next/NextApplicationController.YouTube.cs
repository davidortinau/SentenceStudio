using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Library's YouTube Import page and its channel page (source ApplicationController.YouTube)
/// on the shared YouTubeImportCoordinator and YouTubeChannelCoordinator, pushed on the Library
/// stack from the Quick Add tile.
/// </summary>
internal sealed partial class NextApplicationController
{
    private YouTubeImportCoordinator? _youTube;
    private YouTubeChannelCoordinator? _youTubeChannel;
    private long _youTubeToastClosedId;
    private long _youTubeChannelToastClosedId;

    internal YouTubeImportCoordinator? YouTubeImport => _youTube is { IsOpen: true } import ? import : null;

    internal YouTubeChannelCoordinator? YouTubeChannel =>
        YouTubeImport is not null && _youTubeChannel is { IsOpen: true } channel ? channel : null;

    // Open from the tap until the coordinator refuses or Back closes it, so a second tile waits.
    private bool IsYouTubeOpen => _youTube is not null;

    /// <summary>Source YouTubeChannelTitle: Add Channel for a new channel, else Edit Channel.</summary>
    internal string YouTubeChannelTitle => Text(_youTubeChannel?.IsNew != false
        ? "ChannelDetail_AddChannel" : "ChannelDetail_EditChannel");

    internal NativeMessage? YouTubeToast =>
        _youTube is { } import && NativeMessages.LatestToast(import.Messages) is { } toast
            && toast.Id > _youTubeToastClosedId ? toast : null;

    internal NativeMessage? YouTubeChannelToast =>
        _youTubeChannel is { } channel && NativeMessages.LatestToast(channel.Messages) is { } toast
            && toast.Id > _youTubeChannelToastClosedId ? toast : null;

    internal void CloseYouTubeToast(long id)
    {
        if (id <= _youTubeToastClosedId)
            return;
        _youTubeToastClosedId = id;
        Publish();
    }

    internal void CloseYouTubeChannelToast(long id)
    {
        if (id <= _youTubeChannelToastClosedId)
            return;
        _youTubeChannelToastClosedId = id;
        Publish();
    }

    /// <summary>A bound input changed something else on the page (Fetch, Save).</summary>
    internal void RefreshYouTube()
    {
        if (!_disposed && _youTube is not null)
            Publish();
    }

    /// <summary>The Library's Quick Add "YouTube Import" tile (source OpenYouTubeImport).</summary>
    internal void OpenYouTubeImport()
    {
        if (_disposed || IsBusy || _services is null || IsLibraryPageOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("YouTube import navigation refused an absent or untrusted owner.");
            return;
        }
        var provider = _services.Provider;
        var coordinator = new YouTubeImportCoordinator(
            provider.GetRequiredService<INativeYouTubeImport>(),
            provider.GetRequiredService<DeviceUserScopeProvider>(),
            provider.GetRequiredService<ILogger<YouTubeImportCoordinator>>());
        coordinator.Changed += Publish;
        coordinator.ResourcesWritten += OnImportResourcesWritten;
        _youTube = coordinator;
        _youTubeToastClosedId = 0;
        Publish();
        OpenYouTubeImportAsync(coordinator, owner).Observe(error =>
        {
            _logger?.LogError(error, "YouTube import open failed.");
            if (ReferenceEquals(_youTube, coordinator) && !coordinator.IsOpen)
                ReleaseYouTube();
            Publish();
        });
    }

    private async Task OpenYouTubeImportAsync(YouTubeImportCoordinator coordinator, string owner)
    {
        // A page that opened and then lost its owner shows its blocked state; one that never
        // opened goes back to the Library list.
        if (await coordinator.OpenAsync(owner) || !ReferenceEquals(_youTube, coordinator) || coordinator.IsOpen)
        {
            Publish();
            return;
        }
        _logger?.LogWarning("YouTube import open was refused for the owner.");
        ReleaseYouTube();
        Publish();
    }

    /// <summary>A page action; the coordinator shows its own failures on the page.</summary>
    internal void RunYouTube(Func<YouTubeImportCoordinator, Task> action)
    {
        if (_disposed || YouTubeImport is not { } import)
            return;
        RunYouTubeAsync(import, action).Observe(error =>
        {
            _logger?.LogError(error, "YouTube import action failed.");
            Publish();
        });
    }

    private async Task RunYouTubeAsync(YouTubeImportCoordinator import, Func<YouTubeImportCoordinator, Task> action)
    {
        await action(import);
        Publish();
    }

    /// <summary>
    /// Source ViewYouTubeResource (the saved video's View Resource and a completed history row).
    /// As on the Next Import Content page, the YouTube page closes and the Resources page opens
    /// on the resource (the source pushes the resource above the YouTube page).
    /// </summary>
    internal void ViewYouTubeResource(string resourceId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(resourceId) || YouTubeImport is not { IsNavigationBlocked: false }
            || LibraryOwner() is not { } owner || EnsureResources(owner) is not { } resources)
            return;
        ReleaseYouTube();
        RunResources(async () =>
        {
            var open = resources.OpenListAsync();
            await resources.OpenAsync(resourceId);
            await open;
        });
        Publish();
    }

    /// <summary>The stack popped the YouTube Import page (Back). A save in flight blocks Back.</summary>
    internal void CloseYouTubeImport()
    {
        if (_youTube is null)
            return;
        if (_youTube.IsNavigationBlocked || _youTubeChannel?.IsNavigationBlocked == true)
        {
            Publish();
            return;
        }
        ReleaseYouTube();
        RefreshLibraryCounts();
        RefreshResourceCount();
        Publish();
    }

    // ---- The channel page (source /media-import/channel/{Id?}) ----

    /// <summary>Source AddChannel and EditChannel: the channel page above the YouTube page.</summary>
    internal void OpenYouTubeChannel(string? channelId)
    {
        if (_disposed || _services is null || YouTubeImport is null || _youTubeChannel is not null)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("YouTube channel navigation refused an absent or untrusted owner.");
            return;
        }
        var provider = _services.Provider;
        var coordinator = new YouTubeChannelCoordinator(
            provider.GetRequiredService<INativeYouTubeImport>(),
            provider.GetRequiredService<DeviceUserScopeProvider>(),
            provider.GetRequiredService<ILogger<YouTubeChannelCoordinator>>());
        coordinator.Changed += Publish;
        coordinator.Finished += OnYouTubeChannelFinished;
        _youTubeChannel = coordinator;
        _youTubeChannelToastClosedId = 0;
        Publish();
        OpenYouTubeChannelAsync(coordinator, owner, channelId).Observe(error =>
        {
            _logger?.LogError(error, "YouTube channel page open failed.");
            if (ReferenceEquals(_youTubeChannel, coordinator) && !coordinator.IsOpen)
                ReleaseYouTubeChannel();
            Publish();
        });
    }

    private async Task OpenYouTubeChannelAsync(YouTubeChannelCoordinator coordinator, string owner, string? channelId)
    {
        if (await coordinator.OpenAsync(owner, channelId) || !ReferenceEquals(_youTubeChannel, coordinator)
            || coordinator.IsOpen)
        {
            Publish();
            return;
        }
        _logger?.LogWarning("YouTube channel page open was refused for the owner.");
        ReleaseYouTubeChannel();
        Publish();
    }

    /// <summary>A channel page action; the coordinator shows its own failures on the page.</summary>
    internal void RunYouTubeChannel(Func<YouTubeChannelCoordinator, Task> action)
    {
        if (_disposed || YouTubeChannel is not { } channel)
            return;
        RunYouTubeChannelAsync(channel, action).Observe(error =>
        {
            _logger?.LogError(error, "YouTube channel action failed.");
            Publish();
        });
    }

    private async Task RunYouTubeChannelAsync(YouTubeChannelCoordinator channel,
        Func<YouTubeChannelCoordinator, Task> action)
    {
        await action(channel);
        Publish();
    }

    /// <summary>
    /// Source SaveChannel's navigation: a saved channel returns to the page (its toast shows
    /// there and the channels and history are read again); an unresolved new channel opens its
    /// edit page instead.
    /// </summary>
    private void OnYouTubeChannelFinished(YouTubeChannelOutcome outcome, string? channelId)
    {
        if (_youTubeChannel is not { } channel)
            return;
        var toast = NativeMessages.LatestToast(channel.Messages);
        var banners = NativeMessages.Banners(channel.Messages);
        ReleaseYouTubeChannel();
        if (outcome == YouTubeChannelOutcome.EditSaved && !string.IsNullOrEmpty(channelId))
        {
            Publish();
            OpenYouTubeChannel(channelId);
            _youTubeChannel?.ShowMessages(banners);
            return;
        }
        if (_youTube is { } import)
        {
            if (toast is not null)
                import.ShowMessage(toast);
            RunYouTube(coordinator => coordinator.ReloadAfterChannelPageAsync());
        }
        Publish();
    }

    /// <summary>Back (or a swipe) from the channel page: the same as Cancel. A save in flight blocks it.</summary>
    internal void CloseYouTubeChannel()
    {
        if (_youTubeChannel is not { } channel)
            return;
        if (channel.IsNavigationBlocked)
        {
            Publish();
            return;
        }
        ReleaseYouTubeChannel();
        RunYouTube(coordinator => coordinator.ReloadAfterChannelPageAsync());
        Publish();
    }

    private void ReleaseYouTubeChannel()
    {
        if (_youTubeChannel is not { } channel)
            return;
        _youTubeChannel = null;
        channel.Changed -= Publish;
        channel.Finished -= OnYouTubeChannelFinished;
        channel.Dispose();
    }

    private void ReleaseYouTube()
    {
        ReleaseYouTubeChannel();
        if (_youTube is not { } import)
            return;
        _youTube = null;
        import.Changed -= Publish;
        import.ResourcesWritten -= OnImportResourcesWritten;
        import.Dispose();
    }
}
