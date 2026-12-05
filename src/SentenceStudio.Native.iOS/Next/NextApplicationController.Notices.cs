using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native.Notices;

namespace SentenceStudio.Native.iOS.Next;

// Source ApplicationController.Notices: the signed-in owner's notices from the shared
// NativeNoticeCenter (stored per owner on this device) and the sync notice that the sync
// monitor raises. Only the unread count on Sam's slot is ported; the bell and the
// notifications page are not ported yet.
internal sealed partial class NextApplicationController
{
    private NativeNoticeCenter? _notices;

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
    }

    private void StopNotices()
    {
        if (_notices is { } notices)
            notices.Changed -= OnNoticesChanged;
    }

    // Raised on the writer's thread; Publish goes to the main thread.
    private void OnNoticesChanged(NativeNoticeState state) => Publish();

    /// <summary>The count on Sam's slot (source NoticeUnread); none outside the signed-in shell.</summary>
    internal int NoticeUnread => IsSamSlotShown ? _notices?.State.Unread ?? 0 : 0;
}
