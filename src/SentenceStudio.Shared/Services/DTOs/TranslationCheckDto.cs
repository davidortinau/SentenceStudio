using System.ComponentModel;

namespace SentenceStudio.Services.DTOs;

/// <summary>The AI's reading of one vocabulary entry's translation (issue 495).</summary>
public class TranslationCheckDto
{
    [Description("True when the learner's translation is an accurate, natural meaning of the term; false when it is wrong, misleading, too vague or too narrow")]
    public bool IsAccurate { get; set; }

    [Description("The best short dictionary-style translation of the term in the learner's native language. When the learner's translation is accurate, repeat it unchanged")]
    public string SuggestedTranslation { get; set; } = string.Empty;

    [Description("One short sentence, in the learner's native language, saying why the translation is right or what was wrong with it")]
    public string Explanation { get; set; } = string.Empty;
}
