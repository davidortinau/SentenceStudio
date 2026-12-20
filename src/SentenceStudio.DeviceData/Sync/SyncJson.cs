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
[JsonSerializable(typeof(SyncVocabularyCreate))]
[JsonSerializable(typeof(SyncFieldsUpdate))]
[JsonSerializable(typeof(SyncVocabularyDelete))]
[JsonSerializable(typeof(SyncVocabularyMerge))]
[JsonSerializable(typeof(SyncVocabularyKeepApart))]
[JsonSerializable(typeof(SyncVocabularyUndoDecision))]
[JsonSerializable(typeof(SyncVocabularyMark))]
[JsonSerializable(typeof(SyncResourceCreate))]
[JsonSerializable(typeof(SyncResourceDelete))]
[JsonSerializable(typeof(SyncResourceLinks))]
[JsonSerializable(typeof(SyncPhraseParts))]
[JsonSerializable(typeof(SyncHistoryAdd))]
[JsonSerializable(typeof(SyncHistoryCorrect))]
[JsonSerializable(typeof(SyncSceneImageDelete))]
[JsonSerializable(typeof(SentenceStudio.Contracts.Media.ScenePhotoUploaded))]
internal sealed partial class SyncJson : JsonSerializerContext;
