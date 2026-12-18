using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.Android;

/// <summary>
/// System notices in Sam (iOS AppController.Notices): the signed-in owner's notices from the shared
/// <see cref="NativeNoticeCenter"/> and the sync notice that the sync monitor raises. The unread
/// count on Sam's tab slot, on his top bar entry and on the bell in his header; the notifications
/// page in his panel (or alone when Sam cannot be reached); Sync now; and the snackbar that
/// announces a notice that just began. The decisions are the shared <see cref="NoticeRules"/>.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    // Assigned at start-up; everything else is read and written on the UI thread only.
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
    private NoticesOnSamOpen _noticesOnSamOpen;
    private long _noticesOnSamOpenAt;

    /// <summary>
    /// Run before the session is restored, so the sync notice sees the owner arrive. Resolving
    /// <see cref="NativeSyncNotices"/> subscribes it to the sync monitor, which starts with it, as
    /// on iOS. The host's provider owns both services.
    /// </summary>
    private void StartNotices(IServiceProvider provider)
    {
        StopNotices();
        var center = provider.GetRequiredService<NativeNoticeCenter>();
        provider.GetRequiredService<NativeSyncNotices>();
        center.Changed += OnNoticesChanged;
        center.Announced += OnNoticeAnnounced;
        _notices = center;
    }

    /// <summary>The host that owns the center is going away (preview switch or dispose).</summary>
    private void StopNotices()
    {
        if (_notices is not { } center)
            return;
        center.Changed -= OnNoticesChanged;
        center.Announced -= OnNoticeAnnounced;
        _notices = null;
    }

    // Raised on the writer's thread. A notice that arrives while the page is in front of the
    // learner is read as it lands: the count is for what has not been seen.
    private void OnNoticesChanged(NativeNoticeState state) => Publish(() =>
    {
        if (state.Unread > 0 && (IsNoticesPushed || IsNoticesAlonePresented))
            _notices?.MarkAllRead();
    });

    /// <summary>The signed-in owner's notices; none outside the signed-in shell.</summary>
    private NativeNoticeState NoticeState =>
        IsSamSlotShown ? _notices?.State ?? NativeNoticeState.Empty : NativeNoticeState.Empty;

    /// <summary>The count on Sam's slot, his top bar entry and the bell.</summary>
    private int NoticeUnread => NoticeState.Unread;

    /// <summary>The page is shown in Sam's panel in place of the chat (from the bell, the slot or the snackbar).</summary>
    private bool IsNoticesPushed => _noticesOpen && !_noticesAlone && IsSamPresented;

    /// <summary>The page is a sheet of its own: Sam cannot be reached and there are notices.</summary>
    private bool IsNoticesAlonePresented =>
        _noticesOpen && _noticesAlone && IsSamSlotShown && !SamState.IsOpen;

    /// <summary>The reason line on the page that stands alone; null when it is in Sam's panel.</summary>
    private string? NoticesAloneReason => _noticesAlone ? _noticesAloneReason : null;

    /// <summary>
    /// Run by the shell before it draws (iOS ReconcileNotices). Sam opening from his slot with
    /// something unread, or from a notice's snackbar, opens on the notifications; Sam closing takes
    /// the page with him; the page that stands alone gives way once Sam is open or the shell is
    /// left. While a page is in front of the learner, everything counts as read.
    /// </summary>
    private void ReconcileNotices()
    {
        var samOpen = IsSamPresented;
        if (samOpen && !_samWasOpen)
        {
            var wanted = _noticesOnSamOpen;
            _noticesOnSamOpen = NoticesOnSamOpen.No;
            if (NoticeRules.OpenOnSamOpen(wanted, Stopwatch.GetElapsedTime(_noticesOnSamOpenAt),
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
        // Under the panel the bell's count announces a notice; no snackbar is kept for later.
        if (samOpen || IsNoticesAlonePresented)
            _noticeAnnouncement = null;

        // Unlike iOS, the page is drawn over Sam's conversation list too, so it counts as shown.
        var shown = IsNoticesPushed || IsNoticesAlonePresented;
        if (shown && !_noticesMarkedShown)
            // After this draw: marking read publishes a change, which must not land mid-draw.
            Post(() =>
            {
                if (_noticesOpen)
                    _notices?.MarkAllRead();
            });
        _noticesMarkedShown = shown;
    }

    /// <summary>
    /// The snackbar for a notice that just began, shown once over the shell for about three
    /// seconds. Sam's panel covers it, and there the bell's count says the same.
    /// </summary>
    private NativeMessage? NoticeToast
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

    private NativeToastScheduler CreateNoticeToasts()
    {
        var toasts = new NativeToastScheduler();
        toasts.Changed += () => Publish(() => { });
        return toasts;
    }

    private void DismissNoticeToast(long id)
    {
        if (_noticeToasts?.Current?.Id == id && _noticeToasts.Dismiss())
            Publish(() => { });
    }

    /// <summary>The snackbar's View: Sam opens on the notifications, or they open alone.</summary>
    private void OpenNoticesFromToast()
    {
        _noticeToasts?.Dismiss();
        if (SamState.IsVisible)
        {
            if (IsSamPresented)
                OpenNoticesPushed();
            else
            {
                // Also when the notice has resolved meanwhile: the snackbar said notifications.
                WantNoticesWhenSamOpens(always: true);
                OpenSamPanel();
            }
        }
        else
            TryOpenNoticesAlone(SamSlotText(NativeSamAvailabilityText.NoticeKey(SamState.Availability)
                ?? NativeSamAvailabilityText.Unreachable));
        Publish(() => { });
    }

    /// <summary>Sam's slot was tapped and Sam can open: with something unread he opens on it.</summary>
    private void WantNoticesWhenSamOpens(bool always)
    {
        _noticesOnSamOpen = always ? NoticesOnSamOpen.Always : NoticesOnSamOpen.IfUnread;
        _noticesOnSamOpenAt = Stopwatch.GetTimestamp();
    }

    /// <summary>
    /// Sam's slot was tapped and Sam cannot open. With notices to show they open alone, with the
    /// reason Sam is not there; with none the caller shows its usual answer.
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
    private void ToggleNotices()
    {
        if (_noticesOpen)
            CloseNotices();
        else
        {
            OpenNoticesPushed();
            Publish(() => { });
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
    private void CloseNotices()
    {
        if (!_noticesOpen)
            return;
        _noticesOpen = false;
        _noticesAlone = false;
        _noticesAloneReason = null;
        Publish(() => { });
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
        _noticesOnSamOpen = NoticesOnSamOpen.No;
        _noticeBoundary++;
        _noticeToasts?.Dispose();
        _noticeToasts = null;
    }

    /// <summary>
    /// Sync now on the card: one sync through the monitor (it joins one that is running). A
    /// failure is said on the card; a confirmed sync resolves the notice, which moves to Earlier
    /// as "Synced", and Study is refreshed so what came down is shown.
    /// </summary>
    private void RunNoticeSync()
    {
        if (_noticeSyncBusy || _disposed
            || _scope?.ServiceProvider.GetService<NativeSyncMonitor>() is not { } monitor)
            return;
        var boundary = _noticeBoundary;
        _noticeSyncBusy = true;
        _noticeSyncResultKey = null;
        Publish(() => { });
        RunNoticeSyncAsync(monitor, boundary).Observe(ex => global::Android.Util.Log.Error(
            "SentenceStudio.Native", $"Sync now from a notice failed after the sync ({ex.GetType().Name})."));
    }

    private async Task RunNoticeSyncAsync(NativeSyncMonitor monitor, long boundary)
    {
        var outcome = NativeSyncOutcome.Unconfirmed;
        try
        {
            outcome = await monitor.SyncNowAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Never the message: a provider's text can carry request details.
            global::Android.Util.Log.Warn("SentenceStudio.Native",
                $"Sync now from a notice failed ({ex.GetType().Name}).");
        }
        Publish(() =>
        {
            // A sign-out or owner switch while it ran: the outcome is the last owner's, not shown.
            if (boundary != _noticeBoundary)
                return;
            _noticeSyncBusy = false;
            _noticeSyncResultKey = NoticeRules.SyncResultKey(outcome);
            // The same refresh Study gets after Sam changes the plan.
            if (outcome == NativeSyncOutcome.Confirmed)
                OnSamPlanChanged();
        });
    }

    /// <summary>
    /// Raised on whichever thread raised the notice. On the UI thread, and only while the notice
    /// is the signed-in owner's: an owner who left meanwhile gets no snackbar for it.
    /// </summary>
    private void OnNoticeAnnounced(NativeNotice notice) => Publish(() =>
    {
        var state = NoticeState;
        if (!state.NeedsAttention.Any(shown => shown.Key == notice.Key)
            && !state.Earlier.Any(shown => shown.Key == notice.Key))
            return;
        _noticeAnnouncement = NativeMessage.Info(notice.TitleKey, notice.Argument);
    });
}
