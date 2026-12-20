using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SentenceStudio.Api.Sync;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The deletion log (AddSyncDeletionLog) on disposable PostgreSQL. The device sync protocol reads it for
/// every delete (docs/sync-contract.md).
/// </summary>
public sealed class SyncDeletionLogMigrationPostgresTests
{
    [ApplicationOperationPostgresFact]
    public async Task Migration_IsDiscoveredAndApplied_LogsDeletes_AndRollsBack()
    {
        await using var database = await ApplicationOperationPostgresHarness.CreateAsync(
            "sync_deletion_log", migrate: true);
        await using var db = database.NewContext();
        Assert.Contains("20261104162953_AddSyncDeletionLog", await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(28L, await TriggerCountAsync(database.ConnectionString));

        var owner = Guid.NewGuid().ToString();
        var resource = Guid.NewGuid().ToString();
        var word = Guid.NewGuid().ToString();
        var mapping = Guid.NewGuid().ToString();
        db.UserProfiles.Add(new UserProfile { Id = owner, Email = $"{owner}@example.test" });
        db.LearningResources.Add(new LearningResource { Id = resource, UserProfileId = owner });
        db.VocabularyWords.Add(new VocabularyWord { Id = word, TargetLanguageTerm = "물", UserProfileId = owner });
        db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
        {
            Id = mapping, ResourceId = resource, VocabularyWordId = word
        });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"LearningResource\" WHERE \"Id\" = {0}", resource);
        Assert.Equal(owner, await LoggedOwnerAsync(database.ConnectionString, "LearningResource", resource));
        Assert.Equal(owner, await LoggedOwnerAsync(database.ConnectionString, "ResourceVocabularyMapping", mapping));
        // Saving the link through EF recorded the word's owner, so its delete is logged for them.
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"VocabularyWord\" WHERE \"Id\" = {0}", word);
        Assert.Equal(owner, await LoggedOwnerAsync(database.ConnectionString, "VocabularyWord", word));

        // A word saved before words had an owner takes the one learner its link names, read
        // before the cascade removes the link (written with SQL so nothing records an owner).
        var keptResource = Guid.NewGuid().ToString();
        var legacyWord = Guid.NewGuid().ToString();
        var legacyLink = Guid.NewGuid().ToString();
        db.LearningResources.Add(new LearningResource { Id = keptResource, UserProfileId = owner });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "VocabularyWord" ("Id", "TargetLanguageTerm", "CreatedAt", "UpdatedAt",
                "LexicalUnitType") VALUES ({0}, 'legacy', now(), now(), 0);
            INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId")
                VALUES ({1}, {2}, {0});
            """, legacyWord, legacyLink, keptResource);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"VocabularyWord\" WHERE \"Id\" = {0}", legacyWord);
        Assert.Equal(owner, await LoggedOwnerAsync(database.ConnectionString, "VocabularyWord", legacyWord));
        Assert.Equal(owner, await LoggedOwnerAsync(database.ConnectionString, "ResourceVocabularyMapping", legacyLink));

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261104153858_AddVocabularyLookup");
        Assert.Equal(0L, await TriggerCountAsync(database.ConnectionString));
        Assert.False(await TableExistsAsync(database.ConnectionString));
        await migrator.MigrateAsync();
        Assert.Equal(28L, await TriggerCountAsync(database.ConnectionString));
        Assert.True(await TableExistsAsync(database.ConnectionString));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    private static async Task<string?> LoggedOwnerAsync(string connectionString, string table, string id)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT "OwnerId" FROM "SyncDeletion" WHERE "TableName" = @table AND "RowId" = @id
            ORDER BY "Id" DESC LIMIT 1
            """, connection);
        command.Parameters.AddWithValue("table", table);
        command.Parameters.AddWithValue("id", id);
        return await command.ExecuteScalarAsync() as string;
    }

    private static async Task<long> TriggerCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM pg_trigger WHERE tgname = 'sync_deletion_log' AND NOT tgisinternal",
            connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<bool> TableExistsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT to_regclass('public.\"SyncDeletion\"') IS NOT NULL", connection);
        return (bool)(await command.ExecuteScalarAsync())!;
    }
}
