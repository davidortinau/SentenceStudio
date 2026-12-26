using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SentenceStudio.Contracts.Ai;
using SentenceStudio.Contracts.Speech;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.Notices;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Source-generated JSON for the native adapters, so the trimmed and NativeAOT heads need no
/// reflection-based JSON. Each call keeps its existing options and only resolves metadata here,
/// so names, casing, enum converters and null handling stay as they were. A type that is not
/// listed throws <see cref="NotSupportedException"/>; NativeJsonContextTests round-trips each one.
/// </summary>
internal static class NativeJson
{
    /// <summary>The Web defaults of the parameterless System.Net.Http.Json overloads.</summary>
    internal static JsonSerializerOptions Web { get; } =
        new(JsonSerializerDefaults.Web) { TypeInfoResolver = NativeJsonContext.Default };

    /// <summary>The default options of the parameterless JsonSerializer overloads.</summary>
    internal static JsonSerializerOptions Default { get; } =
        new() { TypeInfoResolver = NativeJsonContext.Default };

    internal static JsonTypeInfo<T> Info<T>(JsonSerializerOptions options) =>
        (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));

    internal static string Serialize<T>(T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(value, Info<T>(options));

    internal static T? Deserialize<T>(string json, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize(json, Info<T>(options));
}

[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(NativeNoticeCenter.StoredNotice[]))]
[JsonSerializable(typeof(NativeQuizVoiceResponse))]
[JsonSerializable(typeof(VocabQuizSentenceGrade[]))]
[JsonSerializable(typeof(IReadOnlyList<VocabQuizSentenceGrade>))]
[JsonSerializable(typeof(NativeQuizSentenceReceipts.SentenceReceiptJournal))]
[JsonSerializable(typeof(VocabularyAttempt))]
[JsonSerializable(typeof(NativeQuizAttemptReceipts.StoredAttemptReceipt))]
[JsonSerializable(typeof(NativeApiProfileRemoteStore.RemoteProfile))]
[JsonSerializable(typeof(NativeApiProfileRemoteStore.SavedProfile))]
[JsonSerializable(typeof(NativeApiProfileRemoteStore.OnboardingProfileWrite))]
[JsonSerializable(typeof(NativeApiProfileRemoteStore.LearningModeWrite))]
[JsonSerializable(typeof(NativeApiProfileRemoteStore.ProfileWrite))]
[JsonSerializable(typeof(NativeApiProfileRemoteStore.StudySettingsWrite))]
[JsonSerializable(typeof(SynthesizeTimestampedRequest))]
[JsonSerializable(typeof(SynthesizeTimestampedResponse))]
[JsonSerializable(typeof(NativeReadingAudioSource.CacheMeta))]
[JsonSerializable(typeof(NativeShadowingTimingsFile))]
[JsonSerializable(typeof(RealtimeClientSecretResponse))]
[JsonSerializable(typeof(MonitoredChannel))]
[JsonSerializable(typeof(List<MonitoredChannel>))]
[JsonSerializable(typeof(NativeYouTubeImportRecord))]
[JsonSerializable(typeof(List<NativeYouTubeImportRecord>))]
[JsonSerializable(typeof(NativeYouTubeImportRequest))]
internal sealed partial class NativeJsonContext : JsonSerializerContext;
