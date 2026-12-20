using System.Globalization;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Notices;

/// <summary>Whether Sam's next opening lands on the notifications (source NoticesOnSamOpen).</summary>
internal enum NoticesOnSamOpen { No, IfUnread, Always }

/// <summary>
/// The decisions of source ApplicationController.Notices that do not need the app, shared by the
/// iOS and Android heads and checked by the host tests.
/// </summary>
internal static class NoticeRules
{
    /// <summary>An opening that never happened (Sam could not be reached) is forgotten after this.</summary>
    internal static readonly TimeSpan OnSamOpenWindow = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Sam just opened: his tab (with something unread) or a notice's toast asked for the
    /// notifications within the window, and they are not open already.
    /// </summary>
    internal static bool OpenOnSamOpen(NoticesOnSamOpen wanted, TimeSpan sinceAsked, int unread,
        bool alreadyOpen) =>
        !alreadyOpen && sinceAsked <= OnSamOpenWindow
        && (wanted == NoticesOnSamOpen.Always
            || wanted == NoticesOnSamOpen.IfUnread && unread > 0);

    /// <summary>Source RunNoticeSyncAsync: only a failure is said on the card.</summary>
    internal static string? SyncResultKey(NativeSyncOutcome outcome) => NativeSyncNowText.FailureKey(outcome);

    /// <summary>Source NoticesView.BellLabel: the bell's name, with the count when something is unread.</summary>
    internal static string BellLabel(int unread, Func<string, string> text) => unread > 0
        ? string.Format(CultureInfo.CurrentCulture, text("NativeNotice_BellLabelUnread"), unread)
        : text("NativeNotice_Title");
}
