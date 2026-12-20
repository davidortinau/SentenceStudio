using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Quiz;

/// <summary>
/// The plan quiz's one-answer path on the device database: a pending turn made by the real
/// presenter on the EF fixture, its rows copied into a device database, then committed there.
/// </summary>
public sealed class DeviceQuizAttemptCommitterTests
{
    [Fact]
    public async Task Commit_WritesProgressHistoryAndReceipt_AndQueuesOneAttempt()
    {
        using var setup = await PendingSetup.CreateAsync();
        var committer = setup.DeviceCommitter();
        var pending = setup.Pending;

        Assert.Null(await committer.FindAsync(setup.User, pending.LaunchContextKey, pending.TurnId,
            CancellationToken.None));
        var receipt = await committer.CommitAsync(setup.User, pending.LaunchContextKey, pending.TurnId,
            pending.PendingAttempt!, CancellationToken.None);

        Assert.Equal(pending.TurnId, receipt.TurnId);
        Assert.Equal(1, receipt.Progress.TotalAttempts);
        await using var connection = await setup.OpenDeviceAsync();
        var contextId = await connection.FirstOrDefaultAsync(
            "SELECT \"Id\" FROM \"VocabularyLearningContext\" WHERE \"VocabularyProgressId\" = @p",
            r => r.Str("Id"), CancellationToken.None, ("@p", receipt.Progress.Id));
        Assert.NotNull(contextId);

        var outbox = await connection.QueryAsync("SELECT \"Kind\", \"RowId\", \"Data\" FROM \"_sync_outbox\"",
            r => (Kind: r.Str("Kind"), RowId: r.Str("RowId"), Data: r.Str("Data")), CancellationToken.None);
        var queued = Assert.Single(outbox);
        Assert.Equal(SyncChangeKinds.VocabularyAttempt, queued.Kind);
        Assert.Equal(pending.PendingAttempt!.VocabularyWordId, queued.RowId);
        var attempt = JsonSerializer.Deserialize<SyncVocabularyAttempt>(queued.Data,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(contextId, attempt.ContextId);
        Assert.Equal(pending.PendingAttempt.WasCorrect, attempt.WasCorrect);

        // Progress and its stage change are calculated rows: provisional, not queued.
        Assert.True(await connection.ExistsAsync(
            "SELECT 1 FROM \"_sync_provisional\" WHERE \"TableName\" = 'VocabularyProgress' AND \"Id\" = @id",
            CancellationToken.None, ("@id", receipt.Progress.Id)));
        var stageChanges = await connection.QueryAsync(
            "SELECT \"Id\", \"FromStage\", \"ToStage\" FROM \"VocabularyStageChange\"",
            r => (Id: r.Str("Id"), From: r.Str("FromStage"), To: r.Str("ToStage")), CancellationToken.None);
        var change = Assert.Single(stageChanges);
        Assert.Equal(("New", "Learning"), (change.From, change.To));
        Assert.True(await connection.ExistsAsync(
            "SELECT 1 FROM \"_sync_provisional\" WHERE \"TableName\" = 'VocabularyStageChange' AND \"Id\" = @id",
            CancellationToken.None, ("@id", change.Id)));
        Assert.Equal(1, await connection.CountAsync(
            "SELECT COUNT(*) FROM \"ActivitySession\" WHERE \"ActivityType\" = @type",
            CancellationToken.None, ("@type", ActivitySessionTypes.NativeAttemptReceipt)));

        var found = await committer.FindAsync(setup.User, pending.LaunchContextKey, pending.TurnId,
            CancellationToken.None);
        Assert.NotNull(found);
        Assert.Equal(receipt.Progress.Id, found.Progress.Id);
    }

    [Fact]
    public async Task Replay_ReturnsTheSameReceipt_WithoutScoringAgain()
    {
        using var setup = await PendingSetup.CreateAsync();
        var committer = setup.DeviceCommitter();
        var pending = setup.Pending;
        var first = await committer.CommitAsync(setup.User, pending.LaunchContextKey, pending.TurnId,
            pending.PendingAttempt!, CancellationToken.None);
        var again = await committer.CommitAsync(setup.User, pending.LaunchContextKey, pending.TurnId,
            Clone(pending.PendingAttempt!), CancellationToken.None);

        Assert.Equal(first.Progress.Id, again.Progress.Id);
        Assert.Equal(first.Progress.TotalAttempts, again.Progress.TotalAttempts);
        await using var connection = await setup.OpenDeviceAsync();
        Assert.Equal(1, await connection.CountAsync("SELECT \"TotalAttempts\" FROM \"VocabularyProgress\" WHERE \"Id\" = @id",
            CancellationToken.None, ("@id", first.Progress.Id)));
        Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"VocabularyLearningContext\"",
            CancellationToken.None));
        Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"_sync_outbox\"", CancellationToken.None));
    }

    [Fact]
    public async Task ADifferentAttemptForTheSameTurn_IsRefused()
    {
        using var setup = await PendingSetup.CreateAsync();
        var committer = setup.DeviceCommitter();
        var pending = setup.Pending;
        await committer.CommitAsync(setup.User, pending.LaunchContextKey, pending.TurnId,
            pending.PendingAttempt!, CancellationToken.None);
        var other = Clone(pending.PendingAttempt!);
        other.UserInput = other.UserInput + " changed";

        await Assert.ThrowsAsync<InvalidOperationException>(() => committer.CommitAsync(
            setup.User, pending.LaunchContextKey, pending.TurnId, other, CancellationToken.None));
        await using var connection = await setup.OpenDeviceAsync();
        Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"VocabularyLearningContext\"",
            CancellationToken.None));
    }

    [Fact]
    public async Task AWordOfAnotherOwner_IsRefused_AndNothingIsWritten()
    {
        using var setup = await PendingSetup.CreateAsync();
        var pending = setup.Pending;
        await using (var connection = await setup.OpenDeviceAsync())
            Assert.Equal(1, await connection.ExecuteAsync(
                "UPDATE \"VocabularyWord\" SET \"UserProfileId\" = @other WHERE \"Id\" = @id",
                CancellationToken.None, ("@other", Guid.NewGuid().ToString()),
                ("@id", pending.PendingAttempt!.VocabularyWordId)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.DeviceCommitter().CommitAsync(
            setup.User, pending.LaunchContextKey, pending.TurnId, pending.PendingAttempt!, CancellationToken.None));
        await using var check = await setup.OpenDeviceAsync();
        Assert.Equal(0, await check.CountAsync("SELECT COUNT(*) FROM \"VocabularyProgress\"", CancellationToken.None));
        Assert.Equal(0, await check.CountAsync("SELECT COUNT(*) FROM \"_sync_outbox\"", CancellationToken.None));
    }

    [Fact]
    public async Task AnotherActiveOwner_IsRefused()
    {
        using var setup = await PendingSetup.CreateAsync();
        var pending = setup.Pending;
        setup.Fixture.Activate(Guid.NewGuid().ToString());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => setup.DeviceCommitter().CommitAsync(
            setup.User, pending.LaunchContextKey, pending.TurnId, pending.PendingAttempt!, CancellationToken.None));
    }

    [Fact]
    public async Task EfAndDeviceCommitters_ScoreTheSameAttemptAlike()
    {
        using var setup = await PendingSetup.CreateAsync();
        var pending = setup.Pending;
        var device = await setup.DeviceCommitter().CommitAsync(setup.User, pending.LaunchContextKey,
            pending.TurnId, pending.PendingAttempt!, CancellationToken.None);
        var ef = await setup.EfCommitter().CommitAsync(setup.User, pending.LaunchContextKey,
            pending.TurnId, pending.PendingAttempt!, CancellationToken.None);

        var (a, b) = (ef.Progress, device.Progress);
#pragma warning disable CS0618 // the obsolete counters are still scored and stored; parity covers them
        Assert.Equal(
            (a.MasteryScore, a.TotalAttempts, a.CorrectAttempts, a.CurrentStreak, a.ProductionInStreak,
                a.RecognitionAttempts, a.RecognitionCorrect, a.ProductionAttempts, a.ProductionCorrect,
                a.MultipleChoiceCorrect, a.TextEntryCorrect, a.CurrentPhase, a.ReviewInterval, a.EaseFactor,
                a.QuizRecognitionDemonstrations, a.QuizProductionDemonstrations, a.IsCompleted, a.VerificationState),
            (b.MasteryScore, b.TotalAttempts, b.CorrectAttempts, b.CurrentStreak, b.ProductionInStreak,
                b.RecognitionAttempts, b.RecognitionCorrect, b.ProductionAttempts, b.ProductionCorrect,
                b.MultipleChoiceCorrect, b.TextEntryCorrect, b.CurrentPhase, b.ReviewInterval, b.EaseFactor,
                b.QuizRecognitionDemonstrations, b.QuizProductionDemonstrations, b.IsCompleted, b.VerificationState));
#pragma warning restore CS0618
        Assert.Equal(a.NextReviewDate.HasValue, b.NextReviewDate.HasValue);

        // The progress row the device stored reads back as it scored it.
        await using var connection = await setup.OpenDeviceAsync();
        var stored = await DeviceQuizRowsProbe.ReadAsync(connection, device.Progress.Id);
        Assert.Equal((device.Progress.MasteryScore, device.Progress.TotalAttempts, device.Progress.EaseFactor),
            (stored.MasteryScore, stored.TotalAttempts, stored.EaseFactor));
    }

    [Fact]
    public async Task PlanRowAndPlanItemValidation_MatchTheEfBuild()
    {
        using var setup = await PendingSetup.CreateAsync();
        var queries = new DeviceQuizQueries(setup.Databases, NullLogger<DeviceQuizQueries>.Instance);
        using var scope = setup.Fixture.Scope();
        var efQueries = new EfNativeQuizQueries(scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
        var date = setup.Launch.PlanDate;

        Assert.Equal(
            await efQueries.FindActivePlanRowIdAsync(setup.User, date, setup.PlanItemId, CancellationToken.None),
            await queries.FindActivePlanRowIdAsync(setup.User, date, setup.PlanItemId, CancellationToken.None));
        Assert.Null(await queries.FindActivePlanRowIdAsync(setup.User, date.AddDays(1), setup.PlanItemId,
            CancellationToken.None));

        var words = setup.Launch.FocusVocabularyIds.IsDefaultOrEmpty
            ? [setup.Pending.PendingAttempt!.VocabularyWordId]
            : setup.Launch.FocusVocabularyIds.ToArray();
        var progress = new DeviceProgressService(setup.Databases,
            scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            scope.ServiceProvider.GetRequiredService<IUserScopeProvider>(),
            NullLogger<DeviceProgressService>.Instance);
        var efProgress = scope.ServiceProvider.GetRequiredService<IProgressService>();
        var resource = setup.Launch.ResourceIds.IsDefaultOrEmpty ? null : setup.Launch.ResourceIds[0];
        var skill = setup.Launch.SkillId;
        var expected = await efProgress.ValidatePlanItemAsync(setup.User, setup.PlanItemId, PlanActivityType.VocabularyReview,
                resource, skill, words);
        Assert.NotNull(expected);
        Assert.Equal(expected, await progress.ValidatePlanItemAsync(setup.User, setup.PlanItemId,
            PlanActivityType.VocabularyReview, resource, skill, words));
        Assert.Null(await progress.ValidatePlanItemAsync(setup.User, setup.PlanItemId,
            PlanActivityType.VocabularyReview, resource, skill, ["word-of-no-one"]));
        Assert.Null(await progress.ValidatePlanItemAsync(Guid.NewGuid().ToString(), setup.PlanItemId,
            PlanActivityType.VocabularyReview, resource, skill, words));
    }

    private static VocabularyAttempt Clone(VocabularyAttempt attempt) =>
        JsonSerializer.Deserialize<VocabularyAttempt>(JsonSerializer.Serialize(attempt))!;

    /// <summary>A plan quiz with an answered, unscored turn, and its rows in a device database.</summary>
    private sealed class PendingSetup : IDisposable
    {
        private readonly ILoggerFactory _loggers = LoggerFactory.Create(_ => { });
        // Beside the fixture's folder, which refuses files it did not make.
        private readonly string _deviceRoot = Path.Combine(Path.GetTempPath(), "sentencestudio-device-quiz-tests",
            Guid.NewGuid().ToString("N"));

        private PendingSetup(NativeSliceFixture fixture, string user) => (Fixture, User) = (fixture, user);

        public NativeSliceFixture Fixture { get; }
        public string User { get; }
        public string PlanItemId { get; private set; } = string.Empty;
        public NativeQuizLaunch Launch { get; private set; } = null!;
        public VocabQuizSavedState Pending { get; private set; } = null!;
        public DeviceDatabases Databases { get; private set; } = null!;
        private string DevicePath => Path.Combine(_deviceRoot, Guid.Parse(User).ToString("N"),
            DeviceDatabases.FileName);

        public static async Task<PendingSetup> CreateAsync()
        {
            var setup = new PendingSetup(new NativeSliceFixture(), Guid.NewGuid().ToString());
            await setup.Fixture.SeedAsync(setup.User);
            setup.PlanItemId = await setup.Fixture.GenerateQuizPlanAsync(setup.User);
            setup.Launch = (await setup.Fixture.Dashboard.SelectAssignedQuizAsync(setup.PlanItemId))!;
            var quiz = setup.Fixture.Quiz;
            var ready = await quiz.OpenAsync(setup.Launch);
            Assert.Equal(NativePhase.Ready, ready.Phase);
            var feedback = await quiz.AnswerAsync(ready.Mode == "Text"
                ? "definitely-not-the-word" : ready.Choices[0].Text);
            Assert.Equal(NativePhase.Feedback, feedback.Phase);
            if (feedback.RequiresCorrection)
                Assert.False((await quiz.SubmitCorrectionAsync(feedback.CorrectAnswerAfterGrading!))
                    .RequiresCorrection);
            var session = (await setup.Fixture.RowsAsync(setup.User, setup.PlanItemId)).Session!;
            setup.Pending = VocabQuizSavedState.Deserialize(session.StateJson);
            Assert.NotNull(setup.Pending.PendingAttempt);
            await setup.CopyToDeviceAsync();
            setup.Databases = new DeviceDatabases(setup._deviceRoot, setup._loggers);
            return setup;
        }

        public DeviceQuizAttemptCommitter DeviceCommitter() => new(
            Databases, Fixture.Provider.GetRequiredService<IServiceScopeFactory>(),
            Fixture.Provider.GetRequiredService<IUserScopeProvider>(), Fixture.Preferences,
            NullLogger<DeviceQuizAttemptCommitter>.Instance);

        public NativeQuizAttemptCommitterAdapter EfCommitter() => new(
            Fixture.Provider.GetRequiredService<IServiceScopeFactory>(),
            Fixture.Provider.GetRequiredService<IUserScopeProvider>(), Fixture.Preferences);

        public async Task<SqliteConnection> OpenDeviceAsync()
        {
            var connection = new SqliteConnection($"Data Source={DevicePath};Pooling=False");
            await connection.OpenAsync();
            return connection;
        }

        // A fresh device database, then every device table's columns copied from the EF file.
        private async Task CopyToDeviceAsync()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DevicePath)!);
            using (var database = new DeviceDatabase(DevicePath, _loggers.CreateLogger<DeviceDatabase>()))
                await database.MigrateAsync(CancellationToken.None);
            await using var connection = await OpenDeviceAsync();
            await connection.ExecuteAsync($"ATTACH DATABASE '{Fixture.DatabasePath}' AS ef", CancellationToken.None);
            var tables = await connection.QueryAsync(
                "SELECT name FROM main.sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_%' ESCAPE '\\' AND name NOT LIKE 'sqlite%'",
                r => r.GetString(0), CancellationToken.None);
            foreach (var table in tables)
            {
                var deviceColumns = await ColumnsAsync(connection, "main", table);
                var efColumns = await ColumnsAsync(connection, "ef", table);
                var shared = deviceColumns.Intersect(efColumns, StringComparer.Ordinal)
                    .Select(column => $"\"{column}\"").ToList();
                if (shared.Count == 0)
                    continue;
                var list = string.Join(", ", shared);
                await connection.ExecuteAsync(
                    $"INSERT INTO main.\"{table}\" ({list}) SELECT {list} FROM ef.\"{table}\"",
                    CancellationToken.None);
            }
            await connection.ExecuteAsync("DETACH DATABASE ef", CancellationToken.None);
        }

        private static Task<List<string>> ColumnsAsync(SqliteConnection connection, string schema, string table) =>
            connection.QueryAsync($"SELECT name FROM pragma_table_info('{table}', '{schema}')",
                r => r.GetString(0), CancellationToken.None);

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

    private static class DeviceQuizRowsProbe
    {
        public static async Task<VocabularyProgress> ReadAsync(SqliteConnection connection, string id) =>
            (await connection.FirstOrDefaultAsync(
                "SELECT * FROM \"VocabularyProgress\" WHERE \"Id\" = @id",
                r => new VocabularyProgress
                {
                    MasteryScore = r.Float("MasteryScore"),
                    TotalAttempts = r.Int("TotalAttempts"),
                    EaseFactor = r.Float("EaseFactor"),
                }, CancellationToken.None, ("@id", id)))!;
    }
}
