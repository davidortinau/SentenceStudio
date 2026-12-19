namespace SentenceStudio.Api.Sync.V2;

/// <summary>
/// The tables the device sync protocol carries (docs/sync-contract.md), with how each one's owner
/// is found and whether a device may write it. Mirrors SyncRowOwners and the triggers of the
/// AddSyncChangeLog migration; a table missing here is never sent and never written.
/// </summary>
internal static class DeviceSyncTables
{
    /// <summary>A table: its owner condition on alias <c>t</c> and parameter <c>@owner</c>, and its owner column.</summary>
    internal sealed record Table(string Name, string OwnerCondition, string? OwnerColumn, bool DeviceWritable);

    private static Table Direct(string name, string column, bool writable = false) =>
        new(name, $"t.\"{column}\" = @owner", column, writable);

    /// <summary>
    /// In full-copy order: parents before the rows that point at them, so a device that stops
    /// half way holds no orphans it cannot explain.
    /// </summary>
    internal static readonly IReadOnlyList<Table> All =
    [
        Direct("UserProfile", "Id"),
        Direct("LearnerSetting", "UserProfileId", writable: true),
        Direct("SkillProfile", "UserProfileId"),
        Direct("LearningResource", "UserProfileId"),
        Direct("VocabularyWord", "UserProfileId"),
        new("ResourceVocabularyMapping",
            "EXISTS (SELECT 1 FROM \"LearningResource\" r WHERE r.\"Id\" = t.\"ResourceId\" AND r.\"UserProfileId\" = @owner)",
            null, false),
        new("PhraseConstituent",
            "EXISTS (SELECT 1 FROM \"VocabularyWord\" w WHERE w.\"Id\" = t.\"PhraseWordId\" AND w.\"UserProfileId\" = @owner)",
            null, false),
        Direct("ExampleSentence", "UserProfileId"),
        Direct("VocabularyProgress", "UserId"),
        new("VocabularyLearningContext",
            "EXISTS (SELECT 1 FROM \"VocabularyProgress\" p WHERE p.\"Id\" = t.\"VocabularyProgressId\" AND p.\"UserId\" = @owner)",
            null, false),
        Direct("VocabularyStageChange", "UserProfileId"),
        Direct("DailyPlan", "UserProfileId", writable: true),
        Direct("DailyPlanCompletion", "UserProfileId", writable: true),
        Direct("ActivitySession", "UserId", writable: true),
        Direct("SelfStudyRecent", "UserProfileId", writable: true),
        Direct("NumberMasteryProgress", "UserProfileId"),
        Direct("NumberAttempt", "UserProfileId"),
        Direct("StreamHistory", "UserProfileId", writable: true),
        Direct("UserActivity", "UserProfileId"),
        Direct("WordAssociationScore", "UserProfileId"),
        Direct("MinimalPair", "UserId"),
        Direct("MinimalPairSession", "UserId"),
        Direct("MinimalPairAttempt", "UserId"),
        Direct("Conversation", "UserProfileId"),
        Direct("ConversationChunk", "UserProfileId"),
        Direct("ConversationMemoryState", "UserProfileId"),
        Direct("ConversationScenario", "UserProfileId"),
        Direct("DiaryEntry", "UserProfileId"),
        Direct("MonitoredChannel", "UserProfileId"),
        Direct("VideoImport", "UserProfileId"),
        Direct("SceneImage", "UserProfileId"),
        Direct("VocabularyLookup", "UserProfileId"),
        Direct("VocabularyDuplicateDecision", "UserProfileId"),
    ];

    private static readonly Dictionary<string, Table> ByName =
        All.ToDictionary(table => table.Name, StringComparer.Ordinal);

    internal static Table? Find(string name) => ByName.GetValueOrDefault(name);
}
