using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// Study dashboard redesign (Captain 2026-12-15, schema change approved): the Self study
    /// combinations a learner studied (SelfStudyRecent) and each change of a word's stage
    /// (VocabularyStageChange). Two new, empty, owner-scoped tables; no existing row is touched.
    /// </summary>
    public partial class AddStudyDashboardTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SelfStudyRecent",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    UserProfileId = table.Column<string>(type: "text", nullable: false),
                    Language = table.Column<string>(type: "text", nullable: false),
                    ResourceIds = table.Column<string>(type: "text", nullable: false),
                    SkillId = table.Column<string>(type: "text", nullable: true),
                    LastStudiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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
                    Id = table.Column<string>(type: "text", nullable: false),
                    UserProfileId = table.Column<string>(type: "text", nullable: false),
                    VocabularyWordId = table.Column<string>(type: "text", nullable: false),
                    FromStage = table.Column<string>(type: "text", nullable: false),
                    ToStage = table.Column<string>(type: "text", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VocabularyStageChange");

            migrationBuilder.DropTable(
                name: "SelfStudyRecent");
        }
    }
}
