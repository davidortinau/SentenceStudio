using System.Collections.Immutable;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Data;

/// <summary>
/// The Study page's language switch and its start view, the same rules on every client (web,
/// MAUI, the native heads): which languages the switch lists, which it offers under "Add a
/// language", and whether a language has anything to study yet
/// (docs/settings-by-language.md).
/// </summary>
public static class StudyLanguageChoices
{
    /// <summary>
    /// The languages the switch lists, in the app's own order: the current target language, the
    /// profile's other target languages (comma-separated) and the languages of the owner's
    /// resources, each only when the app supports it.
    /// </summary>
    public static ImmutableArray<string> Languages(
        string? current, string? profileLanguages, IEnumerable<string> contentLanguages)
        => [.. LearnerProfileOptions.StudyLanguages(current, profileLanguages, contentLanguages)];

    /// <summary>
    /// The languages the switch offers under "Add a language", in the app's own order: those the
    /// app teaches, without the ones already in the switch (<paramref name="studyLanguages"/>)
    /// and the learner's native language.
    /// </summary>
    public static ImmutableArray<string> AddableLanguages(
        IEnumerable<string> studyLanguages, string? nativeLanguage)
    {
        var native = LearnerProfileOptions.NormalizeLanguage(nativeLanguage);
        return [.. LearnerProfileOptions.TargetLanguages.Where(language =>
            !studyLanguages.Contains(language, StringComparer.OrdinalIgnoreCase)
            && !string.Equals(language, native, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>The switch for a profile's languages and the languages of the owner's content.</summary>
    public static StudyLanguageMenu Menu(
        string? targetLanguage, string? targetLanguages, string? nativeLanguage, IEnumerable<string> contentLanguages)
    {
        var studied = Languages(targetLanguage, targetLanguages, contentLanguages);
        return new(TargetLanguageScope.Normalize(targetLanguage), studied, AddableLanguages(studied, nativeLanguage));
    }
}

/// <summary>
/// One owner's Study language switch: <see cref="Current"/> is the language being studied,
/// <see cref="Studied"/> the languages listed and <see cref="Addable"/> those under "Add a
/// language".
/// </summary>
public sealed record StudyLanguageMenu(
    string? Current, ImmutableArray<string> Studied, ImmutableArray<string> Addable)
{
    /// <summary>The heading is a menu only with another language to switch to or to add.</summary>
    public bool IsMenu => Studied.Length > 1 || !Addable.IsDefaultOrEmpty;

    /// <summary>Whether the switch offers <paramref name="language"/>, listed or to add.</summary>
    public bool Offers(string? language) =>
        language is not null
        && (Studied.Contains(language, StringComparer.OrdinalIgnoreCase)
            || Addable.Contains(language, StringComparer.OrdinalIgnoreCase));
}
