using Microsoft.AspNetCore.Components;

namespace SentenceStudio.WebUI.Services;

/// <summary>The address of an activity with the resources it works with.</summary>
internal static class ActivityAddress
{
    // Activities that take every chosen resource; the rest take the first.
    private static readonly HashSet<string> TakesEvery = new(StringComparer.Ordinal) { "vocab-quiz", "vocab-matching", "word-association" };

    public static (string Name, string Value) Resources(string route, IReadOnlyList<string> ids) =>
        TakesEvery.Contains(route) ? ("resourceIds", string.Join(",", ids)) : ("resourceId", ids[0]);

    /// <summary>The open activity goes on with what was added for it: its address names that, and no words chosen before.</summary>
    public static void GoOnWith(NavigationManager navigation, string route, IReadOnlyList<string> made)
    {
        var (name, value) = Resources(route, made);
        navigation.NavigateTo(navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            [name] = value, ["DueOnly"] = null, ["FocusVocabularyIds"] = null,
        }), replace: true);
    }
}
