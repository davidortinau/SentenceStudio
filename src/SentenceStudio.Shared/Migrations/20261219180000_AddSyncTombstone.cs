using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// The rows devices deleted through the device sync protocol (<c>row.delete</c>,
    /// docs/sync-contract.md), with when: an older edit of the row that a device sends later is
    /// refused instead of bringing the row back. PostgreSQL only, with no model change, like
    /// AddSyncChangeLog: devices keep their own database and never read this table, and only the
    /// device sync endpoints write it.
    /// </summary>
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20261219180000_AddSyncTombstone")]
    public partial class AddSyncTombstone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE "SyncTombstone" (
                    "TableName" text NOT NULL,
                    "RowId" text NOT NULL,
                    "OwnerId" text NOT NULL,
                    "DeletedAt" timestamp with time zone NOT NULL,
                    PRIMARY KEY ("TableName", "RowId")
                );
                CREATE INDEX "IX_SyncTombstone_OwnerId" ON "SyncTombstone" ("OwnerId");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "SyncTombstone";""");
        }
    }
}
