using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations.Sqlite;

/// <summary>
/// Hand-written SQLite twin of the PostgreSQL migration with the same id: settings by language
/// (schema change approved by the Captain; docs/settings-by-language.md). One new, empty,
/// owner-scoped table; no existing row is touched. The inline attributes are mandatory: without
/// [Migration], EF never applies it on devices.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261217140000_AddLearnerSetting")]
public partial class AddLearnerSetting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LearnerSetting",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                UserProfileId = table.Column<string>(type: "TEXT", nullable: false),
                Language = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<string>(type: "TEXT", nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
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
