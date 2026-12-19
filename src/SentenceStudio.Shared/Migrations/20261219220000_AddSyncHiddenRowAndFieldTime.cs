using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// Two tables of the device sync protocol (docs/sync-contract.md). PostgreSQL only, with no
    /// model change, like AddSyncChangeLog: only the device sync endpoints read and write them.
    /// <list type="bullet">
    /// <item>"SyncHiddenRow": a word or minimal pair the learner deleted on a device
    /// (<c>vocabulary.delete</c>, <c>row.delete</c> of a pair). The row stays, so its answer
    /// history stays with it (Captain, 2026-12-19), but devices no longer receive it.</item>
    /// <item>"SyncFieldTime": when a device last set each field of a row it merges field by field
    /// (<c>vocabulary.update</c>, <c>profile.update</c>), so two devices' edits of different fields
    /// both stand and the later edit of the same field wins.</item>
    /// </list>
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261219220000_AddSyncHiddenRowAndFieldTime")]
    public partial class AddSyncHiddenRowAndFieldTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE "SyncHiddenRow" (
                    "TableName" text NOT NULL,
                    "RowId" text NOT NULL,
                    "OwnerId" text NOT NULL,
                    "HiddenAt" timestamp with time zone NOT NULL,
                    PRIMARY KEY ("TableName", "RowId")
                );
                CREATE INDEX "IX_SyncHiddenRow_OwnerId" ON "SyncHiddenRow" ("OwnerId");
                CREATE TABLE "SyncFieldTime" (
                    "TableName" text NOT NULL,
                    "RowId" text NOT NULL,
                    "ColumnName" text NOT NULL,
                    "ChangedAt" timestamp with time zone NOT NULL,
                    PRIMARY KEY ("TableName", "RowId", "ColumnName")
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS "SyncFieldTime";
                DROP TABLE IF EXISTS "SyncHiddenRow";
                """);
        }
    }
}
