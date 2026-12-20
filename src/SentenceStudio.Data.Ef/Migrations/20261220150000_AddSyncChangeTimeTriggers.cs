using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// When the web, the API, Sam or a server job last changed what devices merge by time
    /// (docs/sync-contract.md). PostgreSQL only, with no model change, like AddSyncChangeLog: two
    /// triggers write "SyncFieldTime" with the server's time, so a device's offline edit made
    /// before such a change does not overwrite it when it arrives later.
    /// <list type="bullet">
    /// <item>Each changed field of a profile or a word (merged field by field by
    /// <c>profile.update</c> and <c>vocabulary.update</c>). The profile has no row time of its
    /// own, so without this a device's older edit always won over the web's.</item>
    /// <item>Each word linked to or unlinked from a resource that is not a smart resource
    /// (<c>resource.link</c>, <c>resource.unlink</c>), under the row ID
    /// <c>ResourceId/VocabularyWordId</c> and the column name <c>Linked</c>.</item>
    /// </list>
    /// The device sync endpoints write the device's own times for these and turn the triggers off
    /// for their transaction (the setting <c>sentencestudio.device_sync</c>).
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261220150000_AddSyncChangeTimeTriggers")]
    public partial class AddSyncChangeTimeTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION sync_field_time() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF current_setting('sentencestudio.device_sync', true) = 'on' THEN
                        RETURN NULL;
                    END IF;
                    INSERT INTO "SyncFieldTime" AS f ("TableName", "RowId", "ColumnName", "ChangedAt")
                    SELECT TG_TABLE_NAME, NEW."Id", n.key, now()
                    FROM jsonb_each(to_jsonb(NEW)) AS n
                    WHERE n.value IS DISTINCT FROM (to_jsonb(OLD) -> n.key)
                      AND NOT (n.key = ANY (TG_ARGV))
                    ON CONFLICT ("TableName", "RowId", "ColumnName")
                    DO UPDATE SET "ChangedAt" = GREATEST(f."ChangedAt", excluded."ChangedAt");
                    RETURN NULL;
                END $$;

                CREATE TRIGGER sync_field_time AFTER UPDATE ON "UserProfile"
                    FOR EACH ROW EXECUTE FUNCTION sync_field_time('Id', 'CreatedAt');
                CREATE TRIGGER sync_field_time AFTER UPDATE ON "VocabularyWord"
                    FOR EACH ROW EXECUTE FUNCTION sync_field_time('Id', 'UserProfileId', 'CreatedAt', 'UpdatedAt');

                CREATE OR REPLACE FUNCTION sync_link_time() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    link RECORD;
                BEGIN
                    IF current_setting('sentencestudio.device_sync', true) = 'on' THEN
                        RETURN NULL;
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        link := OLD;
                    ELSE
                        link := NEW;
                    END IF;
                    IF EXISTS (SELECT 1 FROM "LearningResource" r
                               WHERE r."Id" = link."ResourceId" AND r."IsSmartResource") THEN
                        RETURN NULL;
                    END IF;
                    INSERT INTO "SyncFieldTime" AS f ("TableName", "RowId", "ColumnName", "ChangedAt")
                    VALUES ('ResourceVocabularyMapping', link."ResourceId" || '/' || link."VocabularyWordId", 'Linked', now())
                    ON CONFLICT ("TableName", "RowId", "ColumnName")
                    DO UPDATE SET "ChangedAt" = GREATEST(f."ChangedAt", excluded."ChangedAt");
                    RETURN NULL;
                END $$;

                CREATE TRIGGER sync_link_time AFTER INSERT OR DELETE ON "ResourceVocabularyMapping"
                    FOR EACH ROW EXECUTE FUNCTION sync_link_time();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS sync_link_time ON "ResourceVocabularyMapping";
                DROP FUNCTION IF EXISTS sync_link_time();
                DROP TRIGGER IF EXISTS sync_field_time ON "VocabularyWord";
                DROP TRIGGER IF EXISTS sync_field_time ON "UserProfile";
                DROP FUNCTION IF EXISTS sync_field_time();
                """);
        }
    }
}
