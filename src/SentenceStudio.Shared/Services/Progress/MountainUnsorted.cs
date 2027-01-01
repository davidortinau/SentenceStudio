namespace SentenceStudio.Services.Progress;

/// <summary>A resource that does not say where its words are from, and how many words not sorted it holds.</summary>
public sealed record UnsortedResource(string Id, string Title, string? MediaType, int Words);

/// <summary>
/// What is behind the words not sorted: resources that can say where they are from, the one with the most words
/// first, and the words in none (only in My Words, a smart list or nothing), which have to be put in one first.
/// </summary>
public sealed record MountainUnsorted(IReadOnlyList<UnsortedResource> Resources, IReadOnlyList<string> WithoutResource)
{
    /// <summary>One resource of a word, with its title for the list.</summary>
    public readonly record struct Resource(string Id, string Title, string? MediaType, bool IsSmart);

    /// <param name="words">The words not sorted, each with all of its resources.</param>
    public static MountainUnsorted From(IEnumerable<(string WordId, IEnumerable<Resource> Resources)> words)
    {
        var (found, without) = (new Dictionary<string, (Resource Resource, int Words)>(StringComparer.Ordinal), new List<string>());
        foreach (var (wordId, resources) in words)
        {
            var any = false;
            foreach (var resource in resources.Where(resource => WordSources.Counts(resource.Id, resource.IsSmart)))
            {
                any = true;
                found[resource.Id] = (resource, found.GetValueOrDefault(resource.Id).Words + 1);
            }
            if (!any)
                without.Add(wordId);
        }
        return new([.. found.Values.OrderByDescending(item => item.Words).ThenBy(item => item.Resource.Title, StringComparer.CurrentCulture)
            .ThenBy(item => item.Resource.Id, StringComparer.Ordinal)
            .Select(item => new UnsortedResource(item.Resource.Id, item.Resource.Title, item.Resource.MediaType, item.Words))], without);
    }
}
