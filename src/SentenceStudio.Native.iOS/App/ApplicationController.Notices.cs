using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Native.iOS.Features.Sam;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// System notices in Sam (Captain, 2026-11-30): the unread count on Sam's entries and on the
/// bell in his header, the notifications page (pushed over the chat, or alone when Sam cannot
/// be reached), the Sync now button and the toast that announces a new notice.
/// </summary>
internal sealed partial class ApplicationController
{
    private NativeNoticeCenter? _notices;
    private NativeSyncMonitor? _syncMonitor;
    private NativeSyncNotices? _syncNotices;
    private NativeToastScheduler? _noticeToasts;
    private NativeMessage? _noticeAnnouncement;
    private NoticeActions? _noticeActions;
    private bool _noticesOpen;
    private bool _noticesAlone;
    private string? _noticesAloneReason;
    private bool _noticeSyncBusy;
    private string? _noticeSyncResultKey;
    private bool _noticeSyncResultOk;
    private bool _samWasOpen;
    private long _noticesVersion;

    /// <summary>
    /// Creates the background sync confirmation and the notices before the session is
    /// restored, so both see the owner arrive. The service provider owns all three.
    /// </summary>
    private void StartNotices(IServiceProvider provider)
    {
        _syncMonitor = provider.GetRequiredService<NativeSyncMonitor>();
        _notices = provider.GetRequiredService<NativeNoticeCenter>();
        _syncNotices = provider.GetRequiredService<NativeSyncNotices>();
        _notices.Changed += _ => TouchNotices(publish: true);
        _notices.Announced += OnNoticeAnnounced;
    }

    /// <summary>The signed-in owner's notices; none outside the signed-in shell.</summary>
    internal NativeNoticeState NoticeState =>
        IsSamSlotShown ? _notices?.State ?? NativeNoticeState.Empty : NativeNoticeState.Empty;

    /// <summary>The count on Sam's tab, his toolbar entry and the bell.</summary>
    internal int NoticeUnread => NoticeState.Unread;

    /// <summary>Moves whenever the notifications page would draw differently.</summary>
    internal long NoticesVersion => Interlocked.Read(ref _noticesVersion);

    /// <summary>The page is pushed over Sam's chat (opened from the bell).</summary>
    internal bool IsNoticesPushed => _noticesOpen && !_noticesAlone && IsSamPresented;

    /// <summary>The page is Sam's panel's only page: Sam cannot be reached and there are notices.</summary>
    internal bool IsNoticesAlonePresented =>
        _noticesOpen && _noticesAlone && IsSamSlotShown && !SamState.IsOpen;

    internal NoticeActions NoticeActions =>
        _noticeActions ??= new NoticeActions(ToggleNotices, CloseNotices, RunNoticeSync);

    internal SwiftView RenderNotices(SourceUiStyle style) => NoticesView.Page(style,
        new NoticesPageState(NoticeState, _noticeSyncBusy, _noticeSyncResultKey, _noticeSyncResultOk,
            _noticesAlone ? _noticesAloneReason : null),
        Text, NoticeActions);

    /// <summary>
    /// Run by the scene before it draws Sam. Sam opening while something is unread opens on
    /// the notifications (from any entry); Sam closing takes the pushed page with him; and
    /// the stand-alone page gives way once Sam himself is open or the shell is left.
    /// </summary>
    internal void ReconcileNotices()
    {
        var samOpen = IsSamPresented;
        if (samOpen && !_samWasOpen && !_noticesOpen && NoticeUnread > 0)
        {
            _noticesOpen = true;
            _noticesAlone = false;
            _noticeSyncResultKey = null;
            MarkNoticesReadSoon();
        }
        else if (_noticesOpen && !_noticesAlone && !samOpen)
            _noticesOpen = false;
        else if (_noticesOpen && _noticesAlone && (samOpen || !IsSamSlotShown))
        {
            _noticesOpen = false;
            _noticesAlone = false;
            _noticesAloneReason = null;
        }
        _samWasOpen = samOpen;
        // Under the panel the bell's count announces a notice; no toast is kept for later.
        if (samOpen || IsNoticesAlonePresented)
            _noticeAnnouncement = null;
    }

    /// <summary>
    /// The toast for a notice that just began, shown once over the tab shell for about three
    /// seconds. Tapping it opens the notifications.
    /// </summary>
    internal NativeMessage? NoticeToast
    {
        get
        {
            if (!IsSamSlotShown || _notices is null)
                return null;
            var toasts = _noticeToasts ??= CreateNoticeToasts();
            if (!IsSamPresented && !IsNoticesAlonePresented)
                toasts.Offer(_noticeAnnouncement);
            return toasts.Current;
        }
    }

    internal void DismissNoticeToast()
    {
        if (_noticeToasts?.Dismiss() == true)
            Publish();
    }

