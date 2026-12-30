using System.Globalization;

namespace SentenceStudio.Services.Progress;

/// <summary>
/// When a longer study time was last offered to a learner and last turned down, as the learner's
/// local days. Kept on the device for each learner and language; there is no table for it.
/// </summary>
public sealed record StudyTimeOffer(DateOnly? ShownOn = null, DateOnly? KeptOn = null)
{
    /// <summary>Days without an offer after the learner kept the study time they have.</summary>
    public const int QuietDays = 14;

    private const string Day = "yyyy-MM-dd";

    public static string Key(string owner, string language) => $"StudyTimeOffer:{owner}:{language}";

    /// <summary>Once a day at most, and not for two weeks after a no.</summary>
    public bool MayShow(DateOnly today) => ShownOn != today && (KeptOn is not { } kept || today >= kept.AddDays(QuietDays));

    public override string ToString() => $"{Text(ShownOn)},{Text(KeptOn)}";

    public static StudyTimeOffer Read(string? stored) =>
        stored?.Split(',') is [var shown, var kept] ? new(Parse(shown), Parse(kept)) : new();

    private static string Text(DateOnly? day) => day?.ToString(Day, CultureInfo.InvariantCulture) ?? string.Empty;

    private static DateOnly? Parse(string text) =>
        DateOnly.TryParseExact(text, Day, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
