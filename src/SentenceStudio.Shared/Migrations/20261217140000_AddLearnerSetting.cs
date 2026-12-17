using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SentenceStudio.Shared.Migrations;

/// <summary>
/// Settings by language (schema change approved by the Captain;
/// docs/settings-by-language.md): one row per learner, study language and setting name. One new,
/// empty, owner-scoped table; no existing row is touched.
/// </summary>
public partial class AddLearnerSetting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LearnerSetting",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                UserProfileId = table.Column<string>(type: "text", nullable: false),
                Language = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LearnerSetting", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LearnerSetting_UserProfileId_UpdatedAt",
            table: "LearnerSetting",
            columns: new[] { "UserProfileId", "UpdatedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LearnerSetting");
    }
}
