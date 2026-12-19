namespace SentenceStudio.Api.Sync.V2;

/// <summary>
/// The tables the device sync protocol carries (docs/sync-contract.md), with how each one's owner
/// is found and whether a device may write it. Mirrors SyncRowOwners and the triggers of the
/// AddSyncChangeLog migration; a table missing here is never sent and never written.
/// </summary>
internal static class DeviceSyncTables
{
    /// <summary>
    /// A table: its owner condition on alias <c>t</c> and parameter <c>@owner</c>, its owner column,
    /// and how a device writes it (null: devices do not).
    /// </summary>
    internal sealed record Table(string Name, string OwnerCondition, string? OwnerColumn, WriteRule? Write = null)
    {
        public bool DeviceWritable => Write is not null && OwnerColumn is not null;
    }

    /// <summary>
    /// How the server settles a device's change to a row it holds (docs/sync-contract.md, "Write
    /// rules"). The rules of the CoreSync upload merges (<c>Api/Sync/*UploadMerge.cs</c>) carried over.
    /// </summary>
    /// <param name="ChangedAt">
    /// The time column that orders edits: a change applies when its time is the stored one's or
    /// later, and is refused otherwise. A change that does not name it is timed by when the device
    /// made it.
    /// </param>
    /// <param name="KeepEarliest">Columns that keep the earlier of the stored and the sent value.</param>
    /// <param name="FirstCreationWins">
    /// The row's ID is the same on every device (one per day): a second device's new row, told
    /// apart by another <c>CreatedAt</c>, is refused, and that device takes the stored one.
    /// </param>
    /// <param name="AddedTo">
    /// Counters devices add to through a change kind of their own (<c>plan.progress</c>): a row
    /// change may give them only a new row's starting value, never overwrite them.
    /// </param>
    /// <param name="Key">
    /// The columns that make a row one of a kind (a unique index), with the index's condition. A
    /// new row refused because the server holds another row with the same key brings that row back.
    /// </param>
    internal sealed record WriteRule(string ChangedAt, IReadOnlyList<string>? KeepEarliest = null,
        bool FirstCreationWins = false, IReadOnlyList<string>? Key = null, string? KeyCondition = null,
        IReadOnlyList<string>? AddedTo = null);

    private static Table Direct(string name, string column, WriteRule? write = null) =>
        new(name, $"t.\"{column}\" = @owner", column, write);

    private static readonly WriteRule ByUpdatedAt = new("UpdatedAt");

    /// <summary>
    /// In full-copy order: parents before the rows that point at them, so a device that stops
    /// half way holds no orphans it cannot explain.
    /// </summary>
    internal static readonly IReadOnlyList<Table> All =
    [
        Direct("UserProfile", "Id"),
        Direct("LearnerSetting", "UserProfileId", ByUpdatedAt),
        Direct("SkillProfile", "UserProfileId"),
        Direct("LearningResource", "UserProfileId"),
        Direct("VocabularyWord", "UserProfileId"),
        new("ResourceVocabularyMapping",
            "EXISTS (SELECT 1 FROM \"LearningResource\" r WHERE r.\"Id\" = t.\"ResourceId\" AND r.\"UserProfileId\" = @owner)",
            null),
        new("PhraseConstituent",
            "EXISTS (SELECT 1 FROM \"VocabularyWord\" w WHERE w.\"Id\" = t.\"PhraseWordId\" AND w.\"UserProfileId\" = @owner)",
            null),
        Direct("ExampleSentence", "UserProfileId"),
        Direct("VocabularyProgress", "UserId"),
        new("VocabularyLearningContext",
            "EXISTS (SELECT 1 FROM \"VocabularyProgress\" p WHERE p.\"Id\" = t.\"VocabularyProgressId\" AND p.\"UserId\" = @owner)",
            null),
        Direct("VocabularyStageChange", "UserProfileId"),
        Direct("DailyPlan", "UserProfileId", new WriteRule("UpdatedAt", FirstCreationWins: true,
            Key: ["UserProfileId", "Date", "Language"])),
        Direct("DailyPlanCompletion", "UserProfileId", new WriteRule("UpdatedAt", FirstCreationWins: true,
            Key: ["UserProfileId", "Date", "PlanItemId"], KeyCondition: "\"IsArchived\" = FALSE",
            AddedTo: ["MinutesSpent"])),
        Direct("ActivitySession", "UserId", ByUpdatedAt),
        Direct("SelfStudyRecent", "UserProfileId", new WriteRule("LastStudiedAt")),
        Direct("NumberMasteryProgress", "UserProfileId"),
        Direct("NumberAttempt", "UserProfileId"),
        Direct("StreamHistory", "UserProfileId", ByUpdatedAt),
        Direct("UserActivity", "UserProfileId"),
        Direct("WordAssociationScore", "UserProfileId"),
        Direct("MinimalPair", "UserId"),
        Direct("MinimalPairSession", "UserId"),
        Direct("MinimalPairAttempt", "UserId"),
        Direct("Conversation", "UserProfileId"),
        Direct("ConversationChunk", "UserProfileId"),
        Direct("ConversationMemoryState", "UserProfileId"),
        Direct("ConversationScenario", "UserProfileId"),
        Direct("DiaryEntry", "UserProfileId", new WriteRule("UpdatedAt",
            Key: ["UserProfileId", "EntryDate", "Language"])),
        Direct("MonitoredChannel", "UserProfileId"),
        Direct("VideoImport", "UserProfileId"),
        Direct("SceneImage", "UserProfileId"),
        Direct("VocabularyLookup", "UserProfileId", new WriteRule("LastLookedUpAt",
            KeepEarliest: ["FirstLookedUpAt"])),
        Direct("VocabularyDuplicateDecision", "UserProfileId"),
    ];

    private static readonly Dictionary<string, Table> ByName =
        All.ToDictionary(table => table.Name, StringComparer.Ordinal);

    internal static Table? Find(string name) => ByName.GetValueOrDefault(name);
}
