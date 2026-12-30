using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace SentenceStudio.Shared.Models;

[Table("GradeResponses")]
public class GradeResponse
{
    public int Id { get; set; }
    
    [JsonPropertyName("fluency_score")]
    public double Fluency { get; set; }
    
    [JsonPropertyName("fluency_explanation")]
    public string? FluencyExplanation { get; set; }
    
    [JsonPropertyName("accuracy_score")]
    public double Accuracy { get; set; }
    
    [JsonPropertyName("accuracy_explanation")]
    public string? AccuracyExplanation { get; set; }
    
    public string? RecommendedTranslation { get; set; }
    
    [NotMapped]
    [JsonPropertyName("grammar_notes")]
    public GrammarNotes? GrammarNotes { get; set; }
    
    [NotMapped]
    [JsonPropertyName("vocabulary_analysis")]
    public List<VocabularyAnalysis>? VocabularyAnalysis { get; set; }
    
    // The fields below are sent and never stored. A server or an app that is older than they are leaves
    // them out, so each can be missing.

    /// <summary>The learner's own sentence, put right. Read it through <c>SentenceCorrection</c>.</summary>
    [NotMapped]
    [JsonPropertyName("corrected_sentence")]
    [Description("The learner's sentence with only its mistakes put right; the same sentence when it has none. The scores do not depend on it.")]
    public string? CorrectedSentence { get; set; }

    [NotMapped]
    [JsonPropertyName("sentence_meaning")]
    [Description("corrected_sentence translated into the learner's own language.")]
    public string? SentenceMeaning { get; set; }

    /// <summary>One of <see cref="GradeLookAt"/>; only for a description of a picture.</summary>
    [NotMapped]
    [JsonPropertyName("look_at")]
    [Description("Only for a description of a picture, otherwise null: 'language', 'picture' or 'nothing'.")]
    public string? LookAt { get; set; }

    [NotMapped]
    [JsonPropertyName("true_sentence")]
    [Description("Only when look_at is 'picture', otherwise null: the learner's sentence made true of the picture.")]
    public string? TrueSentence { get; set; }

    [NotMapped]
    [JsonPropertyName("true_sentence_meaning")]
    [Description("Only when look_at is 'picture', otherwise null: true_sentence translated into the learner's own language.")]
    public string? TrueSentenceMeaning { get; set; }

    public DateTime CreatedAt { get; set; }
    public string ChallengeID { get; set; } = string.Empty;
}

/// <summary>The words <see cref="GradeResponse.LookAt"/> is answered with.</summary>
public static class GradeLookAt
{
    public const string Nothing = "nothing";
    public const string Language = "language";
    public const string Picture = "picture";
}

public class VocabularyAnalysis
{
    [JsonPropertyName("used_form")]
    [Description("surface form used in the sentence")]
    public string UsedForm { get; set; } = string.Empty;
    
    [JsonPropertyName("dictionary_form")]
    [Description("base dictionary form")]
    public string DictionaryForm { get; set; } = string.Empty;
    
    [JsonPropertyName("meaning")]
    public string Meaning { get; set; } = string.Empty;
    
    [JsonPropertyName("usage_correct")]
    public bool UsageCorrect { get; set; }
    
    [JsonPropertyName("usage_explanation")]
    [Description("Brief explanation of whether the word was used correctly in context")]
    public string UsageExplanation { get; set; } = string.Empty;
}
