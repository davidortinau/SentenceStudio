namespace SentenceStudio.Data;

public static class DiaryEntryRules
{
    /// <summary>
    /// Word count that treats whitespace-separated tokens as words. Adequate for Korean
    /// (which uses whitespace between eojeol units), English, and most European languages.
    /// TODO: switch to grapheme-cluster counting for Japanese/Chinese (no whitespace).
    /// </summary>
    public static int CountWords(string? content, string? language = null)
    {
        if (string.IsNullOrWhiteSpace(content)) return 0;
        return content.Split(
            new[] { ' ', '\t', '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>
    /// Normalize an arbitrary DateTime to the UTC midnight that represents its calendar day.
    /// </summary>
    public static DateTime NormalizeEntryDate(DateTime date)
        => DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
}
