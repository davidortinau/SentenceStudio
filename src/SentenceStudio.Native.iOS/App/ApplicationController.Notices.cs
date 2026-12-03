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
    private bool _samWasOpen;
    private long _noticesVersion;
    private long _noticeBoundary;
    private NoticesOnSamOpen _noticesOnSamOpen;
    private long _noticesOnSamOpenAt;

    /// <summary>
    /// Whether Sam's next opening lands on the notifications. Only his tab (while something is
    /// unread) and a notice's toast ask for it; an entry on a screen (the quiz, an activity)
    /// opens the chat that was asked for, and the bell there carries the count.
    /// </summary>
    private enum NoticesOnSamOpen { No, IfUnread, Always }

    /// <summary>An opening that never happened (Sam could not be reached) is forgotten after this.</summary>
    private static readonly TimeSpan NoticesOnSamOpenWindow = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Creates the background sync confirmation and the notices before the session is
    /// restored, so both see the owner arrive. The service provider owns all three.
    /// </summary>
    private void StartNotices(IServiceProvider provider)
    {
        _syncMonitor = provider.GetRequiredService<NativeSyncMonitor>();
        _notices = provider.GetRequiredService<NativeNoticeCenter>();
        _syncNotices = provider.GetRequiredService<NativeSyncNotices>();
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

    private void OnNoticesChanged(NativeNoticeState state)
    {
        TouchNotices(publish: true);
        // A notice that arrives while the learner is looking at the page is read as it lands:
        // the count on Sam's tab is for what has not been seen.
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
        new NoticesPageState(NoticeState, _noticeSyncBusy, _noticeSyncResultKey,
            _noticesAlone ? _noticesAloneReason : null),
        Text, NoticeActions);

    /// <summary>
    /// Run by the scene before it draws Sam. Sam opening from his tab while something is
    /// unread, or from a notice's toast, opens on the notifications; Sam closing takes the
    /// pushed page with him; and the stand-alone page gives way once Sam himself is open or
    /// the shell is left.
    /// </summary>
    internal void ReconcileNotices()
    {
        var samOpen = IsSamPresented;
        if (samOpen && !_samWasOpen)
        {
            var wanted = _noticesOnSamOpen;
            var recent = System.Diagnostics.Stopwatch.GetElapsedTime(_noticesOnSamOpenAt)
                <= NoticesOnSamOpenWindow;
            _noticesOnSamOpen = NoticesOnSamOpen.No;
            if (!_noticesOpen && recent && (wanted == NoticesOnSamOpen.Always
                || wanted == NoticesOnSamOpen.IfUnread && NoticeUnread > 0))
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

    /// <summary>Sam's tab was tapped and Sam can open: with something unread he opens on the notifications.</summary>
    private void WantNoticesWhenSamOpens(bool always)
    {
        _noticesOnSamOpen = always ? NoticesOnSamOpen.Always : NoticesOnSamOpen.IfUnread;
        _noticesOnSamOpenAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    /// <summary>
    /// The scene put the notifications page in front of the learner (pushed or alone): now, and
    /// not before, everything counts as read. Run while the scene draws, so the change that
    /// marking publishes waits for the drawing to finish.
    /// </summary>
    internal void OnNoticesPageShown() => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (!_disposed && _noticesOpen)
            _notices?.MarkAllRead();
    });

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
        _noticeSyncBusy = false;
        _noticeAnnouncement = null;
        _noticesOnSamOpen = NoticesOnSamOpen.No;
        _noticeBoundary++;
        _noticeToasts?.Dispose();
        _noticeToasts = null;
        TouchNotices(publish: false);
    }

    /// <summary>
    /// Sync now: one sync through the monitor (it joins one that is running). A failure is
    /// said on the card; a confirmed sync resolves the notice, which moves to Earlier as
    /// "Synced", and Study is refreshed so what came down is shown.
    /// </summary>
    private void RunNoticeSync() =>
        RunNoticeSyncAsync().Observe(ex => _logger?.LogError(ex, "Sync now failed after the sync."));

    private async Task RunNoticeSyncAsync()
    {
        if (_noticeSyncBusy || _disposed || _syncMonitor is not { } monitor)
            return;
        var boundary = _noticeBoundary;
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
        // A sign-out or owner switch while it ran: the outcome is the last owner's, not shown.
        if (_disposed || boundary != _noticeBoundary)
            return;
        _noticeSyncBusy = false;
        _noticeSyncResultKey = outcome switch
        {
            NativeSyncOutcome.Confirmed => null,
            NativeSyncOutcome.Offline => "NativeNotice_SyncFailedOffline",
            _ => "NativeNotice_SyncFailedServer"
        };
        TouchNotices(publish: true);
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

    private void TouchNotices(bool publish)
    {
        Interlocked.Increment(ref _noticesVersion);
        if (publish)
            Publish();
    }
}
