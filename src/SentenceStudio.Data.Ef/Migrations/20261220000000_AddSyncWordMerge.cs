using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// "SyncWordMerge": which word each merged-away duplicate went into (docs/sync-contract.md).
    /// PostgreSQL only, with no model change, like AddSyncChangeLog. A merge removes the copies, so
    /// an answer a device made offline on a copy is applied to the word it was merged into instead
    /// of being refused. Written by every merge on PostgreSQL (LearningResourceRepository), read by
    /// the device sync endpoints.
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261220000000_AddSyncWordMerge")]
    public partial class AddSyncWordMerge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE "SyncWordMerge" (
                    "MergedId" text NOT NULL PRIMARY KEY,
                    "KeeperId" text NOT NULL,
                    "OwnerId" text NOT NULL,
                    "MergedAt" timestamp with time zone NOT NULL
                );
                CREATE INDEX "IX_SyncWordMerge_KeeperId" ON "SyncWordMerge" ("KeeperId");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "SyncWordMerge";""");
        }
    }
}
