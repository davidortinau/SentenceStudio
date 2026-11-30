using System.Globalization;

namespace SentenceStudio.Native.Notices;

public static class NativeNoticeFormat
{
    /// <summary>
    /// When a notice happened, on the learner's own clock (<paramref name="now"/> carries their
    /// offset): the time for today, the month and day for any other day. Never UTC.
    /// </summary>
    public static string When(DateTimeOffset at, DateTimeOffset now, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var local = at.ToOffset(now.Offset);
        return local.Date == now.Date
            ? local.ToString("t", culture)
            : local.ToString("M", culture);
    }
}
