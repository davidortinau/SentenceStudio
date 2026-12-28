namespace SentenceStudio.Contracts.Speech;

using System.Text.Json.Serialization;

/// <summary>
/// Request body for <c>POST /api/v1/speech/synthesize-timestamped</c>.
/// Generates audio with character-level timings for either a
/// <see cref="SentenceStudio.Shared.Models.LearningResource"/> transcript (<see cref="ResourceId"/>,
/// Reading) or one phrase (<see cref="Text"/>, Shadowing). Name exactly one of the two.
/// </summary>
/// <remarks>
/// A <see cref="Text"/> request is made with the model of <c>/api/v1/speech/synthesize</c> and the
/// settings it names; a client that sends that endpoint's defaults (stability 0.75, similarity
/// boost 0.75, speed 1.0) gets a phrase that sounds as it does without timings. Older servers ignore <see cref="Text"/> and answer 400 for
/// the missing resource.
/// </remarks>
public sealed class SynthesizeTimestampedRequest
{
    [JsonPropertyName("ResourceId")] public string ResourceId { get; set; } = string.Empty;

    /// <summary>One phrase to speak, instead of a resource's transcript. Learner content: never log it.</summary>
    [JsonPropertyName("Text")] public string? Text { get; set; }
    [JsonPropertyName("VoiceId")] public string? VoiceId { get; set; }
    [JsonPropertyName("Stability")] public float Stability { get; set; } = 0.5f;
    [JsonPropertyName("SimilarityBoost")] public float SimilarityBoost { get; set; } = 0.75f;
    [JsonPropertyName("Speed")] public float Speed { get; set; } = 1.0f;
}
