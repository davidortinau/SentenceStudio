using System.Diagnostics;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.Next;

// Source ApplicationController.Notices: the signed-in owner's notices from the shared
// NativeNoticeCenter (stored per owner on this device) and the sync notice that the sync
// monitor raises. The count on Sam's slot and on the bell in his header, the notifications page
// (pushed over the chat, or alone when Sam cannot be reached), Sync now, and the toast that
// announces a new notice.
internal sealed partial class NextApplicationController
{
    private NativeNoticeCenter? _notices;
    private NativeToastScheduler? _noticeToasts;
    private NativeMessage? _noticeAnnouncement;
    private bool _noticesOpen;
    private bool _noticesAlone;
    private string? _noticesAloneReason;
    private bool _noticesMarkedShown;
    private bool _noticeSyncBusy;
    private string? _noticeSyncResultKey;
    private bool _samWasOpen;
    private long _noticeBoundary;
    private NextNoticesOnSamOpen _noticesOnSamOpen;
    private long _noticesOnSamOpenAt;

    /// <summary>
    /// Created before the session is restored, so the sync notice sees the owner arrive.
    /// The service provider owns both services.
    /// </summary>
    private void StartNotices(IServiceProvider provider)
    {
        _notices = provider.GetRequiredService<NativeNoticeCenter>();
        // Resolving it subscribes it to the sync monitor (source StartNotices).
        provider.GetRequiredService<NativeSyncNotices>();
        _notices.Changed += OnNoticesChanged;
        _notices.Announced += OnNoticeAnnounced;
    }

    /// <summary>Run by Dispose: the notice center outlives this controller.</summary>
    private void StopNotices()
    {
        if (_notices is { } notices)
        {
            notices.Changed -= OnNoticesChanged;
            notices.Announced -= OnNoticeAnnounced;
        }
        _noticeToasts?.Dispose();
    }

