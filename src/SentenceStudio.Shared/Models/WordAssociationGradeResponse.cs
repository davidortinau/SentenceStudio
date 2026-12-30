using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace SentenceStudio.Shared.Models;

/// <summary>
/// AI response for batch-grading Word Association clues
/// </summary>
public class WordAssociationGradeResponse
{
    [JsonPropertyName("entries")]
    [Description("One result for each entry, in the order they were given.")]
    public List<ClueGrade> Entries { get; set; } = new();
}

/// <summary>
/// Grade result for a single user-submitted clue
/// </summary>
public class ClueGrade
{
    [JsonPropertyName("text")]
    [Description("The entry as the learner wrote it.")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("related")]
    [Description("Whether the entry is connected to the word in any way.")]
    public bool Related { get; set; }

    [JsonPropertyName("is_cloze")]
    [Description("Whether the entry is a full sentence.")]
    public bool IsCloze { get; set; }

    [JsonPropertyName("explanation")]
    [Description("What the entry means in the learner's own language, then how it connects to the word or that it does not. Under 12 words.")]
    public string Explanation { get; set; } = string.Empty;

    [JsonPropertyName("corrected_text")]
    [Description("The entry with its spelling and grammar put right; null when nothing is wrong.")]
    public string? CorrectedText { get; set; }
}
