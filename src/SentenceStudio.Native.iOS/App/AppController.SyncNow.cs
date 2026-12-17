using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// Settings' Sync now: one sync through the monitor (it joins one that is running), then Study
/// is loaded again so what came down shows. The learner's way to force a sync; Study has no
/// Refresh button.
/// </summary>
internal sealed partial class AppController
{
    private bool _settingsSyncBusy;
    private string? _settingsSyncFailureKey;
    private long _settingsSyncBoundary;

    internal bool IsSettingsSyncBusy => _settingsSyncBusy;

    internal string? SettingsSyncCaption => NativeSyncNowText.Caption(_settingsSyncBusy,
        _settingsSyncFailureKey, _syncMonitor?.Status.LastConfirmedAt, DateTimeOffset.Now,
        TimeZoneInfo.Local, Text);

    internal void SyncNowFromSettings() =>
        SyncNowFromSettingsAsync().Observe(error =>
            _logger?.LogError(error, "Sync now from Settings failed after the sync."));

    private async Task SyncNowFromSettingsAsync()
    {
        if (_settingsSyncBusy || _disposed || _syncMonitor is not { } monitor)
            return;
        var boundary = _settingsSyncBoundary;
        _settingsSyncBusy = true;
        _settingsSyncFailureKey = null;
        Publish();
        var outcome = NativeSyncOutcome.Unconfirmed;
        try
        {
            outcome = await monitor.SyncNowAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception error)
        {
            // Never the message: a provider's text can carry request details.
            _logger?.LogWarning("Sync now from Settings failed ({FailureType}).", error.GetType().Name);
        }
        // A sign-out or owner switch while it ran: the outcome is the last owner's, not shown.
        if (_disposed || boundary != _settingsSyncBoundary)
            return;
        _settingsSyncBusy = false;
        _settingsSyncFailureKey = NativeSyncNowText.FailureKey(outcome);
        _logger?.LogInformation("Sync now from Settings ended {Outcome}.", outcome);
        Publish();
        if (outcome == NativeSyncOutcome.Confirmed)
            OnSamPlanChanged();
    }

    /// <summary>A sign-out or owner switch: the last owner's result is not shown.</summary>
    private void ResetSettingsSyncForAccountBoundary()
    {
        _settingsSyncBusy = false;
        _settingsSyncFailureKey = null;
        _settingsSyncBoundary++;
    }
}
