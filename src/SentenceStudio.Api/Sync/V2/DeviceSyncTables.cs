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
    internal sealed record Table(string Name, string OwnerCondition, string? OwnerColumn, WriteRule? Write = null,
        HistoryRule? History = null)
    {
        public bool DeviceWritable => Write is not null && OwnerColumn is not null;

        /// <summary>A history table: devices add rows (<c>history.add</c>), never change them.</summary>
        public bool DeviceAppends => History is not null && OwnerColumn is not null;
    }

    /// <summary>
    /// A column that holds the ID of a row in another table with an owner column of its own: a
    /// device may only point it at a row of the same learner (or leave it null).
    /// </summary>
    internal sealed record Reference(string Column, string Table);

    /// <summary>How a device adds rows to a history table, and what its rows may point at.</summary>
    internal sealed record HistoryRule(IReadOnlyList<Reference>? References = null);

    /// <summary>
    /// How the server settles a device's change to a row it holds (docs/sync-contract.md, "Write
    /// rules").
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
    /// <param name="References">Columns that must point at the learner's own rows.</param>
    /// <param name="Fixed">Columns a device never sets: the server keeps them.</param>
    /// <param name="ReadOnlyWhen">
    /// A condition on the stored row (alias <c>t</c>) under which a device may not change or
    /// delete it (a smart resource, which the server keeps).
    /// </param>
    /// <param name="HideOnDelete">
    /// A delete hides the row instead of removing it, so its history stays (<c>SyncHiddenRow</c>).
    /// </param>
    /// <param name="FollowsMerges">
    /// A row sent for a word merged away since counts for the word kept. Not for a table whose merge
    /// does more than move the row (a minimal pair could become one word twice).
    /// </param>
    internal sealed record WriteRule(string ChangedAt, IReadOnlyList<string>? KeepEarliest = null,
        bool FirstCreationWins = false, IReadOnlyList<string>? Key = null, string? KeyCondition = null,
        IReadOnlyList<string>? AddedTo = null, IReadOnlyList<Reference>? References = null,
        IReadOnlyList<string>? Fixed = null, string? ReadOnlyWhen = null, bool HideOnDelete = false,
        bool FollowsMerges = false);

    private static Table Direct(string name, string column, WriteRule? write = null, HistoryRule? history = null) =>
        new(name, $"t.\"{column}\" = @owner", column, write, history);

    /// <summary>
    /// A table whose rows a delete hides (<see cref="WriteRule.HideOnDelete"/>): a hidden row is
    /// not the owner's as far as devices are concerned, so a pull sends it as removed. A row is
    /// hidden only for the owner who hid it.
    /// </summary>
    private static Table Hideable(string name, string column, WriteRule? write = null) =>
        new(name, $"t.\"{column}\" = @owner AND NOT EXISTS (SELECT 1 FROM \"SyncHiddenRow\" h "
            + $"WHERE h.\"TableName\" = '{name}' AND h.\"RowId\" = t.\"Id\" AND h.\"OwnerId\" = t.\"{column}\")", column, write);

    /// <summary>
    /// A table whose rows belong to a word: a row of a word the owner hid is not the owner's for
    /// devices either (a hidden word's progress and sentences stay on the server only).
    /// </summary>
    private static Table OfWord(string name, string column, WriteRule? write = null, HistoryRule? history = null) =>
        new(name, $"t.\"{column}\" = @owner AND NOT EXISTS (SELECT 1 FROM \"SyncHiddenRow\" h "
            + $"WHERE h.\"TableName\" = 'VocabularyWord' AND h.\"RowId\" = t.\"VocabularyWordId\" AND h.\"OwnerId\" = t.\"{column}\")",
            column, write, history);

    private static readonly Reference Word = new("VocabularyWordId", "VocabularyWord");

    private static readonly WriteRule ByUpdatedAt = new("UpdatedAt");

    /// <summary>
    /// In full-copy order: parents before the rows that point at them, so a device that stops
    /// half way holds no orphans it cannot explain.
    /// </summary>
    internal static readonly IReadOnlyList<Table> All =
    [
        Direct("UserProfile", "Id"),
        Direct("LearnerSetting", "UserProfileId", ByUpdatedAt),
        Direct("SkillProfile", "UserProfileId", ByUpdatedAt),
        // Smart resources and their links are the server's: a device
        // neither makes one nor changes one.
        Direct("LearningResource", "UserProfileId", new WriteRule("UpdatedAt",
            Fixed: ["IsSmartResource", "SmartResourceType"], ReadOnlyWhen: "t.\"IsSmartResource\"")),
        // Written through vocabulary.* changes only, never row.upsert.
        Hideable("VocabularyWord", "UserProfileId"),
        new("ResourceVocabularyMapping",
            "EXISTS (SELECT 1 FROM \"LearningResource\" r WHERE r.\"Id\" = t.\"ResourceId\" AND r.\"UserProfileId\" = @owner)",
            null),
        new("PhraseConstituent",
            "EXISTS (SELECT 1 FROM \"VocabularyWord\" w WHERE w.\"Id\" = t.\"PhraseWordId\" AND w.\"UserProfileId\" = @owner)",
            null),
        OfWord("ExampleSentence", "UserProfileId", new WriteRule("UpdatedAt",
            References: [Word, new("LearningResourceId", "LearningResource")])),
        OfWord("VocabularyProgress", "UserId"),
        new("VocabularyLearningContext",
            "EXISTS (SELECT 1 FROM \"VocabularyProgress\" p WHERE p.\"Id\" = t.\"VocabularyProgressId\" AND p.\"UserId\" = @owner)",
            null),
        Direct("VocabularyStageChange", "UserProfileId"),
        // The pick an answer names may not be there yet: it is saved when the word's turn ends.
        OfWord("DailyReviewWord", "UserProfileId", new WriteRule("UpdatedAt", KeepEarliest: ["CreatedAt"], References: [Word],
            FollowsMerges: true)),
        OfWord("DailyReviewAnswer", "UserProfileId", history: new HistoryRule([Word])),
        Direct("DailyPlan", "UserProfileId", new WriteRule("UpdatedAt", FirstCreationWins: true,
            Key: ["UserProfileId", "Date", "Language"])),
        Direct("DailyPlanCompletion", "UserProfileId", new WriteRule("UpdatedAt", FirstCreationWins: true,
            Key: ["UserProfileId", "Date", "PlanItemId"], KeyCondition: "\"IsArchived\" = FALSE",
            AddedTo: ["MinutesSpent"])),
        Direct("ActivitySession", "UserId", ByUpdatedAt),
        Direct("SelfStudyRecent", "UserProfileId", new WriteRule("LastStudiedAt")),
        Direct("NumberMasteryProgress", "UserProfileId"),
        Direct("NumberAttempt", "UserProfileId", history: new HistoryRule()),
        Direct("StreamHistory", "UserProfileId", ByUpdatedAt),
        Direct("UserActivity", "UserProfileId", history: new HistoryRule()),
        Direct("WordAssociationScore", "UserProfileId", history: new HistoryRule()),
        Hideable("MinimalPair", "UserId", new WriteRule("UpdatedAt",
            References: [new("VocabularyWordAId", "VocabularyWord"), new("VocabularyWordBId", "VocabularyWord")],
            HideOnDelete: true)),
        Direct("MinimalPairSession", "UserId", ByUpdatedAt),
        Direct("MinimalPairAttempt", "UserId", history: new HistoryRule(
        [
            new("SessionId", "MinimalPairSession"), new("PairId", "MinimalPair"),
            new("PromptWordId", "VocabularyWord"), new("SelectedWordId", "VocabularyWord"),
        ])),
        // A conversation's fields are set when it starts and it has no row time: an edit is ordered
        // only against a delete, which removes its messages too (the foreign key cascades).
        Direct("Conversation", "UserProfileId", new WriteRule("CreatedAt")),
        // A message is written once; its grading may be added afterwards, by the device that sent it.
        Direct("ConversationChunk", "UserProfileId", new WriteRule("SentTime",
            References: [new("ConversationId", "Conversation")])),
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
