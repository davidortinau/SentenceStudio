using SentenceStudio.Services.DTOs;

namespace SentenceStudio.Services;

/// <summary>What a translation check found: the translation is right, or a better one.</summary>
public sealed record VocabularyTranslationCheckResult(
    bool IsAccurate, string? SuggestedTranslation, string? Explanation);

/// <summary>
/// Check Translation on a vocabulary entry (issue 495): one prompt and one rule for reading the
/// reply, so every client asks and decides the same way. A client sends
/// <see cref="BuildPrompt"/> through its own AI path and maps the reply with
/// <see cref="ToResult"/>.
/// </summary>
public static class VocabularyTranslationCheck
{
    /// <summary>A reply longer than this is not a term's translation; it is not offered.</summary>
    public const int MaxSuggestionLength = 500;

    /// <summary>The language a check names for an entry: its own, Korean when it has none.</summary>
    public static string LanguageOf(string? language) =>
        string.IsNullOrWhiteSpace(language) ? "Korean" : language.Trim();

    public static string BuildPrompt(
        string targetTerm, string nativeTerm, string targetLanguage, string nativeLanguage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTerm);
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeTerm);
        return string.Join(" ",
            $"A language learner keeps a vocabulary entry for the {targetLanguage} word or phrase \"{targetTerm.Trim()}\".",
            $"Its stored {nativeLanguage} translation is \"{nativeTerm.Trim()}\".",
            "Check whether that translation is accurate.",
            "\nGuidelines:",
            "- Judge the meaning of the whole word or phrase, not of one part of it.",
            "- Accept a translation that is correct even when another wording is also possible; do not correct style, capitalisation or punctuation.",
            "- Mark it inaccurate when it is wrong, misleading, or so vague or narrow that the learner would misunderstand or misuse the term.",
            $"- Suggest the best short dictionary-style {nativeLanguage} translation, with a brief clarification in parentheses only when it is needed.",
            $"- Explain in one short sentence, in {nativeLanguage}.");
    }

    /// <summary>
    /// The reply as a result; null when there is no usable reply (none, or "inaccurate" with no
    /// suggestion). A suggestion that only repeats the learner's translation means it is right.
    /// </summary>
    public static VocabularyTranslationCheckResult? ToResult(TranslationCheckDto? reply, string nativeTerm)
    {
        if (reply is null)
            return null;
        var explanation = string.IsNullOrWhiteSpace(reply.Explanation) ? null : reply.Explanation.Trim();
        var suggestion = string.IsNullOrWhiteSpace(reply.SuggestedTranslation)
            ? null : reply.SuggestedTranslation.Trim();
        if (suggestion?.Length > MaxSuggestionLength)
            suggestion = null;
        var same = suggestion is not null && string.Equals(suggestion, (nativeTerm ?? string.Empty).Trim(),
            StringComparison.OrdinalIgnoreCase);
        if (reply.IsAccurate || same)
            return new(true, null, explanation);
        return suggestion is null ? null : new(false, suggestion, explanation);
    }
}
