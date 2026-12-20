using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Data;

/// <summary>
/// One successful lookup to record. The direction comes from <see cref="Origin"/> and the
/// learner's profile (<see cref="VocabularyLookupRules.DirectionFor"/>). Language is filled
/// in when absent.
/// </summary>
public sealed record VocabularyLookupEntry(
    string Text, string Translation, VocabularyLookupOrigin Origin, string Activity,
    string? ResourceId = null, string? Language = null);

public enum VocabularyLookupRecordStatus
{
    Recorded,
    /// <summary>No trusted owner, or it is not the expected one: nothing was written.</summary>
    Refused,
    /// <summary>Empty text or translation: not a lookup.</summary>
    Invalid,
    /// <summary>
    /// Which side is the target language is not known (an English translation for a learner whose
    /// native language is not English): nothing was written, so "Add to vocabulary" can never
    /// create a word with its sides swapped.
    /// </summary>
    DirectionUnknown
}

/// <summary>A lookup and the title of the learner's resource it came from, if it still exists.</summary>
public sealed record VocabularyLookupItem(VocabularyLookup Lookup, string? ResourceTitle);

/// <summary>A resource of the learner's that a lookup can be added to (owned, not smart).</summary>
public sealed record VocabularyLookupDestination(string ResourceId, string Title, string? Language);

public sealed record VocabularyLookupPage(
    IReadOnlyList<VocabularyLookupItem> Items,
    IReadOnlyList<VocabularyLookupDestination> Destinations)
{
    public static VocabularyLookupPage Empty { get; } = new([], []);

    /// <summary>
    /// Where <paramref name="lookup"/> can be added: resources in its language (or with none),
    /// the resource it came from first.
    /// </summary>
    public IReadOnlyList<VocabularyLookupDestination> DestinationsFor(VocabularyLookup lookup) =>
        Destinations
            .Where(destination => VocabularyLookupRules.LanguagesMatch(
                lookup.Language, destination.Language))
            .OrderBy(destination => destination.ResourceId == lookup.ResourceId ? 0 : 1)
            .ToArray();
}
