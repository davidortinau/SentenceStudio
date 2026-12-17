using System.Collections.ObjectModel;

namespace SentenceStudio.Contracts.Profiles;

/// <summary>
/// The one definition of the learner-profile choices: the languages, display languages,
/// session lengths and CEFR levels that the web Profile and Onboarding pages, native
/// onboarding and profile, and <c>PUT /api/v1/profile/me</c> offer and accept.
/// </summary>
/// <remarks>
/// A profile can already hold a value outside these lists (an older language name, a session
/// length such as 25, different casing). Saving must not force that value to change when the
/// learner edits something else, so <see cref="IsAcceptable(IReadOnlyList{string}, string?, string?)"/>
/// accepts a value that equals the stored one, and only a changed value must be a listed choice.
/// Values compare ordinally because stored language names feed language logic elsewhere.
/// </remarks>
public static class LearnerProfileOptions
{
    /// <summary>Native- and target-language choices in the web Profile page order.</summary>
    public static IReadOnlyList<string> Languages { get; } = new ReadOnlyCollection<string>(
        ["English", "Korean", "French", "German", "Spanish", "Japanese", "Chinese"]);

    /// <summary>The same languages, Korean first, for the onboarding target-language picker.</summary>
    public static IReadOnlyList<string> TargetLanguages { get; } = new ReadOnlyCollection<string>(
        ["Korean", .. Languages.Where(language => language != "Korean")]);

    /// <summary>
    /// The resource key of a language's name in the display language ("한국어" in Korean). Every
    /// choice in <see cref="Languages"/> has one; each is written out so the resource guards see
    /// the reader.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> LanguageNameKeys =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Korean"] = "NativeVocabQuiz_Language_Korean",
            ["English"] = "NativeVocabQuiz_Language_English",
            ["French"] = "NativeVocabQuiz_Language_French",
            ["German"] = "NativeVocabQuiz_Language_German",
            ["Spanish"] = "NativeVocabQuiz_Language_Spanish",
            ["Japanese"] = "NativeVocabQuiz_Language_Japanese",
            ["Chinese"] = "NativeVocabQuiz_Language_Chinese",
        });

    /// <summary>
    /// The resource key naming a stored language in the display language, or null for a name
    /// the app does not list, which is then shown as stored. The stored value never changes.
    /// </summary>
    public static string? LanguageNameKey(string? language) =>
        language is not null && LanguageNameKeys.TryGetValue(language.Trim(), out var key) ? key : null;

    /// <summary>
    /// A language as rows keyed by language store it: trimmed, and in the listed spelling when
    /// it is one of <see cref="Languages"/> whatever its casing ("korean" is "Korean"), so a
    /// difference in letter case never splits a learner's rows; null when blank.
    /// </summary>
    public static string? NormalizeLanguage(string? language)
    {
        var trimmed = language?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        return Languages.FirstOrDefault(listed =>
            string.Equals(listed, trimmed, StringComparison.OrdinalIgnoreCase)) ?? trimmed;
    }

    /// <summary>
    /// The languages a learner studies, in the app's own order: the one being studied now, the
    /// profile's other target languages (comma-separated) and the languages the learner has
    /// content in, each only when the app supports it. The Study header's switcher and Settings
    /// both offer these.
    /// </summary>
    public static IReadOnlyList<string> StudyLanguages(
        string? current, string? profileLanguages, IEnumerable<string?> contentLanguages)
    {
        ArgumentNullException.ThrowIfNull(contentLanguages);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(current))
            wanted.Add(current.Trim());
        foreach (var language in (profileLanguages ?? string.Empty).Split(',',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            wanted.Add(language);
        foreach (var language in contentLanguages)
            if (!string.IsNullOrWhiteSpace(language))
                wanted.Add(language.Trim());
        return TargetLanguages.Where(wanted.Contains).ToArray();
    }

    /// <summary>
    /// The stored display language that makes the interface follow the target language
    /// ("Same as target language").
    /// </summary>
    public const string DisplayLanguageSameAsTarget = "Target";

    /// <summary>The culture shown when a language has no interface translation.</summary>
    public const string DefaultInterfaceCulture = "en";

    /// <summary>
    /// The languages the interface is translated into (AppResources.resx and its .ko
    /// satellite), with the culture each one shows.
    /// </summary>
    public static IReadOnlyDictionary<string, string> InterfaceCultures { get; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["English"] = "en",
            ["Korean"] = "ko",
        });

    /// <summary>App display languages: each translated language, then "Same as target language".</summary>
    public static IReadOnlyList<string> DisplayLanguages { get; } =
        new ReadOnlyCollection<string>(["English", "Korean", DisplayLanguageSameAsTarget]);

    /// <summary>
    /// The interface culture for a stored display language. "Same as target language" shows the
    /// target language when the interface is translated into it, and English otherwise; an
    /// unknown or missing value shows English. Every client reads the interface culture here.
    /// </summary>
    public static string DisplayCultureFor(string? displayLanguage, string? targetLanguage)
    {
        var language = string.Equals(displayLanguage, DisplayLanguageSameAsTarget, StringComparison.Ordinal)
            ? targetLanguage?.Trim()
            : displayLanguage;
        return language is not null && InterfaceCultures.TryGetValue(language, out var culture)
            ? culture
            : DefaultInterfaceCulture;
    }

    /// <summary>Preferred session lengths, in minutes.</summary>
    public static IReadOnlyList<int> SessionMinutes { get; } =
        new ReadOnlyCollection<int>([5, 10, 15, 20, 30, 45]);

    /// <summary>Target CEFR levels.</summary>
    public static IReadOnlyList<string> CefrLevels { get; } =
        new ReadOnlyCollection<string>(["A1", "A2", "B1", "B2", "C1", "C2"]);

    /// <summary>
    /// True when <paramref name="submitted"/> is a listed choice, or is non-empty and equals the
    /// value already stored (an unchanged field is kept even when it is not listed).
    /// </summary>
    public static bool IsAcceptable(IReadOnlyList<string> choices, string? submitted, string? stored)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (string.IsNullOrWhiteSpace(submitted))
            return false;
        return choices.Contains(submitted, StringComparer.Ordinal)
            || string.Equals(submitted, stored, StringComparison.Ordinal);
    }

    /// <summary>
    /// True when <paramref name="submitted"/> is a listed session length, or is positive and
    /// equals the stored length.
    /// </summary>
    public static bool IsAcceptableSessionMinutes(int submitted, int stored) =>
        submitted > 0 && (SessionMinutes.Contains(submitted) || submitted == stored);
}
