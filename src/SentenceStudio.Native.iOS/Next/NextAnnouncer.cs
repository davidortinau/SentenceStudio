namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// Source WithAccessibilityAnnouncement: VoiceOver reads a message once when it appears or changes.
/// Next posts Announcement when AnnouncementRequest changes, so the request counts new messages.
/// </summary>
internal sealed class NextAnnouncer
{
    private string? _last;
    private double _request;

    /// <summary>The request for <paramref name="message"/>: a new value only for a new message.</summary>
    internal double Request(string? message)
    {
        if (!string.Equals(_last, message, StringComparison.Ordinal))
        {
            _last = message;
            if (!string.IsNullOrEmpty(message))
                _request++;
        }
        return _request;
    }
}
