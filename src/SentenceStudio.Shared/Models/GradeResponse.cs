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
    [Description("Every important word or phrase of the language being learned that the learner's sentence uses.")]
    public List<VocabularyAnalysis>? VocabularyAnalysis { get; set; }
    
    // The fields below are sent and never stored. A server or an app that is older than they are leaves
    // them out, so each can be missing.

    /// <summary>The learner's own sentence, put right. Read it through <c>SentenceCorrection</c>.</summary>
    [NotMapped]
    [JsonPropertyName("corrected_sentence")]
    [Description("The learner's own sentence with only its mistakes in grammar, spelling and word choice put right. It has no part in the scores. Keep every word, the word order, the politeness level and the punctuation that are not wrong, even where another way sounds more natural, and do not add a particle or word that speakers leave out. A word from another language is replaced. When nothing is wrong, repeat the learner's sentence exactly.")]
    public string? CorrectedSentence { get; set; }

    [NotMapped]
    [JsonPropertyName("sentence_meaning")]
    [Description("What corrected_sentence says, as one natural sentence translated into the learner's own language. Only the translation.")]
    public string? SentenceMeaning { get; set; }

    /// <summary>One of <see cref="GradeLookAt"/>; only for a description of a picture.</summary>
    [NotMapped]
    [JsonPropertyName("look_at")]
    [Description("Only when the sentence describes a picture, otherwise null. 'language' when corrected_sentence differs from the learner's sentence. Otherwise 'picture' when the sentence cannot be true of the picture; a general word for a more exact one (clothes for a shirt) is true. Otherwise 'nothing', also when the picture's description does not say.")]
    public string? LookAt { get; set; }

    [NotMapped]
    [JsonPropertyName("true_sentence")]
    [Description("Only when look_at is 'picture', otherwise null. The learner's sentence with only the untrue words changed, so that it is true of the picture. Add nothing that the learner did not write about.")]
    public string? TrueSentence { get; set; }

    [NotMapped]
    [JsonPropertyName("true_sentence_meaning")]
    [Description("Only when look_at is 'picture', otherwise null. true_sentence translated into the learner's own language.")]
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
    [Description("The word exactly as it stands in the learner's sentence.")]
    public string UsedForm { get; set; } = string.Empty;
    
    [JsonPropertyName("dictionary_form")]
    [Description("The word's base form, as a dictionary lists it.")]
    public string DictionaryForm { get; set; } = string.Empty;
    
    [JsonPropertyName("meaning")]
    [Description("What the word means, in the learner's own language.")]
    public string Meaning { get; set; } = string.Empty;
    
    [JsonPropertyName("usage_correct")]
    [Description("Whether the word is used correctly in this sentence.")]
    public bool UsageCorrect { get; set; }
    
    [JsonPropertyName("usage_explanation")]
    [Description("One short sentence on how the word is used here, in the learner's own language.")]
    public string UsageExplanation { get; set; } = string.Empty;
}
