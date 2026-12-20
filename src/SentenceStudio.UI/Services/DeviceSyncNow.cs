using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// The learner's Sync now on a host whose device database syncs (the MAUI apps; see
/// <see cref="DeviceSyncStatus"/>): Settings' row and the sync notice run the same one. One sync
/// at a time, which a second caller joins; after a confirmed one the learner's device settings
/// are applied again, since what came down may change them.
/// </summary>
public sealed class DeviceSyncNow(
    IServiceProvider services, IPreferencesService preferences, LearnerDeviceSettings deviceSettings,
    ILogger<DeviceSyncNow> logger) : IDisposable
{
    // The run belongs to the app's session, not to the screen that started it.
    private readonly CancellationTokenSource _lifetime = new();
    private bool _busy;
    private readonly IRemoteSyncCompletion? _completion =
        // The sync that waits for its own run and reports a failure (TriggerSyncAsync only logs it).
        services.GetService<DeviceSyncStatus>() is null ? null : services.GetService<ISyncService>() as IRemoteSyncCompletion;
    private Task<SyncNowFailure?>? _running;

    public DeviceSyncStatus? Status { get; } = services.GetService<DeviceSyncStatus>();

    /// <summary>False on the web, which has no device sync, and wherever the sync cannot report.</summary>
    public bool IsOffered => Status is not null && _completion is not null;

    public bool IsRunning => _busy;

    /// <summary>The signed-in learner; empty when there is none.</summary>
    public string Owner => preferences.Get(ActiveProfile.PreferenceKey, string.Empty);

    /// <summary>The run started or ended.</summary>
    public event Action? Changed;

    /// <summary>A confirmed Sync now, after the device settings were applied again.</summary>
    public event Action? Synced;

    /// <summary>
    /// Runs one sync, or joins the one running. Returns null when it was confirmed (or nothing
    /// could run), else why it failed and how many changes still wait. A result that ended after
    /// another learner signed in is not theirs, and is null.
    /// </summary>
    public Task<SyncNowFailure?> RunAsync()
    {
        if (_busy && _running is { } running)
            return running;
        _busy = true;
        Changed?.Invoke();
        _running = RunOnceAsync(_lifetime.Token);
        return _running;
    }

    private async Task<SyncNowFailure?> RunOnceAsync(CancellationToken cancellationToken)
    {
        // Let the caller draw its busy state before the sync starts.
        await Task.Yield();
        var owner = Owner;
        try
        {
            if (!IsOffered || string.IsNullOrWhiteSpace(owner))
            {
                logger.LogWarning("Sync now was not run: {Reason}.",
                    IsOffered ? "no signed-in learner" : "this host has no device sync");
                return null;
            }
            var confirmed = false;
            try
            {
                await _completion!.SynchronizeForReadinessAsync(cancellationToken);
                confirmed = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception ex)
            {
                // Never the message: a provider's text can carry request details.
                logger.LogWarning("Sync now failed ({FailureType}).", ex.GetType().Name);
            }
            if (!string.Equals(Owner, owner, StringComparison.Ordinal))
                return null;
            if (!confirmed)
            {
                var state = Status!.For(owner);
                return SyncNowText.Failure(state.LastOutcome == DeviceSyncOutcome.Offline, state.WaitingChanges,
                    DateTimeOffset.UtcNow, download: state.LastOutcome == DeviceSyncOutcome.DownloadFailed);
            }
            logger.LogInformation("Sync now confirmed.");
            await deviceSettings.ApplyAsync(cancellationToken);
            Synced?.Invoke();
            return null;
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    // Cancelled, not disposed: a sync still winding down reads the token.
    public void Dispose() => _lifetime.Cancel();
}
