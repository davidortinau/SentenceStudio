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
/// The duplicate decisions table on disposable PostgreSQL: the migration up, down and up again.
/// </summary>
public sealed class VocabularyDuplicateDecisionMigrationPostgresTests
{
    private static readonly DateTime Day = new(2026, 11, 14, 9, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Migration_UpCreatesTheTable_DownDropsOnlyIt_UpAgainIsClean()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("duplicate_decision_migration");
        await using (var db = database.NewContext())
        {
            Assert.Contains("20261114203658_AddVocabularyDuplicateDecision",
                await db.Database.GetAppliedMigrationsAsync());
            db.UserProfiles.Add(new UserProfile { Id = "owner-a", Email = "a@example.test" });
            await db.SaveChangesAsync();
            db.VocabularyDuplicateDecisions.Add(new VocabularyDuplicateDecision
            {
                Id = "dd:test", UserProfileId = "owner-a", TermKey = "소리", Kind = VocabularyDuplicateDecisionKind.Merged,
                CopyIds = "word-a,word-b", KeeperId = "word-a", DecidedBy = VocabularyDuplicateDecider.Learner,
                Before = "{}", DecidedAt = Day
            });
            await db.SaveChangesAsync();
        }
        await using (var reread = database.NewContext())
        {
            var row = await reread.VocabularyDuplicateDecisions.AsNoTracking().SingleAsync();
            Assert.Equal(VocabularyDuplicateDecisionKind.Merged, row.Kind);
            Assert.Equal(VocabularyDuplicateDecider.Learner, row.DecidedBy);
            Assert.Equal(Day, row.DecidedAt);
            Assert.Equal(DateTimeKind.Utc, row.DecidedAt.Kind);
        }

        await using (var down = database.NewContext())
            await down.GetService<IMigrator>().MigrateAsync("20261104162953_AddSyncDeletionLog");
        await using (var check = database.NewContext())
        {
            var connection = check.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT to_regclass('\"VocabularyDuplicateDecision\"') IS NULL";
            Assert.Equal(true, await command.ExecuteScalarAsync());
            Assert.Equal(1, await check.UserProfiles.CountAsync());
        }

        await using (var up = database.NewContext())
        {
            await up.Database.MigrateAsync();
            Assert.Empty(await up.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await up.VocabularyDuplicateDecisions.CountAsync());
        }
    }
}
