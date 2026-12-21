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
/// The vocabulary lookup table on disposable PostgreSQL: the migration up, down and up again.
/// </summary>
public sealed class VocabularyLookupMigrationPostgresTests
{
    private static readonly DateTime Day = new(2026, 11, 4, 9, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task Migration_UpCreatesTheTable_DownDropsOnlyIt_UpAgainIsClean()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync("lookup_migration");
        await using (var db = database.NewContext())
        {
            Assert.Contains("20261104153858_AddVocabularyLookup",
                await db.Database.GetAppliedMigrationsAsync());
            db.UserProfiles.Add(new UserProfile { Id = "owner-a", Email = "a@example.test" });
            await db.SaveChangesAsync();
            db.VocabularyLookups.Add(new VocabularyLookup
            {
                Id = "lk:test", UserProfileId = "owner-a", Text = "물", Translation = "water",
                Language = "Korean", Direction = VocabularyLookupDirection.ToTarget,
                Activity = VocabularyLookupActivity.Writing,
                FirstLookedUpAt = Day, LastLookedUpAt = Day.AddMinutes(1)
            });
            await db.SaveChangesAsync();
        }
        await using (var reread = database.NewContext())
        {
            var row = await reread.VocabularyLookups.AsNoTracking().SingleAsync();
            Assert.Equal(VocabularyLookupDirection.ToTarget, row.Direction);
            Assert.Equal(Day.AddMinutes(1), row.LastLookedUpAt);
            Assert.Equal(DateTimeKind.Utc, row.LastLookedUpAt.Kind);
        }

        await using (var down = database.NewContext())
            await down.GetService<IMigrator>().MigrateAsync("20261103230000_SyncOwnersPhase3");
        await using (var check = database.NewContext())
        {
            var connection = check.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT to_regclass('\"VocabularyLookup\"') IS NULL";
            Assert.Equal(true, await command.ExecuteScalarAsync());
            Assert.Equal(1, await check.UserProfiles.CountAsync());
        }

        await using (var up = database.NewContext())
        {
            await up.Database.MigrateAsync();
            Assert.Empty(await up.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await up.VocabularyLookups.CountAsync());
        }
    }
}
