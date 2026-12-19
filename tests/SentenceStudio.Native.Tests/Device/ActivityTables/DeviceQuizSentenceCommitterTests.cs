using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

/// <summary>
/// Quiz sentence mode on a device database: a sentence turn made by the real presenter on the EF
/// fixture, its rows copied into a device database with the turn's credit and receipt taken back
/// out, then committed there.
/// </summary>
public sealed class DeviceQuizSentenceCommitterTests
{
    [Fact]
    public async Task Commit_ScoresEachVerifiedSentenceOnce_QueuesItAndReplaysTheSameReceipt()
    {
        using var setup = await Setup.CreateAsync();
        var committer = setup.Committer();
        var stored = setup.Stored;
        Assert.Null(await committer.FindAsync(setup.User, stored.LaunchContextKey, stored.TurnId,
            stored.SentenceSubmissionId!, default));

        var receipt = await committer.CommitAsync(setup.User, stored.LaunchContextKey, stored.TurnId,
            stored.SentenceSubmissionId!, stored.SentenceResults, default);

        Assert.Equal(1, receipt.SuccessCount);
        Assert.Equal(setup.BaselineAttempts + 1, receipt.Progress!.TotalAttempts);
        await using var connection = await setup.OpenDeviceAsync();
        var queued = await connection.QueryAsync("SELECT \"Kind\", \"Data\" FROM \"_sync_outbox\"",
            r => (Kind: r.Str("Kind"), Data: r.Str("Data")), default);
        var attempt = Assert.Single(queued);
        Assert.Equal(SyncChangeKinds.VocabularyAttempt, attempt.Kind);
        Assert.True(await connection.ExistsAsync(
            "SELECT 1 FROM \"_sync_provisional\" WHERE \"TableName\" = 'VocabularyProgress' AND \"Id\" = @id",
            default, ("@id", receipt.Progress.Id)));

        var found = await committer.FindAsync(setup.User, stored.LaunchContextKey, stored.TurnId,
            stored.SentenceSubmissionId!, default);
        Assert.Equal(1, found!.SuccessCount);
        var again = await committer.CommitAsync(setup.User, stored.LaunchContextKey, stored.TurnId,
            stored.SentenceSubmissionId!, stored.SentenceResults, default);
        Assert.Equal(receipt.Progress.TotalAttempts, again.Progress!.TotalAttempts);
        Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"_sync_outbox\"", default));

        var changed = stored.SentenceResults.Select(g => g with { UsageCorrect = !g.UsageCorrect }).ToArray();
        await Assert.ThrowsAsync<InvalidOperationException>(() => committer.CommitAsync(
            setup.User, stored.LaunchContextKey, stored.TurnId, stored.SentenceSubmissionId!, changed, default));
    }

    [Fact]
    public async Task AnotherOwner_IsRefused_AndNothingIsWritten()
    {
        using var setup = await Setup.CreateAsync();
        var stored = setup.Stored;
        var other = Guid.NewGuid().ToString();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => setup.Committer().FindAsync(
            other, stored.LaunchContextKey, stored.TurnId, stored.SentenceSubmissionId!, default));
        setup.Fixture.Activate(other);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => setup.Committer().CommitAsync(
            setup.User, stored.LaunchContextKey, stored.TurnId, stored.SentenceSubmissionId!,
            stored.SentenceResults, default));
        await using var connection = await setup.OpenDeviceAsync();
        Assert.Equal(0, await connection.CountAsync("SELECT COUNT(*) FROM \"_sync_outbox\"", default));
        Assert.Equal(setup.BaselineAttempts, await connection.CountAsync(
            "SELECT \"TotalAttempts\" FROM \"VocabularyProgress\" LIMIT 1", default));
    }

    private sealed class Setup : IDisposable
    {
        private readonly ILoggerFactory _loggers = LoggerFactory.Create(_ => { });
        private readonly string _deviceRoot = Path.Combine(Path.GetTempPath(), "sentencestudio-device-sentence-tests",
            Guid.NewGuid().ToString("N"));

        private Setup(NativeSliceFixture fixture) => Fixture = fixture;

        public NativeSliceFixture Fixture { get; }
        public string User { get; } = Guid.NewGuid().ToString();
        public VocabQuizSavedState Stored { get; private set; } = null!;
        public int BaselineAttempts { get; private set; }
        public DeviceDatabases Databases { get; private set; } = null!;
        private string DevicePath => Path.Combine(_deviceRoot, Guid.Parse(User).ToString("N"), DeviceDatabases.FileName);

        public static async Task<Setup> CreateAsync()
        {
            var setup = new Setup(new NativeSliceFixture(sentenceGradingEnabled: true));
            var fixture = setup.Fixture;
            await fixture.SeedAsync(setup.User);
            using (var scope = fixture.Scope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                (await db.UserProfiles.SingleAsync(p => p.Id == setup.User)).TargetLanguage = "English";
                foreach (var word in await db.VocabularyWords.Where(w => w.Id.StartsWith("word-" + setup.User)).ToListAsync())
                    word.Language = "English";
                await db.SaveChangesAsync();
            }
            var itemId = await fixture.GenerateQuizPlanAsync(setup.User);
            var launch = await fixture.Dashboard.SelectAssignedQuizAsync(itemId);
            using var quiz = fixture.Quiz;
            await quiz.OpenAsync(launch!);
            var target = quiz.OpenSentenceShortcut().Sentence!.TargetLanguageTerm;
            Assert.Equal(NativePhase.Ready, (await quiz.SubmitSentenceAsync($"{target} goes home.")).Phase);
            var session = (await fixture.RowsAsync(setup.User, itemId)).Session!;
            await setup.CopyToDeviceAsync();
            // Take the EF-made credit back out so the device database holds the turn as it was before scoring.
            var stored = VocabQuizSavedState.Deserialize(session.StateJson);
            var unscored = stored with { SentenceCreditApplied = false };
            await using (var connection = await setup.OpenDeviceAsync())
            {
                await connection.ExecuteAsync("DELETE FROM \"ActivitySession\" WHERE \"ActivityType\" = @t", default,
                    ("@t", ActivitySessionTypes.NativeSentenceReceipt));
                await connection.ExecuteAsync("DELETE FROM \"VocabularyLearningContext\"", default);
                await connection.ExecuteAsync("UPDATE \"ActivitySession\" SET \"StateJson\" = @s WHERE \"Id\" = @id", default,
                    ("@s", unscored.Serialize()), ("@id", session.Id));
                setup.BaselineAttempts = (int)await connection.CountAsync(
                    "SELECT \"TotalAttempts\" FROM \"VocabularyProgress\" LIMIT 1", default);
            }
            setup.Stored = unscored;
            setup.Databases = new DeviceDatabases(setup._deviceRoot, setup._loggers);
            return setup;
        }

        public DeviceQuizSentenceCommitter Committer() => new(Databases,
            Fixture.Provider.GetRequiredService<IServiceScopeFactory>(),
            Fixture.Provider.GetRequiredService<IUserScopeProvider>(), Fixture.Preferences);

        public async Task<SqliteConnection> OpenDeviceAsync()
        {
            var connection = new SqliteConnection($"Data Source={DevicePath};Pooling=False");
            await connection.OpenAsync();
            return connection;
        }

        private async Task CopyToDeviceAsync()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DevicePath)!);
            using (var database = new DeviceDatabase(DevicePath, _loggers.CreateLogger<DeviceDatabase>()))
                await database.MigrateAsync(CancellationToken.None);
            await using var connection = await OpenDeviceAsync();
            await connection.ExecuteAsync($"ATTACH DATABASE '{Fixture.DatabasePath}' AS ef", default);
            var tables = await connection.QueryAsync(
                "SELECT name FROM main.sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_%' ESCAPE '\\' AND name NOT LIKE 'sqlite%'",
                r => r.GetString(0), default);
            foreach (var table in tables)
            {
                var device = await ColumnsAsync(connection, "main", table);
                var ef = await ColumnsAsync(connection, "ef", table);
                var shared = device.Intersect(ef, StringComparer.Ordinal).Select(c => $"\"{c}\"").ToList();
                if (shared.Count == 0)
                    continue;
                var list = string.Join(", ", shared);
                await connection.ExecuteAsync($"INSERT INTO main.\"{table}\" ({list}) SELECT {list} FROM ef.\"{table}\"", default);
            }
            await connection.ExecuteAsync("DETACH DATABASE ef", default);
        }

        private static Task<List<string>> ColumnsAsync(SqliteConnection connection, string schema, string table) =>
            connection.QueryAsync($"SELECT name FROM pragma_table_info('{table}', '{schema}')", r => r.GetString(0), default);

        public void Dispose()
        {
            Databases?.Dispose();
            SqliteConnection.ClearAllPools();
            Fixture.Dispose();
            _loggers.Dispose();
            if (Directory.Exists(_deviceRoot))
                Directory.Delete(_deviceRoot, recursive: true);
        }
    }
}
