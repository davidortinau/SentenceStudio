using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// Where a word came from (docs/moeum.md, "Milestone 3"). The learner can say it on a resource
/// (<see cref="LearningResource.SourceKind"/>); otherwise its type says it. A word's source is worked
/// out from its resources each time and never stored. This is the one rule, for the devices, the server
/// and the web. Null is "not sorted".
/// </summary>
public static class WordSources
{
    public const string Drama = "drama";
    public const string Reading = "reading";
    public const string Class = "class";
    public const string Audio = "audio";
    public const string App = "app";
    public const string List = "list";

    /// <summary>What a filter calls the words without a source (<c>source:unsorted</c>). Never stored.</summary>
    public const string Unsorted = "unsorted";

    /// <summary>The kinds as they are stored, in the order they are offered.</summary>
    public static readonly IReadOnlyList<string> All = [Drama, Reading, Class, Audio, App, List];

    /// <summary>The kind as it is stored, or null for none and for a value this version does not know.</summary>
    public static string? Known(string? kind)
    {
        var value = kind?.Trim();
        foreach (var known in All)
            if (string.Equals(known, value, StringComparison.OrdinalIgnoreCase))
                return known;
        return null;
    }

    /// <summary>
    /// What a resource's type says: a picture, a conversation, "Other", no type and one this version
    /// does not know say nothing.
    /// </summary>
    public static string? FromMediaType(string? mediaType) => mediaType?.Trim().ToLowerInvariant() switch
    {
        "video" => Drama,
        "podcast" or "audio" => Audio,
        "article" or "book" or "transcript" => Reading,
        "vocabulary list" => List,
        _ => null,
    };

    /// <summary>A resource's source: what the learner said, else what its type says.</summary>
    public static string? OfResource(string? sourceKind, string? mediaType) =>
        Known(sourceKind) ?? FromMediaType(mediaType);

    /// <summary>Whether a resource says where a word came from: a smart list and My Words do not.</summary>
    public static bool Counts(string? resourceId, bool isSmart) => !isSmart && !MyWords.Is(resourceId);

    /// <summary>A resource's source as a list shows it; null too for a resource that does not count.</summary>
    public static string? OfResource(LearningResource resource) =>
        Counts(resource.Id, resource.IsSmartResource) ? OfResource(resource.SourceKind, resource.MediaType) : null;

    /// <summary>
    /// The kind to store with a resource that is being made a transcript: it keeps the source it had,
    /// which its new type would change. Null when it had none.
    /// </summary>
    public static string? KeptAsTranscript(string? sourceKind, string? mediaType) =>
        sourceKind ?? FromMediaType(mediaType);

    /// <summary>One of a word's resources, as the rule reads it.</summary>
    public readonly record struct Resource(
        string Id, string? SourceKind, string? MediaType, bool IsSmart, DateTime CreatedAt)
    {
        public static Resource Of(LearningResource resource) => new(resource.Id, resource.SourceKind,
            resource.MediaType, resource.IsSmartResource, resource.CreatedAt);
    }

    /// <summary>
    /// A word's source: that of its oldest resource with one. A word list says where a word is kept more
    /// than where it was met, so it counts only when no other resource has a source. A resource without
    /// a usable date comes after those with one, and the ID settles a tie.
    /// </summary>
    public static string? OfWord(IEnumerable<Resource> resources)
    {
        string? found = null, id = null;
        var date = DateTime.MaxValue;
        var listed = false;
        foreach (var resource in resources)
        {
            if (!Counts(resource.Id, resource.IsSmart)
                || OfResource(resource.SourceKind, resource.MediaType) is not { } source)
                continue;
            if (source == List)
            {
                listed = true;
                continue;
            }
            var created = UsableDate(resource.CreatedAt);
            if (found is not null && (created > date
                    || created == date && string.CompareOrdinal(resource.Id, id) >= 0))
                continue;
            (found, id, date) = (source, resource.Id, created);
        }
        return found ?? (listed ? List : null);
    }

    public static string? OfWord(IEnumerable<LearningResource> resources) => OfWord(resources.Select(Resource.Of));

    // PostgreSQL's -infinity reads as the smallest date, as a row never given one does.
    private static DateTime UsableDate(DateTime date) => date.Year <= 1 ? DateTime.MaxValue : date;

    /// <summary>Whether a word of this source is in a <c>source:</c> filter's list.</summary>
    public static bool Matches(string? source, string filter) =>
        string.Equals(source ?? Unsorted, filter.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The text that names a source; "Not sorted" for none.</summary>
    public static string TextKey(string? source) => Known(source) switch
    {
        Drama => "WordSource_Drama",
        Reading => "WordSource_Reading",
        Class => "WordSource_Class",
        Audio => "WordSource_Audio",
        App => "WordSource_App",
        List => "WordSource_List",
        _ => "WordSource_Unsorted",
    };

    /// <summary>A source's name in one word, for a line of small facts; null for none, which says nothing there.</summary>
    public static string? ShortTextKey(string? source) => Known(source) switch
    {
        Drama => "WordSource_DramaShort",
        Reading => "WordSource_ReadingShort",
        Class => "WordSource_ClassShort",
        Audio => "WordSource_AudioShort",
        App => "WordSource_AppShort",
        List => "WordSource_ListShort",
        _ => null,
    };

    /// <summary>What a form calls leaving the source unset: what the type then says, or "Not set".</summary>
    public static string NotSetText(string? mediaType, Func<string, string> text) =>
        FromMediaType(mediaType) is { } source
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, text("WordSource_FromType"), text(TextKey(source)))
            : text("WordSource_NotSet");
}
