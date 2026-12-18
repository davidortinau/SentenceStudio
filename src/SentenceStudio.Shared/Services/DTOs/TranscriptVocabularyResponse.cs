using System.ComponentModel;

namespace SentenceStudio.Services.DTOs;

/// <summary>
/// The AI's answer when Resource edit's Generate vocabulary reads a transcript. A small public
/// type listed in <c>AiResponseJsonContext</c> (the gateway's source-generated serializer reads
/// only listed types), so the AI's JSON is not tied to the <c>VocabularyWord</c> entity.
/// </summary>
public class TranscriptVocabularyResponse
{
    [Description("Every vocabulary item found in the transcript")]
    public List<TranscriptVocabularyItem> Vocabulary { get; set; } = new();
}

public class TranscriptVocabularyItem
{
    [Description("The word or expression in the target language, in dictionary form")]
    public string TargetLanguageTerm { get; set; } = string.Empty;

    [Description("The translation in the learner's native language")]
    public string NativeLanguageTerm { get; set; } = string.Empty;

    [Description("The dictionary root form in the target language, e.g. 주문하다 → 주문, 대학교 때 → 대학교")]
    public string? Lemma { get; set; }

    [Description("The language of the term, usually the target language, or the actual language when a term is borrowed or mixed")]
    public string? Language { get; set; }
}
