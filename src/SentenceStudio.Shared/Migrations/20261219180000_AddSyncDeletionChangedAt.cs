using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// The device sync protocol's deletes (<c>row.delete</c>, docs/sync-contract.md) use the
    /// existing deletion log (<c>"SyncDeletion"</c>, AddSyncDeletionLog), which already records
    /// every delete path with its owner. A device's delete also records when the device made it
    /// (<c>"ChangedAt"</c>), so an edit made earlier on another device that arrives later is refused
    /// instead of bringing the row back; a delete from the web, a cascade or CoreSync has none and
    /// is compared by <c>"DeletedAt"</c>. PostgreSQL only, with no model change, like
    /// AddSyncChangeLog. The drop removes the table an unreleased build of this branch made
    /// (AddSyncTombstone, never deployed) from local databases.
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261219180000_AddSyncDeletionChangedAt")]
    public partial class AddSyncDeletionChangedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "SyncDeletion" ADD COLUMN IF NOT EXISTS "ChangedAt" timestamp with time zone NULL;
                DROP TABLE IF EXISTS "SyncTombstone";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""ALTER TABLE "SyncDeletion" DROP COLUMN IF EXISTS "ChangedAt";""");
        }
    }
}
