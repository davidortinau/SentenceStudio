using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests.Device;

/// <summary>
/// Real device databases in a temp folder, one file per owner, made by the device layer itself
/// (so they carry every schema script), with a signed-in learner that a test can switch. Seeds
/// rows with plain SQL and reads back what a device write left: its rows, its queued changes and
/// its provisional (calculated) rows. For the phase 2 batches' store tests
/// (docs/nativeaot-phase2-plan.md).
/// </summary>
internal sealed class DeviceTestDatabase : IDisposable
{
    public const string OwnerA = "11111111-1111-4111-8111-111111111111";
    public const string OwnerB = "22222222-2222-4222-8222-222222222222";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "sentencestudio-device-tests", Guid.NewGuid().ToString("N"));

    public DeviceTestDatabase(string? signedIn = OwnerA)
    {
        Directory.CreateDirectory(_root);
        Databases = new DeviceDatabases(_root, NullLoggerFactory.Instance);
        Scope = new SignedInLearner { Owner = signedIn };
    }

    public DeviceDatabases Databases { get; }

    /// <summary>The signed-in learner the device stores read; null signs out.</summary>
    public SignedInLearner Scope { get; }

    public sealed record Queued(string Kind, string? Table, string? Row, string Data);

    /// <summary>Runs SQL against the owner's file (created and migrated first).</summary>
    public async Task ExecAsync(string owner, string sql, params (string Name, object? Value)[] args)
    {
        var database = await Databases.ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) =>
            connection.ExecuteAsync(transaction, sql, default, args), default);
    }

    public async Task<List<T>> QueryAsync<T>(string owner, string sql, Func<SqliteDataReader, T> map,
        params (string Name, object? Value)[] args)
    {
        var database = await Databases.ForOwnerAsync(owner, default);
        await using var connection = await database.OpenAsync(default);
        return await connection.QueryAsync(sql, map, default, args);
    }

    /// <summary>The owner's queued changes, oldest first.</summary>
    public Task<List<Queued>> OutboxAsync(string owner) =>
        QueryAsync(owner,
            "SELECT \"Kind\", \"TableName\", \"RowId\", \"Data\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            r => new Queued(r.Str("Kind"), r.StrOrNull("TableName"), r.StrOrNull("RowId"), r.Str("Data")));

    /// <summary>IDs of the owner's rows of <paramref name="table"/> the device calculated for itself.</summary>
    public Task<List<string>> ProvisionalAsync(string owner, string table) =>
        QueryAsync(owner, "SELECT \"Id\" FROM \"_sync_provisional\" WHERE \"TableName\" = @table ORDER BY \"Id\"",
            r => r.Str("Id"), ("@table", table));

    /// <summary>A learner profile and, optionally, words of theirs (each linked to one resource).</summary>
    public async Task SeedLearnerAsync(string owner, string learningMode = "LearnerLed", params string[] words)
    {
        var now = DateTime.UtcNow;
        await ExecAsync(owner,
            """
            INSERT INTO "UserProfile" ("Id", "Name", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes",
                "CreatedAt", "LearningMode")
            VALUES (@owner, 'Learner', 'English', 'Korean', 20, @now, @mode)
            """, ("@owner", owner), ("@now", now), ("@mode", learningMode));
        if (words.Length == 0)
            return;
        var resource = "resource-" + owner[..8];
        await ExecAsync(owner,
            """
            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language")
            VALUES (@id, 0, @now, @now, @owner, 'Words', 'Korean')
            """, ("@id", resource), ("@now", now), ("@owner", owner));
        foreach (var word in words)
        {
            await ExecAsync(owner,
                """
                INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm",
                    "Language", "UserProfileId")
                VALUES (@id, @now, @now, @id, @id, 'Korean', @owner)
                """, ("@id", word), ("@now", now), ("@owner", owner));
            await ExecAsync(owner,
                """INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId") VALUES (@id, @resource, @word)""",
                ("@id", resource + ":" + word), ("@resource", resource), ("@word", word));
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    public sealed class SignedInLearner : IUserScopeProvider
    {
        public string? Owner { get; set; }

        public string UserProfileId => Owner ?? throw new UnauthorizedAccessException("No signed-in learner.");

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = Owner ?? string.Empty;
            return Owner is not null;
        }
    }
}
