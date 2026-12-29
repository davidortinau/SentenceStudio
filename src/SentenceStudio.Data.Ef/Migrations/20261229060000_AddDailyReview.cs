using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SentenceStudio.Shared.Migrations;

/// <summary>
/// Daily Review (docs/daily-review-plan.md): the words it brings back and the answers given in it.
/// Two new, empty, owner-scoped tables, with the deletion and change-log triggers every synced
/// table has (AddSyncDeletionLog, AddSyncChangeLog). No existing row is touched.
/// </summary>
public partial class AddDailyReview : Migration
{
    private static readonly string[] Tables = ["DailyReviewWord", "DailyReviewAnswer"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DailyReviewWord",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                UserProfileId = table.Column<string>(type: "text", nullable: false),
                VocabularyWordId = table.Column<string>(type: "text", nullable: false),
                Language = table.Column<string>(type: "text", nullable: false),
                SourceDay = table.Column<string>(type: "text", nullable: false),
                PickedOn = table.Column<string>(type: "text", nullable: false),
                VisitsDone = table.Column<int>(type: "integer", nullable: false),
                NextVisitOn = table.Column<string>(type: "text", nullable: false),
                MissedStep = table.Column<string>(type: "text", nullable: true),
                CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_DailyReviewWord", x => x.Id));
        migrationBuilder.CreateIndex(
            name: "IX_DailyReviewWord_UserProfileId_NextVisitOn",
            table: "DailyReviewWord",
            columns: ["UserProfileId", "NextVisitOn"]);
        migrationBuilder.CreateTable(
            name: "DailyReviewAnswer",
            columns: table => new
            {
                Id = table.Column<string>(type: "text", nullable: false),
                UserProfileId = table.Column<string>(type: "text", nullable: false),
                VocabularyWordId = table.Column<string>(type: "text", nullable: false),
                DailyReviewWordId = table.Column<string>(type: "text", nullable: true),
                SessionDay = table.Column<string>(type: "text", nullable: false),
                Kind = table.Column<string>(type: "text", nullable: false),
                Step = table.Column<string>(type: "text", nullable: false),
                Prompt = table.Column<string>(type: "text", nullable: false),
                ExpectedAnswer = table.Column<string>(type: "text", nullable: false),
                UserInput = table.Column<string>(type: "text", nullable: true),
                WasCorrect = table.Column<bool>(type: "boolean", nullable: true),
                ResponseTimeMs = table.Column<int>(type: "integer", nullable: false),
                AnsweredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_DailyReviewAnswer", x => x.Id));
        migrationBuilder.CreateIndex(
            name: "IX_DailyReviewAnswer_UserProfileId_VocabularyWordId",
            table: "DailyReviewAnswer",
            columns: ["UserProfileId", "VocabularyWordId"]);

        foreach (var table in Tables)
            migrationBuilder.Sql($"""
                CREATE TRIGGER sync_deletion_log BEFORE DELETE ON "{table}"
                FOR EACH ROW EXECUTE FUNCTION sync_deletion_by_owner_column('UserProfileId');
                CREATE CONSTRAINT TRIGGER sync_change_log AFTER INSERT OR UPDATE OR DELETE ON "{table}"
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION sync_change_record('UserProfileId');
                """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
            migrationBuilder.DropTable(name: table);
    }
}
