namespace SentenceStudio.WebUI.Services;

/// <summary>
/// A Library row's Study this, as on iOS: Study opens in Self study with these resources chosen
/// (a resource row's, or the resources a word belongs to). The Study page reads the ids from the
/// address once and keeps only those Self study offers.
/// </summary>
public static class StudyThisLink
{
    public const string Query = "study";

    /// <summary>The Study page's address with the resources to choose; null with none.</summary>
    public static string? For(IEnumerable<string> resourceIds)
    {
        var ids = resourceIds.Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).ToArray();
        return ids.Length == 0 ? null : $"/?{Query}={Uri.EscapeDataString(string.Join(",", ids))}";
    }

    /// <summary>The ids an address carried, in order, each once.</summary>
    public static IReadOnlyList<string> Parse(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal).ToArray();
}
