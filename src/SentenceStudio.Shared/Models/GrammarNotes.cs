using System.ComponentModel;
using System.Text.Json.Serialization;

namespace SentenceStudio.Shared.Models;

public class GrammarNotes
{
    [JsonPropertyName("original_sentence")]
    public string? OriginalSentence { get; set; }
    
    [JsonPropertyName("recommended_translation")]
    [Description("One recommended version of the sentence, in the language being learned, without a note.")]
    public string? RecommendedTranslation { get; set; }
    
    [JsonPropertyName("explanation")]
    public string? Explanation { get; set; }
}
