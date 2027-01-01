namespace SentenceStudio.WebUI.Services;

/// <summary>
/// Where a page goes when it is left, when it was opened from somewhere other than usual: the Library's Quick
/// add, or the mountain. It is in the page's address, so it is still there after a reload.
/// </summary>
public static class ReturnTo
{
    public const string Key = "returnTo";
    public const string Library = "/library";
    public const string Mountain = "/library/mountain";
    public const string Settings = "/settings";

    /// <summary>
    /// The page named in the address, else <paramref name="usual"/>. Only a page of this app: an address can be
    /// written by anyone, and one that starts with two slashes is another site.
    /// </summary>
    public static string Or(string? named, string usual) =>
        named is ['/', ..] && named is not ['/', '/' or '\\', ..] && !named.Any(char.IsControl) ? named : usual;

    /// <summary><paramref name="url"/>, and back to <paramref name="page"/> from there; as it is without one.</summary>
    public static string Via(string url, string? page) => string.IsNullOrEmpty(page) ? url
        : $"{url}{(url.Contains('?') ? '&' : '?')}{Key}={Uri.EscapeDataString(page)}";
}
