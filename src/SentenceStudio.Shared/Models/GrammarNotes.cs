using System.ComponentModel;
using System.Text.Json.Serialization;

namespace SentenceStudio.Shared.Models;

public class GrammarNotes
{
    [JsonPropertyName("original_sentence")]
    [Description("The learner's sentence as it was written.")]
    public string? OriginalSentence { get; set; }
    
    [JsonPropertyName("recommended_translation")]
    [Description("The sentence a native speaker would recommend for what the learner means. It may be worded differently.")]
    public string? RecommendedTranslation { get; set; }
    
    [JsonPropertyName("explanation")]
    [Description("The grammar behind what was wrong or right, briefly, in the learner's own language.")]
    public string? Explanation { get; set; }
}
