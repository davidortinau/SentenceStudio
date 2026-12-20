using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

public static class VocabularyLookupRules
{
    /// <summary>A resource with no language accepts any lookup; otherwise the languages match.</summary>
    public static bool LanguagesMatch(string? lookupLanguage, string? resourceLanguage) =>
        string.IsNullOrWhiteSpace(resourceLanguage) || string.IsNullOrWhiteSpace(lookupLanguage)
        || string.Equals(lookupLanguage.Trim(), resourceLanguage.Trim(),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The direction a lookup's translation went, when it is known (one rule for every client):
    /// a match on the learner's own word knows its sides; the Translate prompt translates into
    /// English, so its result is the native side only for a learner whose native language is
    /// English, and only when it differs from the text (English typed in gives English back).
    /// Null means unknown: the lookup is not recorded.
    /// </summary>
    public static VocabularyLookupDirection? DirectionFor(
        VocabularyLookupOrigin origin, string? nativeLanguage, string text, string translation) =>
        origin switch
        {
            VocabularyLookupOrigin.OwnedTargetTerm => VocabularyLookupDirection.ToNative,
            VocabularyLookupOrigin.OwnedNativeTerm => VocabularyLookupDirection.ToTarget,
            VocabularyLookupOrigin.TranslatedToEnglish
                when string.Equals(nativeLanguage?.Trim(), "English", StringComparison.OrdinalIgnoreCase)
                    && SyncIds.NormalizeLookupText(text) != SyncIds.NormalizeLookupText(translation)
                => VocabularyLookupDirection.ToNative,
            _ => null
        };

    public const int MaxLimit = 200;

    /// <summary>Every client lists the newest 100 lookups (no paging).</summary>
    public const int DefaultLimit = 100;
}
