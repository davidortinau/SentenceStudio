using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// Settings by language (docs/settings-by-language.md) on disposable PostgreSQL: the migration that adds
/// the table, and the backfill that turns the profile's level into the studied language's level.
/// </summary>
public sealed class LearnerSettingPostgresTests
{
    private static readonly DateTime Day = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Migration_UpCreatesTheTable_DownDropsOnlyIt()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("learner_setting_migration");
        await using (var db = database.NewContext())
        {
            Assert.Contains("20261217140000_AddLearnerSetting", await db.Database.GetAppliedMigrationsAsync());
            db.UserProfiles.Add(new UserProfile { Id = "owner-a", Email = "a@example.test", PreferredSessionMinutes = 30 });
            await db.SaveChangesAsync();
            Assert.True(await LearnerSettingStore.SetAsync(
                db, "owner-a", "Korean", LearnerSettings.DisplayLanguage, LearnerSettings.DisplayTarget, Day, NullLogger.Instance));
        }
        await using (var reread = database.NewContext())
        {
            var row = await reread.LearnerSettings.AsNoTracking().SingleAsync();
            Assert.Equal(("owner-a", "Korean", "display.language", "target", DateTimeKind.Utc),
                (row.UserProfileId, row.Language, row.Name, row.Value, row.UpdatedAt.Kind));
        }

        await using (var down = database.NewContext())
            await down.GetService<IMigrator>().MigrateAsync("20261215190000_AddPlanLanguage");
        await using (var check = database.NewContext())
        {
            var connection = check.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT to_regclass('\"LearnerSetting\"') IS NULL";
            Assert.Equal(true, await command.ExecuteScalarAsync());
            Assert.Equal(30, (await check.UserProfiles.SingleAsync()).PreferredSessionMinutes);
        }

        await using (var up = database.NewContext())
        {
            await up.Database.MigrateAsync();
            Assert.Empty(await up.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await up.LearnerSettings.CountAsync());
        }
    }

    [ApplicationOperationPostgresFact]
    public async Task TheProfilesLevel_BecomesTheStudiedLanguagesCurrentLevel_OncePerLearner()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("learner_level_backfill");
        await using (var db = database.NewContext())
        {
            db.UserProfiles.AddRange(
                new UserProfile { Id = "owner-a", Email = "a@example.test", TargetLanguage = "Korean", TargetCEFRLevel = "B1" },
                new UserProfile { Id = "owner-b", Email = "b@example.test", TargetLanguage = "Chinese", TargetCEFRLevel = "A1" },
                new UserProfile { Id = "owner-c", Email = "c@example.test", TargetLanguage = "Korean", TargetCEFRLevel = "" });
            await db.SaveChangesAsync();
            // B already chose a level for another language: B has been through this.
            Assert.True(await LearnerSettingStore.SetAsync(
                db, "owner-b", "Korean", LearnerSettings.CurrentLevel, "topik:2", Day, NullLogger.Instance));
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(1, await LearnerLevelBackfill.AddFirstLevelsAsync(db, owner: null));
            await db.SaveChangesAsync();
            Assert.Equal(0, await LearnerLevelBackfill.AddFirstLevelsAsync(db, owner: null));
        }

        await using var check = database.NewContext();
        var rows = await check.LearnerSettings.AsNoTracking().OrderBy(row => row.UserProfileId).ToListAsync();
        Assert.Equal(
            new[] { ("owner-a", "Korean", "cefr:B1", LearnerLevelRules.ChangedAt), ("owner-b", "Korean", "topik:2", Day) },
            rows.Select(row => (row.UserProfileId, row.Language, row.Value!, row.UpdatedAt)));
        var a = await UserProfileRepository.GetLanguageSettingsAsync(check, "owner-a", NullLogger.Instance);
        Assert.Equal("B1", a!.Studied!.CurrentCefr);
    }
}
