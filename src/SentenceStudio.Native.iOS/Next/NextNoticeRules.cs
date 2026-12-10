using System.Globalization;
using SentenceStudio.Native;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>Whether Sam's next opening lands on the notifications (source NoticesOnSamOpen).</summary>
internal enum NextNoticesOnSamOpen { No, IfUnread, Always }

/// <summary>
/// The decisions of source ApplicationController.Notices that do not need the app: kept apart so
/// the host tests can check them.
/// </summary>
internal static class NextNoticeRules
{
    /// <summary>An opening that never happened (Sam could not be reached) is forgotten after this.</summary>
    internal static readonly TimeSpan OnSamOpenWindow = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Sam just opened: his tab (with something unread) or a notice's toast asked for the
    /// notifications within the window, and they are not open already.
    /// </summary>
    internal static bool OpenOnSamOpen(NextNoticesOnSamOpen wanted, TimeSpan sinceAsked, int unread,
        bool alreadyOpen) =>
        !alreadyOpen && sinceAsked <= OnSamOpenWindow
        && (wanted == NextNoticesOnSamOpen.Always
            || wanted == NextNoticesOnSamOpen.IfUnread && unread > 0);

    /// <summary>Source RunNoticeSyncAsync: only a failure is said on the card.</summary>
    internal static string? SyncResultKey(NativeSyncOutcome outcome) => outcome switch
    {
        NativeSyncOutcome.Confirmed => null,
        NativeSyncOutcome.Offline => "NativeNotice_SyncFailedOffline",
        _ => "NativeNotice_SyncFailedServer",
    };

    /// <summary>Source NoticesView.BellLabel: the bell's name, with the count when something is unread.</summary>
    internal static string BellLabel(int unread, Func<string, string> text) => unread > 0
        ? string.Format(CultureInfo.CurrentCulture, text("NativeNotice_BellLabelUnread"), unread)
        : text("NativeNotice_Title");
}
