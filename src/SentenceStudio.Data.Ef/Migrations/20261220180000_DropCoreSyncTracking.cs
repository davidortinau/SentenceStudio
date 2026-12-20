using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// Removes what CoreSync's PostgreSQL provider (CoreSync.PostgreSQL 0.1.129-local3,
    /// <c>PostgreSQLSyncProvider</c>) created at API startup, now that no client syncs through it
    /// (docs/sync-contract.md is the only sync protocol). PostgreSQL only, with no model change:
    /// the provider made these objects outside EF.
    /// <list type="bullet">
    /// <item>Per tracked table, the AFTER INSERT, UPDATE and DELETE triggers
    /// <c>__{table}_ct_{op}__</c> and their functions of the same name
    /// (<c>SetupTableForFullChangeDetection</c>; <c>DisableChangeTrackingForTable</c> drops them
    /// the same way).</item>
    /// <item>The change-tracking table <c>__core_sync_ct</c> (with its sequence and three indexes),
    /// the per-store cursor table <c>__core_sync_remote_anchor</c> and the store id table
    /// <c>__core_sync_local_id</c> (<c>InitializeStoreAsync</c>; <c>RemoveProvisionAsync</c> drops
    /// the same three).</item>
    /// </list>
    /// These hold change positions, store ids and cursors, no learner content: every learner row
    /// stays in its own table, and the device sync protocol's own log ("SyncChange",
    /// "SyncOwnerVersion", "SyncAppliedChange", "SyncDeletion" and their triggers) is untouched.
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261220180000_DropCoreSyncTracking")]
    public partial class DropCoreSyncTracking : Migration
    {
        // Every table CoreSync was ever configured to track (SharedSyncRegistration.ConfigureSyncTables
        // in every version of the repository's history).
        internal static readonly string[] TrackedTables =
        [
            "ActivitySession", "Challenge", "Conversation", "ConversationChunk",
            "ConversationMemoryState", "ConversationScenario", "DailyPlan", "DailyPlanCompletion",
            "DiaryEntry", "ExampleSentence", "LearnerSetting", "LearningResource", "MinimalPair",
            "MinimalPairAttempt", "MinimalPairSession", "MonitoredChannel", "NumberAttempt",
            "NumberMasteryProgress", "PhraseConstituent", "ResourceVocabularyMapping", "SceneImage",
            "SelfStudyRecent", "SkillProfile", "StreamHistory", "UserActivity", "UserProfile",
            "VideoImport", "VocabularyDuplicateDecision", "VocabularyLearningContext", "VocabularyList",
            "VocabularyLookup", "VocabularyProgress", "VocabularyStageChange", "VocabularyWord",
            "WordAssociationScore",
        ];

        internal static readonly string[] Operations = ["insert", "update", "delete"];

        internal static readonly string[] TrackingTables =
            ["__core_sync_ct", "__core_sync_remote_anchor", "__core_sync_local_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in TrackedTables)
            {
                foreach (var op in Operations)
                {
                    // Unquoted as the provider wrote them, so PostgreSQL folds them to the same
                    // lower-case names. The trigger first: its function cannot be dropped while a
                    // trigger uses it.
                    migrationBuilder.Sql($"""
                        DROP TRIGGER IF EXISTS __{table}_ct_{op}__ ON "{table}";
                        DROP FUNCTION IF EXISTS __{table}_ct_{op}__();
                        """);
                }
            }

            foreach (var table in TrackingTables)
            {
                migrationBuilder.Sql($"""DROP TABLE IF EXISTS "{table}";""");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to restore: no migration created these objects, the CoreSync provider did at
            // startup, and nothing in the repository provisions them any more.
        }
    }
}
