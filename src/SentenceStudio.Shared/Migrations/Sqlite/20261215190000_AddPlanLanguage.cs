using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Data;

#nullable disable

namespace SentenceStudio.Shared.Migrations.Sqlite;

/// <summary>
/// Hand-written SQLite twin of the PostgreSQL migration with the same id: one plan per learner,
/// day and target language (Captain 2026-12-15). Adds Language to DailyPlan and
/// DailyPlanCompletion, fills it for existing rows from the learner's target language and widens
/// the plan's unique key. No row is removed. The inline attributes are mandatory: without
/// [Migration], EF never applies it on devices.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261215190000_AddPlanLanguage")]
public partial class AddPlanLanguage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Language",
            table: "DailyPlan",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Language",
            table: "DailyPlanCompletion",
            type: "TEXT",
            nullable: true);

        // Every plan made so far was made for the learner's target language at the time; the
        // profile's current one is the best record of it. Ad-hoc ("adhoc-") rows belong to no plan.
        // The server fills its own rows the same way and every device downloads them, so the
        // device's fill must not be recorded as a local change: CoreSync uploads before it
        // downloads and would push this device's older copy of each plan row over the server's.
        // Its update triggers on the two tables are dropped first; CoreSync provisioning creates
        // them again at startup, straight after migrating and before any sync.
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"__DailyPlan_ct-UPDATE__\";");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"__DailyPlanCompletion_ct-UPDATE__\";");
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

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DailyPlan_UserProfileId_Date_Language",
            table: "DailyPlan");

        // EF's SQLite generator drops a column by rebuilding the table from the previous
        // migration's model, which the hand-written twins do not carry (NotSupportedException:
        // DropColumnOperation). SQLite drops a plain column itself once its index is gone.
        migrationBuilder.Sql("ALTER TABLE \"DailyPlanCompletion\" DROP COLUMN \"Language\";");
        migrationBuilder.Sql("ALTER TABLE \"DailyPlan\" DROP COLUMN \"Language\";");

        // Not unique again: two languages' plans for one day may remain, and none is removed.
        migrationBuilder.CreateIndex(
            name: "IX_DailyPlan_UserProfileId_Date",
            table: "DailyPlan",
            columns: new[] { "UserProfileId", "Date" });
    }
}
