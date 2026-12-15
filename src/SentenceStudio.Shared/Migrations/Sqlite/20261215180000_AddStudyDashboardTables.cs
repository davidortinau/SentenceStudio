using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations.Sqlite;

/// <summary>
/// Hand-written SQLite twin of the PostgreSQL migration with the same id: the Study dashboard
/// redesign's tables (Captain 2026-12-15, schema change approved), Recent Self study combinations
/// and word stage changes. Two new, empty tables; no existing row is touched. The inline
/// attributes are mandatory: without [Migration], EF never applies it on devices.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261215180000_AddStudyDashboardTables")]
public partial class AddStudyDashboardTables : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SelfStudyRecent",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                UserProfileId = table.Column<string>(type: "TEXT", nullable: false),
                Language = table.Column<string>(type: "TEXT", nullable: false),
                ResourceIds = table.Column<string>(type: "TEXT", nullable: false),
                SkillId = table.Column<string>(type: "TEXT", nullable: true),
                LastStudiedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SelfStudyRecent", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SelfStudyRecent_UserProfileId_LastStudiedAt",
            table: "SelfStudyRecent",
            columns: new[] { "UserProfileId", "LastStudiedAt" });

        migrationBuilder.CreateTable(
            name: "VocabularyStageChange",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                UserProfileId = table.Column<string>(type: "TEXT", nullable: false),
                VocabularyWordId = table.Column<string>(type: "TEXT", nullable: false),
                FromStage = table.Column<string>(type: "TEXT", nullable: false),
                ToStage = table.Column<string>(type: "TEXT", nullable: false),
                ChangedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VocabularyStageChange", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_VocabularyStageChange_UserProfileId_ChangedAt",
            table: "VocabularyStageChange",
            columns: new[] { "UserProfileId", "ChangedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "VocabularyStageChange");

        migrationBuilder.DropTable(
            name: "SelfStudyRecent");
    }
}
