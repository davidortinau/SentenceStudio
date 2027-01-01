using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SentenceStudio.Shared.Migrations;

/// <summary>
/// Where a resource is from, as the learner chose it (docs/moeum.md, "Milestone 3"): one nullable
/// column. No existing row is changed: null means its type says it.
/// </summary>
public partial class AddLearningResourceSourceKind : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "SourceKind",
            table: "LearningResource",
            type: "text",
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "SourceKind",
            table: "LearningResource");
}
