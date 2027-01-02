using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Api;

/// <summary>
/// Source-generated metadata for the structured AI responses the gateway deserializes, so the
/// trimmed and NativeAOT heads need no reflection-based JSON. A new response type sent through
/// <c>SendPrompt&lt;T&gt;</c> or the AI gateway must be added to <see cref="AiResponseJsonContext"/>;
/// SourceGeneratedJsonWireTests checks every type argument in the source is listed. The context
/// lives in AppLib, not Shared, because the JSON source generator cannot see properties that the
/// MVVM toolkit generates in the same compilation (for example Question.Body and Sentence.SentenceText).
/// </summary>
internal static class AiResponseJson
{
    public static IJsonTypeInfoResolver Resolver => AiResponseJsonContext.Default;
}

[JsonSerializable(typeof(GradeResponse))]
[JsonSerializable(typeof(FreeTextVocabularyExtractionResponse))]
[JsonSerializable(typeof(VocabularyExtractionResponse))]
[JsonSerializable(typeof(BulkTranslationResponse))]
[JsonSerializable(typeof(TranslationResponse))]
[JsonSerializable(typeof(TranslationCheckDto))]
[JsonSerializable(typeof(ShadowingSentencesResponse))]
[JsonSerializable(typeof(DuplicateResolutionResponse))]
[JsonSerializable(typeof(LemmaPopulationResponse))]
[JsonSerializable(typeof(TranscriptVocabularyResponse))]
[JsonSerializable(typeof(Reply))]
[JsonSerializable(typeof(GeneratedExampleSentencesDto))]
[JsonSerializable(typeof(DiaryPromptResponse))]
[JsonSerializable(typeof(DiaryFeedbackResponse))]
[JsonSerializable(typeof(ClozureResponse))]
[JsonSerializable(typeof(WordAssociationGradeResponse))]
[JsonSerializable(typeof(StorytellerResponse))]
[JsonSerializable(typeof(SentencesResponse))]
[JsonSerializable(typeof(ContentClassificationAiResponse))]
internal sealed partial class AiResponseJsonContext : JsonSerializerContext
{
}
