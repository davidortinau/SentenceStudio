using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SentenceStudio.Shared.Migrations
{
    /// <summary>
    /// One plan per learner, day and target language (Captain 2026-12-15): a Language column on
    /// DailyPlan and DailyPlanCompletion, filled for existing rows from the learner's target
    /// language, and the plan's unique key widened to (owner, date, language). No row is removed.
    /// </summary>
    public partial class AddPlanLanguage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "DailyPlan",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "DailyPlanCompletion",
                type: "text",
                nullable: true);

            // Every plan made so far was made for the learner's target language at the time; the
            // profile's current one is the best record of it. Ad-hoc ("adhoc-") rows belong to no plan.
            migrationBuilder.Sql(
                "UPDATE \"DailyPlan\" SET \"Language\" = (SELECT NULLIF(TRIM(\"TargetLanguage\"), '') FROM \"UserProfile\" "
                + "WHERE \"UserProfile\".\"Id\" = \"DailyPlan\".\"UserProfileId\") WHERE \"Language\" IS NULL;");
            migrationBuilder.Sql(
                "UPDATE \"DailyPlanCompletion\" SET \"Language\" = (SELECT NULLIF(TRIM(\"TargetLanguage\"), '') FROM \"UserProfile\" "
                + "WHERE \"UserProfile\".\"Id\" = \"DailyPlanCompletion\".\"UserProfileId\") "
                + "WHERE \"Language\" IS NULL AND \"PlanItemId\" NOT LIKE 'adhoc-%';");

            migrationBuilder.DropIndex(
                name: "IX_DailyPlan_UserProfileId_Date",
                table: "DailyPlan");

            migrationBuilder.CreateIndex(
                name: "IX_DailyPlan_UserProfileId_Date_Language",
                table: "DailyPlan",
                columns: new[] { "UserProfileId", "Date", "Language" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DailyPlan_UserProfileId_Date_Language",
                table: "DailyPlan");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "DailyPlanCompletion");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "DailyPlan");

            // Not unique again: two languages' plans for one day may remain, and none is removed.
            migrationBuilder.CreateIndex(
                name: "IX_DailyPlan_UserProfileId_Date",
                table: "DailyPlan",
                columns: new[] { "UserProfileId", "Date" });
        }
    }
}
