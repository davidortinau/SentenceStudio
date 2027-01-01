using Microsoft.EntityFrameworkCore;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native;
using SentenceStudio.Services;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// Where a resource is from, between an app that has the column and one from before it
/// (docs/sync-contract.md, "Where a resource is from").
/// </summary>
public sealed class ResourceSourceSyncTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    // The device's file as the app before schema script 005 had it.
    private const string WithoutTheColumn =
        "ALTER TABLE \"LearningResource\" DROP COLUMN \"SourceKind\"; "
        + "DELETE FROM \"_sync_catchup\" WHERE \"TableName\" = 'LearningResource'; PRAGMA user_version = 4;";

    [SimulationFact]
    public async Task An_older_app_edits_the_resource_without_losing_its_source_and_gets_it_when_it_is_updated()
    {
        var owner = Guid.NewGuid().ToString();
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"source-{Guid.NewGuid():N}");
        await server.SeedLearnerAsync(owner, 3);
        using var phone = server.Device("phone", owner, folder);
        using var older = server.Device("older", owner, folder);
        try
        {
            // A stored file and position first: the older app has synced before.
            await older.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction, "SELECT 1", default));
            await using (var file = new Microsoft.Data.Sqlite.SqliteConnection(
                $"Data Source={(await older.Databases.ForOwnerAsync(owner, default)).Path}"))
            {
                await file.OpenAsync();
                await using var command = file.CreateCommand();
                command.CommandText = WithoutTheColumn;
                await command.ExecuteNonQueryAsync();
            }
            await phone.SyncAsync();
            await older.SyncAsync();

            // The newer app makes one resource with a source, and says where an existing one is from.
            var made = (await phone.Library().CreateAsync(owner,
                new NativeResourceDraft("Film", null, null, MediaType: "Video", Language: "Korean", SourceKind: WordSources.Class), default)).ResourceId!;
            await phone.SyncAsync();
            await older.SyncAsync();
            Assert.Equal(["Film"], await older.QueryAsync("SELECT \"Title\" FROM \"LearningResource\" WHERE \"Id\" = @id",
                r => r.GetString(0), ("@id", made)));

            // The older app edits it, and makes one of its own.
            var own = Guid.NewGuid().ToString();
            await older.WriteAsync(async (connection, transaction) =>
            {
                var now = DateTime.UtcNow;
                await connection.ExecuteAsync(transaction,
                    "UPDATE \"LearningResource\" SET \"Title\" = 'Film 2', \"UpdatedAt\" = @now WHERE \"Id\" = @id", default,
                    ("@now", now), ("@id", made));
                await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearningResource", made,
                    [("Title", "Film 2"), ("MediaType", "Video"), ("UpdatedAt", now)], now, default);
                await DeviceOutbox.EnqueueResourceCreateAsync(connection, transaction, owner, own,
                    [("Title", "Old"), ("MediaType", "Podcast"), ("Language", "Korean")], null, null, now, default);
            });
            await older.SyncAsync();
            await phone.SyncAsync();
            var items = (await phone.Library().ListAsync(owner, default)).ToDictionary(item => item.Id);
            Assert.Equal(("Film 2", WordSources.Class), (items[made].Title, items[made].Source));
            Assert.Equal((null, WordSources.Audio), (items[own].SourceKind, items[own].Source));

            // Said while the older app still lacks the column, so its ordinary pull moves past it.
            var original = (await phone.Library().GetAsync(owner, own, default))!.OriginalContent!;
            Assert.Equal(ResourceMetadataUpdateResult.Success, await phone.Library().SaveContentAsync(owner, own, original,
                new ResourceContentUpdate("Old", null, null, original.MediaType, original.Language, null, null, null, WordSources.App), default));
            await phone.SyncAsync();
            await older.SyncAsync();
            Assert.Equal(0, await older.PendingAsync());

            older.Restart();
            await older.SyncAsync();
            var updated = (await older.Library().ListAsync(owner, default)).ToDictionary(item => item.Id);
            Assert.Equal((WordSources.Class, WordSources.App), (updated[made].SourceKind, updated[own].SourceKind));
            await using var db = server.Harness.NewContext();
            Assert.Equal(2, await db.LearningResources.CountAsync(row => row.UserProfileId == owner && row.SourceKind != null));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }
}
