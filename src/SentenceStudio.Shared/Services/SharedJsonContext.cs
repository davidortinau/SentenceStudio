using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// Source-generated JSON metadata for Shared's own types. Callers with their own options keep
/// them and set this as the resolver, so names, casing and null handling stay as before.
/// </summary>
[JsonSerializable(typeof(PlanNarrative))]
[JsonSerializable(typeof(List<GrammarCorrectionDto>))]
[JsonSerializable(typeof(VocabularyDuplicateUndoRecord))]
[JsonSerializable(typeof(VocabQuizSavedState))]
[JsonSerializable(typeof(VocabQuizSessionSnapshot))]
[JsonSerializable(typeof(VersionCheckResult))]
[JsonSerializable(typeof(List<SentenceStudio.Services.Vocabulary.VocabularyPartOfSpeechRequestItem>))]
[JsonSerializable(typeof(VocabularyDuplicateResolver.PromptGroup[]))]
internal sealed partial class SharedJsonContext : JsonSerializerContext
{
    /// <summary>The type metadata for <paramref name="options"/>, which must use this context as resolver.</summary>
    internal static JsonTypeInfo<T> Info<T>(JsonSerializerOptions options) =>
        (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
}
