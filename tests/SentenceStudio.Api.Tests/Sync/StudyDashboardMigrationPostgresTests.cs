using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The Study dashboard's tables (stage changes) on disposable PostgreSQL: the migration up and down.
/// </summary>
public sealed class StudyDashboardMigrationPostgresTests
{
    private static readonly DateTime Day = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Migration_UpCreatesTheTables_ProgressSavesRecordStages_DownDropsOnlyThem()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("study_dashboard_migration");
        await using (var db = database.NewContext())
        {
            Assert.Contains("20261215180000_AddStudyDashboardTables", await db.Database.GetAppliedMigrationsAsync());
            db.UserProfiles.Add(new UserProfile { Id = "owner-a", Email = "a@example.test" });
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = "word-a", UserProfileId = "owner-a", TargetLanguageTerm = "가", NativeLanguageTerm = "a",
            });
            await db.SaveChangesAsync();
            // The save hook on PostgreSQL: a first answer records New to Learning.
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "progress-a", UserId = "owner-a", VocabularyWordId = "word-a", TotalAttempts = 1,
            });
            await db.SaveChangesAsync();
        }
        await using (var reread = database.NewContext())
        {
            var row = await reread.VocabularyStageChanges.AsNoTracking().SingleAsync();
            Assert.Equal(("owner-a", VocabularyStage.New, VocabularyStage.Learning),
                (row.UserProfileId, row.FromStage, row.ToStage));
            Assert.Equal(DateTimeKind.Utc, row.ChangedAt.Kind);
        }

        await using (var down = database.NewContext())
            await down.GetService<IMigrator>().MigrateAsync("20261114233928_AddUserProfileLearningMode");
        await using (var check = database.NewContext())
        {
            var connection = check.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT to_regclass('\"SelfStudyRecent\"') IS NULL AND to_regclass('\"VocabularyStageChange\"') IS NULL";
            Assert.Equal(true, await command.ExecuteScalarAsync());
            // The older schema has no hidden rows table for the hidden-rows filter to read.
            Assert.Equal(1, await check.VocabularyProgresses
                .IgnoreQueryFilters([SentenceStudio.Data.HiddenRows.Filter]).CountAsync());
        }

        await using (var up = database.NewContext())
        {
            await up.Database.MigrateAsync();
            Assert.Empty(await up.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await up.VocabularyStageChanges.CountAsync());
        }
    }
}