    /// <summary>The toast was tapped: Sam opens on the notifications, or they open alone.</summary>
    internal void OpenNoticesFromToast()
    {
        _noticeToasts?.Dismiss();
        if (IsSamAvailable)
        {
            if (IsSamPresented)
                OpenNoticesPushed();
            else
                OpenSamPanelFromTab();
        }
        else
            TryOpenNoticesAlone(SamSlotText(
                NativeSamAvailabilityText.NoticeKey(SamState.Availability)
                ?? NativeSamAvailabilityText.Unreachable));
        Publish();
    }

    /// <summary>
    /// Sam's tab was tapped and Sam cannot open. With notices to show, his panel opens on them
    /// alone, with the reason Sam is not there; with none the caller shows its usual answer.
    /// </summary>
    private bool TryOpenNoticesAlone(string reason)
    {
        var state = NoticeState;
        if (state.NeedsAttention.IsEmpty && state.Earlier.IsEmpty)
            return false;
        _noticesOpen = true;
        _noticesAlone = true;
        _noticesAloneReason = reason;
        _noticeSyncResultKey = null;
        TouchNotices(publish: false);
        _notices?.MarkAllRead();
        return true;
    }

    private void ToggleNotices()
    {
        if (_noticesOpen)
            CloseNotices();
        else
        {
            OpenNoticesPushed();
            Publish();
        }
    }

    private void OpenNoticesPushed()
    {
        if (_noticesOpen)
            return;
        _noticesOpen = true;
        _noticesAlone = false;
        _noticeSyncResultKey = null;
        TouchNotices(publish: false);
        _notices?.MarkAllRead();
    }

    /// <summary>Back from the page, the bell again, or the stand-alone page's Close.</summary>
    internal void CloseNotices()
    {
        if (!_noticesOpen)
            return;
        _noticesOpen = false;
        _noticesAlone = false;
        _noticesAloneReason = null;
        TouchNotices(publish: true);
    }

    /// <summary>A sign-out or owner switch: nothing of the last owner's page is left open.</summary>
    private void ResetNoticesForAccountBoundary()
    {
        _noticesOpen = false;
        _noticesAlone = false;
        _noticesAloneReason = null;
        _noticeSyncResultKey = null;
        _noticeAnnouncement = null;
        _noticeToasts?.Dismiss();
        TouchNotices(publish: false);
    }

    /// <summary>
    /// Sync now: one sync through the monitor (it joins one that is running), with the outcome
    /// on the card. A confirmed sync resolves the notice, which moves to Earlier as "Synced",
    /// and Study is read again so what came down is shown.
    /// </summary>
    private async void RunNoticeSync()
    {
        if (_noticeSyncBusy || _disposed || _syncMonitor is not { } monitor)
            return;
        _noticeSyncBusy = true;
        _noticeSyncResultKey = null;
        TouchNotices(publish: true);
        var outcome = NativeSyncOutcome.Unconfirmed;
        try
        {
            outcome = await monitor.SyncNowAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception ex)
        {
            // Never the message: a provider's text can carry request details.
            _logger?.LogWarning("Sync now failed ({FailureType}).", ex.GetType().Name);
        }
        if (_disposed)
            return;
        _noticeSyncBusy = false;
        _noticeSyncResultOk = outcome == NativeSyncOutcome.Confirmed;
        _noticeSyncResultKey = outcome switch
        {
            NativeSyncOutcome.Confirmed => "NativeNotice_SyncedBody",
            NativeSyncOutcome.Offline => "NativeNotice_SyncFailedOffline",
            _ => "NativeNotice_SyncFailedServer"
        };
        TouchNotices(publish: true);
        if (outcome != NativeSyncOutcome.Confirmed || _dashboard is null
            || _destination != NativeDestination.Dashboard)
            return;
        try
        {
            _dashboardState = await _dashboard.LoadAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_disposed)
        {
            _logger?.LogWarning("Study could not be read again after Sync now ({FailureType}).",
                ex.GetType().Name);
        }
        Publish();
    }

    private void OnNoticeAnnounced(NativeNotice notice)
    {
        _noticeAnnouncement = NativeMessage.Info(notice.TitleKey, notice.Argument);
        Publish();
    }

    private NativeToastScheduler CreateNoticeToasts()
    {
        var toasts = new NativeToastScheduler();
        toasts.Changed += Publish;
        return toasts;
    }

    /// <summary>
    /// The page opened while the scene was drawing: marking everything read publishes a change,
    /// so it waits for the drawing to finish.
    /// </summary>
    private void MarkNoticesReadSoon() => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (!_disposed)
            _notices?.MarkAllRead();
    });

    private void TouchNotices(bool publish)
    {
        Interlocked.Increment(ref _noticesVersion);
        if (publish)
            Publish();
    }
}
