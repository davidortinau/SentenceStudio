using System.Security.Cryptography;
using System.Text.Json;
using CoreSync;
using CoreSync.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Legacy;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Data;

/// <summary>
/// Moving an existing MAUI install onto the device data layer (docs/maui-device-layer-plan.md):
/// a real old database (EF's model plus CoreSync's own provisioning), never written by the move,
/// backed up and verified, its unsynced changes uploaded first, and the learner's rows the server
/// never had listed rather than lost.
/// </summary>
public sealed class LegacyInstallMigrationTests : IDisposable
{
    private static readonly string Owner = Guid.NewGuid().ToString("D");
    private static readonly string Other = Guid.NewGuid().ToString("D");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "legacy-move-" + Guid.NewGuid().ToString("N"));

    public LegacyInstallMigrationTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        // Test scratch only: the folder this fixture created under the temp directory.
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Unsynced_changes_that_do_not_upload_keep_the_old_path_and_leave_the_file_alone()
    {
        var legacy = await CreateLegacyInstallAsync();
        await AddResourceAsync(legacy.Path, "pending-resource", Owner);
        var before = Hash(legacy.Path);
        using var databases = new DeviceDatabases(Path.Combine(_root, "device"), NullLoggerFactory.Instance);
        var pulled = false;

        var result = await new LegacyInstallMigration(databases, NullLogger<LegacyInstallMigration>.Instance).RunAsync(
            legacy.Path, Owner,
            _ => Task.CompletedTask,
            (_, _) => { pulled = true; return Task.CompletedTask; },
            CancellationToken.None);

        Assert.Equal(LegacyMigrationState.PendingChangesRemain, result.State);
        Assert.True(result.PendingAfter > 0);
        Assert.False(pulled);
        Assert.Equal(before, Hash(legacy.Path));
        Assert.False(File.Exists(MarkerPath()));
    }

    [Fact]
    public async Task An_install_moves_after_its_changes_upload_and_lists_rows_the_server_never_had()
    {
        // "left-out" stands for a row the owner-checked server left out of an upload it accepted
        // (NativeOwnerSyncProvider: rows it cannot place for the owner): uploaded, never stored.
        var legacy = await CreateLegacyInstallAsync(untrackedOwnerRow: "left-out", otherOwnerRow: "other-learner");
        await AddResourceAsync(legacy.Path, "pending-resource", Owner);
        using var databases = new DeviceDatabases(Path.Combine(_root, "device"), NullLoggerFactory.Instance);
        string? hashAtPull = null;
        var migration = new LegacyInstallMigration(databases, NullLogger<LegacyInstallMigration>.Instance);

        var result = await migration.RunAsync(
            legacy.Path, Owner,
            _ => new SyncAgent(legacy.Provider, legacy.Server.Provider).SynchronizeAsync(
                remoteConflictResolutionFunc: Rule, localConflictResolutionFunc: Rule),
            async (owner, ct) =>
            {
                hashAtPull = Hash(legacy.Path);
                // What the owner-checked server holds for this learner after the upload: the
                // profile (made at sign-up on the server), the synced resource and the pending one.
                var device = await databases.ForOwnerAsync(owner, ct);
                await device.WriteAsync(async (connection, transaction) =>
                {
                    await using (var profile = connection.CreateCommand())
                    {
                        profile.Transaction = transaction;
                        profile.CommandText = """
                            INSERT INTO "UserProfile" ("Id", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt")
                            VALUES ($owner, 'English', 'Korean', 20, '2026-12-19T00:00:00.0000000Z')
                            """;
                        profile.Parameters.AddWithValue("$owner", owner);
                        await profile.ExecuteNonQueryAsync(ct);
                    }
                    foreach (var id in (await ServerResourceIdsAsync(legacy.Server))
                                 .Where(id => id is not "left-out" and not "other-learner"))
                    {
                        await using var insert = connection.CreateCommand();
                        insert.Transaction = transaction;
                        insert.CommandText = """
                            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId")
                            VALUES ($id, 0, '2026-12-19T00:00:00.0000000Z', '2026-12-19T00:00:00.0000000Z', $owner)
                            """;
                        insert.Parameters.AddWithValue("$id", id);
                        insert.Parameters.AddWithValue("$owner", owner);
                        await insert.ExecuteNonQueryAsync(ct);
                    }
                }, ct);
            },
            CancellationToken.None);

        Assert.Equal(LegacyMigrationState.Migrated, result.State);
        Assert.Equal(1, result.PendingBefore);
        Assert.Equal(0, result.PendingAfter);
        Assert.Equal(1, result.LocalOnlyRows);
        Assert.Equal(hashAtPull, Hash(legacy.Path));

        var backup = Path.Combine(result.BackupFolder!, LegacyInstallMigration.BackupFileName);
        Assert.Equal(await CountAsync(legacy.Path, "LearningResource"), await CountAsync(backup, "LearningResource"));
        using (var report = JsonDocument.Parse(await File.ReadAllTextAsync(
                   Path.Combine(result.BackupFolder!, LegacyInstallMigration.ReportFileName))))
        {
            var row = Assert.Single(report.RootElement.EnumerateArray());
            Assert.Equal("LearningResource", row.GetProperty("table").GetString());
            Assert.Equal("left-out", row.GetProperty("id").GetString());
        }
        Assert.True(File.Exists(MarkerPath()));

        var again = await migration.RunAsync(legacy.Path, Owner,
            _ => throw new InvalidOperationException("no upload after the move"),
            (_, _) => throw new InvalidOperationException("no second pull"),
            CancellationToken.None);
        Assert.Equal(LegacyMigrationState.AlreadyMigrated, again.State);
    }

    [Fact]
    public async Task A_fresh_install_has_nothing_to_move_and_no_owner_moves_nothing()
    {
        using var databases = new DeviceDatabases(Path.Combine(_root, "device"), NullLoggerFactory.Instance);
        var migration = new LegacyInstallMigration(databases, NullLogger<LegacyInstallMigration>.Instance);

        var fresh = await migration.RunAsync(Path.Combine(_root, "absent.db3"), Owner,
            _ => Task.CompletedTask, (_, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(LegacyMigrationState.NoLegacyInstall, fresh.State);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => migration.RunAsync(
            Path.Combine(_root, "absent.db3"), "", _ => Task.CompletedTask, (_, _) => Task.CompletedTask,
            CancellationToken.None));
    }

    [Fact]
    public async Task A_backup_never_replaces_an_earlier_one()
    {
        var legacy = await CreateLegacyInstallAsync();
        var target = Path.Combine(_root, "copy", "sstudio.db3");
        await LegacyCoreSyncInstall.BackupAsync(legacy.Path, target, CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() =>
            LegacyCoreSyncInstall.BackupAsync(legacy.Path, target, CancellationToken.None));
    }

    private string MarkerPath() =>
        Path.Combine(_root, "device", Guid.Parse(Owner).ToString("N"), LegacyInstallMigration.MarkerFileName);

    private async Task<Legacy> CreateLegacyInstallAsync(string? untrackedOwnerRow = null, string? otherOwnerRow = null)
    {
        var path = Path.Combine(_root, "sstudio.db3");
        var connectionString = $"Data Source={path};Pooling=False";
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connectionString).Options;
        await using (var db = new ApplicationDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.UserProfiles.Add(new UserProfile { Id = Owner, Name = "Owner" });
            if (untrackedOwnerRow is not null)
                db.LearningResources.Add(new LearningResource { Id = untrackedOwnerRow, UserProfileId = Owner, Title = "Before sync" });
            if (otherOwnerRow is not null)
                db.LearningResources.Add(new LearningResource { Id = otherOwnerRow, UserProfileId = Other, Title = "Someone else's" });
            await db.SaveChangesAsync();
        }

        var provider = new SqliteSyncProvider(
            new SqliteSyncConfigurationBuilder(connectionString).ConfigureSyncTables().Build(), ProviderMode.Local);
        await provider.ApplyProvisionAsync();

        var server = await CreateServerAsync();
        await AddResourceAsync(path, "synced-resource", Owner);
        await new SyncAgent(provider, server.Provider).SynchronizeAsync(
            remoteConflictResolutionFunc: Rule, localConflictResolutionFunc: Rule);
        return new Legacy(path, provider, server);
    }

    private static async Task<Server> CreateServerAsync()
    {
        var connectionString = $"Data Source=LegacyServer{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        var keepAlive = new SqliteConnection(connectionString);
        await keepAlive.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(keepAlive).Options;
        await using (var db = new ApplicationDbContext(options))
            await db.Database.EnsureCreatedAsync();
        var provider = new SqliteSyncProvider(
            new SqliteSyncConfigurationBuilder(connectionString).ConfigureSyncTables().Build(), ProviderMode.Remote);
        await provider.ApplyProvisionAsync();
        return new Server(keepAlive, options, provider);
    }

    private static async Task AddResourceAsync(string path, string id, string owner)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options;
        await using var db = new ApplicationDbContext(options);
        db.LearningResources.Add(new LearningResource { Id = id, UserProfileId = owner, Title = id });
        await db.SaveChangesAsync();
    }

    private static async Task<List<string>> ServerResourceIdsAsync(Server server)
    {
        await using var db = new ApplicationDbContext(server.Options);
        return await db.LearningResources.Select(row => row.Id).ToListAsync();
    }

    private static async Task<long> CountAsync(string path, string table)
    {
        await using var connection = LegacyCoreSyncInstall.OpenReadOnly(path);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""SELECT COUNT(*) FROM "{table}" """;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static ConflictResolution Rule(SyncItem item) =>
        item.ChangeType == ChangeType.Insert ? ConflictResolution.Skip : ConflictResolution.ForceWrite;

    private sealed record Server(
        SqliteConnection KeepAlive, DbContextOptions<ApplicationDbContext> Options, ISyncProvider Provider);

    private sealed record Legacy(string Path, ISyncProvider Provider, Server Server);
}
