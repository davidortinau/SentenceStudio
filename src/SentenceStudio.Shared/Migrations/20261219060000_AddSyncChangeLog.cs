using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// The change log of the device sync protocol (docs/nativeaot-data-plan-2026-12.md, "Changes
    /// are caught in the database"; docs/sync-contract.md). PostgreSQL only, with no model change:
    /// devices keep their own database and never read these tables.
    /// <list type="bullet">
    /// <item>"SyncOwnerVersion": one counter per owner. Every change to a row an owner owns takes
    /// the next number. The counter's row lock is held to the end of the writing transaction, so
    /// one owner's numbers are committed in order and a pull "after N" never skips one.</item>
    /// <item>"SyncChange": per owner and row, the number of its last change and whether it was
    /// deleted. A row that moves to another owner is recorded as deleted for the old one.</item>
    /// <item>"SyncAppliedChange": the change IDs a device pushed that were applied, so a resent
    /// change does nothing the second time.</item>
    /// </list>
    /// One AFTER trigger on every synced table records the change, whatever made it: the API, the
    /// web app, the workers, CoreSync uploads, a repair script. The owner is resolved as
    /// <c>SyncRowOwners</c> resolves it; a row nobody provably owns is recorded for no one. A
    /// deleted child's parent may already be gone, so a delete's owner comes from the
    /// "SyncDeletion" log its BEFORE trigger wrote (AddSyncDeletionLog).
    /// Rows that existed before this migration are not logged: a device's first pull is a full
    /// copy read from the tables themselves.
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261219060000_AddSyncChangeLog")]
    public partial class AddSyncChangeLog : Migration
    {
        // Every synced table and where its owner is: a column, or a parent ("parent").
        internal static readonly (string Table, string Owner)[] Tables =
        [
            ("UserProfile", "Id"),
            ("ActivitySession", "UserId"),
            ("MinimalPair", "UserId"),
            ("MinimalPairAttempt", "UserId"),
            ("MinimalPairSession", "UserId"),
            ("VocabularyProgress", "UserId"),
            ("Conversation", "UserProfileId"),
            ("ConversationChunk", "UserProfileId"),
            ("ConversationMemoryState", "UserProfileId"),
            ("ConversationScenario", "UserProfileId"),
            ("DailyPlan", "UserProfileId"),
            ("DailyPlanCompletion", "UserProfileId"),
            ("DiaryEntry", "UserProfileId"),
            ("ExampleSentence", "UserProfileId"),
            ("LearnerSetting", "UserProfileId"),
            ("LearningResource", "UserProfileId"),
            ("MonitoredChannel", "UserProfileId"),
            ("NumberAttempt", "UserProfileId"),
            ("NumberMasteryProgress", "UserProfileId"),
            ("SceneImage", "UserProfileId"),
            ("SelfStudyRecent", "UserProfileId"),
            ("SkillProfile", "UserProfileId"),
            ("StreamHistory", "UserProfileId"),
            ("UserActivity", "UserProfileId"),
            ("VideoImport", "UserProfileId"),
            ("VocabularyDuplicateDecision", "UserProfileId"),
            ("VocabularyLookup", "UserProfileId"),
            ("VocabularyStageChange", "UserProfileId"),
            ("VocabularyWord", "UserProfileId"),
            ("WordAssociationScore", "UserProfileId"),
            ("ResourceVocabularyMapping", "parent"),
            ("VocabularyLearningContext", "parent"),
            ("PhraseConstituent", "parent"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE "SyncOwnerVersion" (
                    "OwnerId" text PRIMARY KEY,
                    "Version" bigint NOT NULL
                );
                CREATE TABLE "SyncChange" (
                    "OwnerId" text NOT NULL,
                    "TableName" text NOT NULL,
                    "RowId" text NOT NULL,
                    "Version" bigint NOT NULL,
                    "Deleted" boolean NOT NULL,
                    PRIMARY KEY ("OwnerId", "TableName", "RowId")
                );
                CREATE INDEX "IX_SyncChange_OwnerId_Version" ON "SyncChange" ("OwnerId", "Version");
                CREATE TABLE "SyncAppliedChange" (
                    "ChangeId" text PRIMARY KEY,
                    "OwnerId" text NOT NULL,
                    "DeviceId" text NOT NULL,
                    "Kind" text NOT NULL,
                    "AppliedAt" timestamp with time zone NOT NULL DEFAULT now()
                );
                """);

            // The owner of a row (as JSON) of a table, as SyncRowOwners resolves it.
            migrationBuilder.Sql("""
                CREATE FUNCTION sync_row_owner(tbl text, owner_column text, r jsonb) RETURNS text
                LANGUAGE plpgsql STABLE AS $$
                BEGIN
                    IF owner_column <> 'parent' THEN
                        RETURN NULLIF(r ->> owner_column, '');
                    END IF;
                    IF tbl = 'ResourceVocabularyMapping' THEN
                        RETURN (SELECT NULLIF(x."UserProfileId", '') FROM "LearningResource" x
                            WHERE x."Id" = r ->> 'ResourceId');
                    ELSIF tbl = 'VocabularyLearningContext' THEN
                        RETURN (SELECT NULLIF(x."UserId", '') FROM "VocabularyProgress" x
                            WHERE x."Id" = r ->> 'VocabularyProgressId');
                    ELSIF tbl = 'PhraseConstituent' THEN
                        RETURN (SELECT NULLIF(x."UserProfileId", '') FROM "VocabularyWord" x
                            WHERE x."Id" = r ->> 'PhraseWordId');
                    END IF;
                    RETURN NULL;
                END $$;
                """);

            migrationBuilder.Sql("""
                CREATE FUNCTION sync_change_note(owner_id text, tbl text, row_id text, gone boolean)
                RETURNS void LANGUAGE plpgsql AS $$
                DECLARE next_version bigint;
                BEGIN
                    INSERT INTO "SyncOwnerVersion" AS v ("OwnerId", "Version") VALUES (owner_id, 1)
                    ON CONFLICT ("OwnerId") DO UPDATE SET "Version" = v."Version" + 1
                    RETURNING v."Version" INTO next_version;
                    INSERT INTO "SyncChange" AS c ("OwnerId", "TableName", "RowId", "Version", "Deleted")
                    VALUES (owner_id, tbl, row_id, next_version, gone)
                    ON CONFLICT ("OwnerId", "TableName", "RowId")
                    DO UPDATE SET "Version" = excluded."Version", "Deleted" = excluded."Deleted";
                END $$;
                """);

            // TG_ARGV[0]: the owner column, or 'parent'.
            migrationBuilder.Sql("""
                CREATE FUNCTION sync_change_record() RETURNS trigger
                LANGUAGE plpgsql AS $$
                DECLARE new_owner text; old_owner text;
                BEGIN
                    IF TG_OP <> 'DELETE' THEN
                        new_owner := sync_row_owner(TG_TABLE_NAME, TG_ARGV[0], to_jsonb(NEW));
                    END IF;
                    IF TG_OP = 'UPDATE' THEN
                        old_owner := sync_row_owner(TG_TABLE_NAME, TG_ARGV[0], to_jsonb(OLD));
                    ELSIF TG_OP = 'DELETE' THEN
                        old_owner := COALESCE(
                            CASE WHEN TG_ARGV[0] <> 'parent' THEN NULLIF(to_jsonb(OLD) ->> TG_ARGV[0], '') END,
                            (SELECT d."OwnerId" FROM "SyncDeletion" d
                                WHERE d."TableName" = TG_TABLE_NAME AND d."RowId" = OLD."Id"
                                ORDER BY d."Id" DESC LIMIT 1),
                            sync_row_owner(TG_TABLE_NAME, TG_ARGV[0], to_jsonb(OLD)));
                    END IF;
                    IF new_owner IS NOT NULL THEN
                        PERFORM sync_change_note(new_owner, TG_TABLE_NAME, NEW."Id", false);
                    END IF;
                    IF old_owner IS NOT NULL AND old_owner IS DISTINCT FROM new_owner THEN
                        PERFORM sync_change_note(old_owner, TG_TABLE_NAME, OLD."Id", true);
                    END IF;
                    RETURN NULL;
                END $$;
                """);

            // Deferred to commit: the owner's counter is then locked only while the transaction
            // commits, so it cannot join a lock cycle with the rows the transaction writes, and a
            // version is still never visible before an earlier one.
            foreach (var (table, owner) in Tables)
                migrationBuilder.Sql($"""
                    CREATE CONSTRAINT TRIGGER sync_change_log AFTER INSERT OR UPDATE OR DELETE ON "{table}"
                    DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION sync_change_record('{owner}');
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _) in Tables)
                migrationBuilder.Sql($"""DROP TRIGGER IF EXISTS sync_change_log ON "{table}";""");
            migrationBuilder.Sql("""
                DROP FUNCTION IF EXISTS sync_change_record();
                DROP FUNCTION IF EXISTS sync_change_note(text, text, text, boolean);
                DROP FUNCTION IF EXISTS sync_row_owner(text, text, jsonb);
                DROP TABLE IF EXISTS "SyncAppliedChange";
                DROP TABLE IF EXISTS "SyncChange";
                DROP TABLE IF EXISTS "SyncOwnerVersion";
                """);
        }
    }
}
