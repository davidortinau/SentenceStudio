using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Settings' Sync now (iOS AppController.SyncNow): one sync through the monitor, then Study is
/// loaded again so what came down shows. The learner's way to force a sync; Study has no Refresh.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    // Read and written on the UI thread only.
    private bool _settingsSyncBusy;
    private SyncNowFailure? _settingsSyncFailure;
    private long _settingsSyncBoundary;

    public void SyncNowFromSettings()
    {
        if (_settingsSyncBusy || _scope is null)
            return;
        var monitor = _scope.ServiceProvider.GetRequiredService<NativeSyncMonitor>();
        var dashboard = _dashboard;
        var boundary = _settingsSyncBoundary;
        _settingsSyncBusy = true;
        _settingsSyncFailure = null;
        Publish(() => { });
        Execute(async cancellationToken =>
        {
            var outcome = NativeSyncOutcome.Unconfirmed;
            int? waiting = null;
            try
            {
                (outcome, waiting) = await monitor.SyncNowAsync(cancellationToken);
            }
            // A timeout's cancellation too, or the row would say "Syncing" until restart.
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Never the message: a provider's text can carry request details.
                global::Android.Util.Log.Warn("SentenceStudio.Native",
                    $"Sync now from Settings failed ({ex.GetType().Name}).");
            }
            Publish(() =>
            {
                // A sign-out or owner switch while it ran: the outcome is the last owner's.
                if (boundary != _settingsSyncBoundary)
                    return;
                _settingsSyncBusy = false;
                _settingsSyncFailure = NativeSyncNowText.Failure(outcome, DateTimeOffset.Now, waiting);
                // What came down may hold a setting changed on another device or by Sam.
                if (outcome == NativeSyncOutcome.Confirmed && _tab == ShellTab.Settings)
                {
                    _ = RefreshProfileSummaryAsync();
                    OpenLanguageSettings();
                }
            });
            if (outcome == NativeSyncOutcome.Confirmed && dashboard is not null
                && ReferenceEquals(dashboard, _dashboard))
                await dashboard.RefreshAsync(cancellationToken);
        });
    }

    private string? SettingsSyncCaption() => NativeSyncNowText.Caption(_settingsSyncBusy,
        _settingsSyncFailure, _scope?.ServiceProvider.GetService<NativeSyncMonitor>()?.Status.LastConfirmedAt,
        DateTimeOffset.Now, TimeZoneInfo.Local, Localize);

    /// <summary>A sign-out or owner switch: the last owner's result is not shown.</summary>
    private void ResetSettingsSyncForAccountBoundary()
    {
        _settingsSyncBusy = false;
        _settingsSyncFailure = null;
        _settingsSyncBoundary++;
    }
}