    // Raised on the writer's thread. A notice that arrives while the page is in front of the
    // learner is read as it lands: the count is for what has not been seen.
    private void OnNoticesChanged(NativeNoticeState state)
    {
        Publish();
        if (state.Unread > 0)
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!_disposed && (IsNoticesPushed || IsNoticesAlonePresented))
                    _notices?.MarkAllRead();
            });
    }

    /// <summary>The signed-in owner's notices; none outside the signed-in shell.</summary>
    internal NativeNoticeState NoticeState =>
        IsSamSlotShown ? _notices?.State ?? NativeNoticeState.Empty : NativeNoticeState.Empty;

    /// <summary>The count on Sam's slot and on the bell (source NoticeUnread).</summary>
    internal int NoticeUnread => NoticeState.Unread;

    /// <summary>The page is pushed over Sam's chat (opened from the bell or Sam's tab).</summary>
    internal bool IsNoticesPushed => _noticesOpen && !_noticesAlone && IsSamPresented;

    /// <summary>The page is Sam's panel's only page: Sam cannot be reached and there are notices.</summary>
    internal bool IsNoticesAlonePresented =>
        _noticesOpen && _noticesAlone && IsSamSlotShown && !SamState.IsOpen;

    internal bool NoticeSyncBusy => _noticeSyncBusy;

    internal string? NoticeSyncResultKey => _noticeSyncResultKey;

    /// <summary>The reason line on the page that stands alone; null when pushed.</summary>
    internal string? NoticesAloneReason => _noticesAlone ? _noticesAloneReason : null;

    /// <summary>
    /// Run by the shell before it draws (source ReconcileNotices). Sam opening from his tab with
    /// something unread, or from a notice's toast, opens on the notifications; Sam closing takes
    /// the pushed page with him; the page that stands alone gives way once Sam is open or the
    /// shell is left. While a page is in front of the learner, everything counts as read.
    /// </summary>
    internal void ReconcileNotices()
    {
        var samOpen = IsSamPresented;
        if (samOpen && !_samWasOpen)
        {
            var wanted = _noticesOnSamOpen;
            _noticesOnSamOpen = NextNoticesOnSamOpen.No;
            if (NextNoticeRules.OpenOnSamOpen(wanted, Stopwatch.GetElapsedTime(_noticesOnSamOpenAt),
                    NoticeUnread, _noticesOpen))
            {
                _noticesOpen = true;
                _noticesAlone = false;
                _noticeSyncResultKey = null;
            }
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

        var shown = IsNoticesPushed && !SamState.ConversationsOpen || IsNoticesAlonePresented;
        if (shown && !_noticesMarkedShown)
            OnNoticesPageShown();
        _noticesMarkedShown = shown;
    }

    /// <summary>
    /// The page is in front of the learner: now, and not before, everything counts as read.
    /// Run while the shell draws, so the change it publishes waits for the drawing to finish.
    /// </summary>
    private void OnNoticesPageShown() => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (!_disposed && _noticesOpen)
            _notices?.MarkAllRead();
    });

    /// <summary>
    /// The toast for a notice that just began, shown once over the tab shell for about three
    /// seconds. Sam's panel covers it, and there the bell's count says the same.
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

    internal void DismissNoticeToast(long id)
    {
        if (_noticeToasts?.Current?.Id == id && _noticeToasts.Dismiss())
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
            {
                // Also when the notice has resolved meanwhile: the toast said notifications.
                WantNoticesWhenSamOpens(always: true);
                OpenSamPanelFromTab();
            }
        }
        else
            TryOpenNoticesAlone(SamSlotText(NativeSamAvailabilityText.NoticeKey(SamState.Availability)
                ?? NativeSamAvailabilityText.Unreachable));
        Publish();
    }

    /// <summary>Sam's tab was tapped and Sam can open: with something unread he opens on it.</summary>
    private void WantNoticesWhenSamOpens(bool always)
    {
        _noticesOnSamOpen = always ? NextNoticesOnSamOpen.Always : NextNoticesOnSamOpen.IfUnread;
        _noticesOnSamOpenAt = Stopwatch.GetTimestamp();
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
        return true;
    }

    /// <summary>The bell in Sam's header: opens the page, or closes it.</summary>
    internal void ToggleNotices()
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
    }

    /// <summary>Back from the page, the bell again, or the stand-alone page's Close.</summary>
    internal void CloseNotices()
    {
        if (!_noticesOpen)
            return;
        _noticesOpen = false;
        _noticesAlone = false;
        _noticesAloneReason = null;
        Publish();
    }

    /// <summary>A sign-out or owner switch: nothing of the last owner's page is left open.</summary>
    private void ResetNoticesForAccountBoundary()
    {
        _noticesOpen = false;
        _noticesAlone = false;
        _noticesAloneReason = null;
        _noticesMarkedShown = false;
        _noticeSyncResultKey = null;
        _noticeSyncBusy = false;
        _noticeAnnouncement = null;
        _noticesOnSamOpen = NextNoticesOnSamOpen.No;
        _noticeBoundary++;
        _noticeToasts?.Dispose();
        _noticeToasts = null;
    }

    /// <summary>
    /// Sync now: one sync through the monitor (it joins one that is running). A failure is said
    /// on the card; a confirmed sync resolves the notice, which moves to Earlier as "Synced",
    /// and Study is refreshed so what came down is shown.
    /// </summary>
    internal void RunNoticeSync() =>
        RunNoticeSyncAsync().Observe(error => _logger?.LogError(error, "Sync now failed after the sync."));

    private async Task RunNoticeSyncAsync()
    {
        if (_noticeSyncBusy || _disposed || _syncMonitor is not { } monitor)
            return;
        var boundary = _noticeBoundary;
        _noticeSyncBusy = true;
        _noticeSyncResultKey = null;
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
            _logger?.LogWarning("Sync now failed ({FailureType}).", error.GetType().Name);
        }
        // A sign-out or owner switch while it ran: the outcome is the last owner's, not shown.
        if (_disposed || boundary != _noticeBoundary)
            return;
        _noticeSyncBusy = false;
        _noticeSyncResultKey = NextNoticeRules.SyncResultKey(outcome);
        Publish();
        // The same refresh Study gets after Sam changes the plan.
        if (outcome == NativeSyncOutcome.Confirmed)
            OnSamPlanChanged();
    }

    /// <summary>
    /// Raised on whichever thread raised the notice. On the main thread, and only while the
    /// notice is the signed-in owner's: an owner who left meanwhile gets no toast for it.
    /// </summary>
    private void OnNoticeAnnounced(NativeNotice notice) => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (_disposed)
            return;
        var state = NoticeState;
        if (!state.NeedsAttention.Any(shown => shown.Key == notice.Key)
            && !state.Earlier.Any(shown => shown.Key == notice.Key))
            return;
        _noticeAnnouncement = NativeMessage.Info(notice.TitleKey, notice.Argument);
        Publish();
    });

    private NativeToastScheduler CreateNoticeToasts()
    {
        var toasts = new NativeToastScheduler();
        toasts.Changed += Publish;
        return toasts;
    }
}
