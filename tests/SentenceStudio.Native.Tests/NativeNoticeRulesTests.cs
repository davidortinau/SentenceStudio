using SentenceStudio.Native;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The native heads' notices keep the source decisions (App/ApplicationController.Notices.cs): when Sam's
/// opening lands on the notifications, which sync result a card says, and the bell's name.
/// </summary>
public sealed class NativeNoticeRulesTests
{
    [Theory]
    [InlineData("Always", 0, 0, false, true)]
    [InlineData("IfUnread", 0, 2, false, true)]
    [InlineData("IfUnread", 0, 0, false, false)]
    [InlineData("No", 0, 5, false, false)]
    // The request expired: Sam could not be reached in time.
    [InlineData("Always", 16, 1, false, false)]
    [InlineData("Always", 15, 1, false, true)]
    // Already open: nothing to do.
    [InlineData("Always", 0, 1, true, false)]
    public void SamOpeningLandsOnTheNotificationsOnlyWhenAsked(string wanted, int seconds,
        int unread, bool alreadyOpen, bool expected) =>
        Assert.Equal(expected,
            NoticeRules.OpenOnSamOpen(Enum.Parse<NoticesOnSamOpen>(wanted), TimeSpan.FromSeconds(seconds), unread, alreadyOpen));

    [Theory]
    [InlineData(NativeSyncOutcome.Confirmed, null)]
    [InlineData(NativeSyncOutcome.Offline, "NativeNotice_SyncFailedOffline")]
    [InlineData(NativeSyncOutcome.Unconfirmed, "NativeNotice_SyncFailedServer")]
    // The server took the upload; the download failed: not "the server isn't answering".
    [InlineData(NativeSyncOutcome.DownloadFailed, "NativeNotice_SyncNotArriving")]
    public void OnlyAFailedSyncIsSaidOnTheCard(NativeSyncOutcome outcome, string? expected) =>
        Assert.Equal(expected, NoticeRules.SyncResultKey(outcome));

    [Fact]
    public void TheBellNamesTheUnreadCount()
    {
        static string Text(string key) => key == "NativeNotice_BellLabelUnread" ? "Notifications, {0} unread" : "Notifications";
        Assert.Equal("Notifications", NoticeRules.BellLabel(0, Text));
        Assert.Equal("Notifications, 3 unread", NoticeRules.BellLabel(3, Text));
    }
}
