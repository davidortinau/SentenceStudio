using System.Text.Json;
using System.Text.Json.Serialization;
using SentenceStudio.Contracts.Sync;

namespace SentenceStudio.DeviceData.Sync;

/// <summary>The sync messages' JSON, generated at build time (no reflection under NativeAOT).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SyncPullRequest))]
[JsonSerializable(typeof(SyncPullResponse))]
[JsonSerializable(typeof(SyncPushRequest))]
[JsonSerializable(typeof(SyncPushResponse))]
[JsonSerializable(typeof(SyncVocabularyAttempt))]
[JsonSerializable(typeof(SyncRowUpsert))]
[JsonSerializable(typeof(SyncRowDelete))]
[JsonSerializable(typeof(SyncPlanProgress))]
internal sealed partial class SyncJson : JsonSerializerContext;
