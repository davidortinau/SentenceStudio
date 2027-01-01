using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;

namespace SentenceStudio.Native.Tests.Device.Sync;

/// <summary>
/// The device side of the sync protocol on a real device database, with the server's answers
/// scripted: what a pull writes, what it leaves alone, and what a push removes from the outbox.
/// </summary>
public sealed class DeviceSyncClientTests : IAsyncLifetime
{
    private static readonly string Owner = Guid.NewGuid().ToString();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ss-device-sync-tests", Guid.NewGuid().ToString("N"));
    private DeviceDatabase _database = null!;
    private readonly ScriptedServer _server = new();

    public async Task InitializeAsync()
    {
        _database = new DeviceDatabase(Path.Combine(_directory, "device.sqlite"), NullLogger<DeviceDatabase>.Instance);
        await _database.MigrateAsync(CancellationToken.None);
    }

    public Task DisposeAsync()
    {
        _database.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_pull_writes_every_page_and_keeps_the_position()
    {
        _server.Pulls.Enqueue(Page(more: true, position: 5, cursor: "copy1:5:0:x",
            Setting("s1", "quiz.mode", "text")));
        _server.Pulls.Enqueue(Page(more: false, position: 5, cursor: null,
            Setting("s2", "quiz.audio", "on")));

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(2, result.Pulled);
        Assert.Equal(5, result.Position);
        Assert.Equal(["quiz.audio", "quiz.mode"], await ValuesAsync("SELECT \"Name\" FROM \"LearnerSetting\" ORDER BY \"Name\""));
        Assert.Equal(["5"], await ValuesAsync("SELECT \"Position\" FROM \"_sync_state\""));
        // The second request carried the first page's cursor.
        Assert.Equal("copy1:5:0:x", _server.PullRequests[1].Cursor);
    }

    [Fact]
    public async Task A_pulled_row_with_a_queued_change_here_is_left_alone()
    {
        await _database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """INSERT INTO "LearnerSetting" VALUES ('s1', @owner, 'ko', 'quiz.mode', 'old', @at)""",
            CancellationToken.None, ("@owner", Owner), ("@at", DateTime.UtcNow)), CancellationToken.None);
        _server.Pulls.Enqueue(Page(more: false, position: 9, cursor: null, Setting("s1", "quiz.mode", "server")));
        // The learner changes the setting while the pull is on its way: the server's copy predates it.
        _server.DuringPull = () => _database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """UPDATE "LearnerSetting" SET "Value" = 'mine' WHERE "Id" = 's1'""", CancellationToken.None);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "LearnerSetting", "s1",
                [("Value", "mine")], DateTime.UtcNow, CancellationToken.None);
        }, CancellationToken.None);

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(0, result.Pulled);
        Assert.Equal(["mine"], await ValuesAsync("SELECT \"Value\" FROM \"LearnerSetting\""));
        Assert.Equal(["1"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_outbox\""));
    }

    [Theory]
    [InlineData("A1B2C3D4-E5F6-4789-8ABC-DEF012345678")]
    [InlineData("{a1b2c3d4-e5f6-4789-8abc-def012345678}")]
    [InlineData("a1b2c3d4e5f647898abcdef012345678")]
    public async Task A_device_id_saved_in_another_form_is_sent_in_the_form_the_server_takes(string saved)
    {
        await _database.WriteAsync(async (connection, transaction) =>
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "LearnerSetting", "a",
                [("Value", "1")], DateTime.UtcNow, CancellationToken.None), CancellationToken.None);
        _server.Pulls.Enqueue(Page(more: false, position: 1, cursor: null));

        await Client(saved).SyncAsync(Owner, CancellationToken.None);

        Assert.Equal("a1b2c3d4-e5f6-4789-8abc-def012345678", Assert.Single(_server.PushRequests).DeviceId);
    }

    [Fact]
    public async Task A_resource_edited_while_its_last_edit_is_being_sent_sends_both_fields_even_when_that_one_is_refused()
    {
        Task EditAsync(string column, string value) => _database.WriteAsync((connection, transaction) =>
            Native.Device.Library.DeviceLibraryRows.UpdateResourceAsync(connection, transaction, Owner, "film", [(column, value)],
                DateTime.UtcNow, CancellationToken.None), CancellationToken.None);
        await _database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title")
            VALUES ('film', 0, @at, @at, @owner, 'Film')
            """, CancellationToken.None, ("@at", DateTime.UtcNow), ("@owner", Owner)), CancellationToken.None);
        await EditAsync("Title", "Film 2");
        _server.PushAnswer = _ =>
        {
            if (_server.PushRequests.Count > 1)
                return SyncPushStatus.Applied;
            EditAsync("Description", "New").GetAwaiter().GetResult();
            return SyncPushStatus.Refused;
        };
        _server.PushCurrent = _ => _server.PushRequests.Count > 1 ? null
            : new SyncPulledRow("LearningResource", "film", JsonSerializer.SerializeToElement(new { Id = "film", Title = "Film" }));
        _server.Pulls.Enqueue(Page(more: false, position: 1, cursor: null));

        await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(2, _server.PushRequests.Count);
        var last = Assert.Single(_server.PushRequests[^1].Changes).Data.GetProperty("fields");
        Assert.Equal(("Film 2", "New"), (last.GetProperty("Title").GetString(), last.GetProperty("Description").GetString()));
        Assert.Equal(["Film 2"], await ValuesAsync("SELECT \"Title\" FROM \"LearningResource\""));
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_outbox\""));
    }

    [Fact]
    public async Task A_push_removes_answered_changes_including_refused_ones()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "LearnerSetting", "a",
                [("Value", "1")], DateTime.UtcNow, CancellationToken.None);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "VocabularyWord", "b",
                [("TargetLanguageTerm", "x")], DateTime.UtcNow, CancellationToken.None);
        }, CancellationToken.None);
        _server.PushAnswer = change => change.Data.GetProperty("table").GetString() == "VocabularyWord"
            ? SyncPushStatus.Refused : SyncPushStatus.Applied;
        _server.Pulls.Enqueue(Page(more: false, position: 1, cursor: null));

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(1, result.Pushed);
        Assert.Equal(1, result.Refused);
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_outbox\""));
    }

    [Fact]
    public async Task A_refused_row_change_puts_the_servers_copy_in_place_of_the_devices()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """INSERT INTO "LearnerSetting" VALUES ('kept', @owner, 'ko', 'quiz.mode', 'mine', @at)""",
                CancellationToken.None, ("@owner", Owner), ("@at", DateTime.UtcNow));
            await connection.ExecuteAsync(transaction,
                """INSERT INTO "LearnerSetting" VALUES ('gone', @owner, 'ko', 'quiz.audio', 'mine', @at)""",
                CancellationToken.None, ("@owner", Owner), ("@at", DateTime.UtcNow));
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "LearnerSetting", "kept",
                [("Value", "mine")], DateTime.UtcNow, CancellationToken.None);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "LearnerSetting", "gone",
                [("Value", "mine")], DateTime.UtcNow, CancellationToken.None);
        }, CancellationToken.None);
        _server.PushAnswer = _ => SyncPushStatus.Refused;
        // The server has its own copy of one row and none of the other.
        _server.PushCurrent = change => change.Data.GetProperty("id").GetString() == "kept"
            ? Page(false, 0, null, Setting("kept", "quiz.mode", "server")).Rows[0]
            : new SyncPulledRow("LearnerSetting", "gone", null);
        // Nothing comes back in the pull: a refusal changes nothing on the server.
        _server.Pulls.Enqueue(Page(more: false, position: 1, cursor: null));

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(2, result.Refused);
        Assert.Equal(["kept|server"], await ValuesAsync("SELECT \"Id\" || '|' || \"Value\" FROM \"LearnerSetting\""));
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_outbox\""));
    }

    [Fact]
    public async Task The_servers_progress_supersedes_the_stage_changes_this_device_calculated_for_the_word()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyProgress", await FullRowAsync(connection, transaction,
                "VocabularyProgress", new() { ["Id"] = "p1", ["UserId"] = Owner, ["VocabularyWordId"] = "w1" })),
                CancellationToken.None);
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyStageChange", await FullRowAsync(connection, transaction,
                "VocabularyStageChange", new() { ["Id"] = "mine", ["UserProfileId"] = Owner, ["VocabularyWordId"] = "w1" })),
                CancellationToken.None);
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyStageChange", await FullRowAsync(connection, transaction,
                "VocabularyStageChange", new() { ["Id"] = "synced", ["UserProfileId"] = Owner, ["VocabularyWordId"] = "w1" })),
                CancellationToken.None);
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyLearningContext", await FullRowAsync(connection, transaction,
                "VocabularyLearningContext", new() { ["Id"] = "exposure", ["VocabularyProgressId"] = "p1" })),
                CancellationToken.None);
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyLearningContext", await FullRowAsync(connection, transaction,
                "VocabularyLearningContext", new() { ["Id"] = "answer", ["VocabularyProgressId"] = "p1" })),
                CancellationToken.None);
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "_sync_provisional" VALUES ('VocabularyStageChange', 'mine'),
                    ('VocabularyLearningContext', 'exposure')
                """, CancellationToken.None);
        }, CancellationToken.None);
        JsonObject server;
        await using (var connection = await _database.OpenAsync(CancellationToken.None))
            server = await FullRowAsync(connection, null, "VocabularyProgress",
                new() { ["Id"] = "p1", ["UserId"] = Owner, ["VocabularyWordId"] = "w1", ["MasteryScore"] = 0.5 });
        _server.Pulls.Enqueue(Page(more: false, position: 3, cursor: null, ("VocabularyProgress", "p1", server)));

        await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(["synced"], await ValuesAsync("SELECT \"Id\" FROM \"VocabularyStageChange\""));
        // The server does not record phrase-part exposures yet: the device keeps its own.
        Assert.Equal(["answer", "exposure"], await ValuesAsync("SELECT \"Id\" FROM \"VocabularyLearningContext\" ORDER BY \"Id\""));
        Assert.Equal(["VocabularyLearningContext"], await ValuesAsync("SELECT \"TableName\" FROM \"_sync_provisional\""));
    }

    [Fact]
    public async Task A_change_the_server_did_not_answer_stays_queued()
    {
        await _database.WriteAsync((connection, transaction) =>
            DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "LearnerSetting", "a",
                [("Value", "1")], DateTime.UtcNow, CancellationToken.None), CancellationToken.None);
        _server.PushAnswer = _ => null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => Client().SyncAsync(Owner, CancellationToken.None));

        Assert.Equal(["1"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_outbox\""));
    }

    [Fact]
    public async Task The_servers_progress_replaces_this_devices_provisional_row_and_history_follows_it()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyProgress", await FullRowAsync(connection, transaction,
                "VocabularyProgress", new() { ["Id"] = "local", ["UserId"] = Owner, ["VocabularyWordId"] = "w1" })),
                CancellationToken.None);
            await connection.ExecuteAsync(transaction,
                """INSERT INTO "_sync_provisional" VALUES ('VocabularyProgress', 'local')""", CancellationToken.None);
            await connection.ExecuteAsync(transaction, InsertSql("VocabularyLearningContext", await FullRowAsync(connection, transaction,
                "VocabularyLearningContext", new() { ["Id"] = "c1", ["VocabularyProgressId"] = "local" })),
                CancellationToken.None);
        }, CancellationToken.None);
        JsonObject server;
        await using (var connection = await _database.OpenAsync(CancellationToken.None))
            server = await FullRowAsync(connection, null, "VocabularyProgress",
                new() { ["Id"] = "server", ["UserId"] = Owner, ["VocabularyWordId"] = "w1", ["MasteryScore"] = 0.5 });
        _server.Pulls.Enqueue(Page(more: false, position: 3, cursor: null, ("VocabularyProgress", "server", server)));

        await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(["server"], await ValuesAsync("SELECT \"Id\" FROM \"VocabularyProgress\""));
        Assert.Equal(["server"], await ValuesAsync("SELECT \"VocabularyProgressId\" FROM \"VocabularyLearningContext\""));
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_provisional\""));
    }

    [Fact]
    public async Task A_deleted_row_is_removed_and_a_table_not_kept_here_is_ignored()
    {
        await _database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """INSERT INTO "LearnerSetting" VALUES ('s1', @owner, 'ko', 'n', 'v', @at)""",
            CancellationToken.None, ("@owner", Owner), ("@at", DateTime.UtcNow)), CancellationToken.None);
        using var unknown = JsonDocument.Parse("""{"Id":"z"}""");
        _server.Pulls.Enqueue(new SyncPullResponse(
            [new SyncPulledRow("LearnerSetting", "s1", null), new SyncPulledRow("NotATable", "z", unknown.RootElement.Clone()),
             new SyncPulledRow("_sync_outbox", "z", unknown.RootElement.Clone())], 4, null, false));

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(1, result.Pulled);
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"LearnerSetting\""));
    }

    [Fact]
    public async Task No_token_sends_nothing()
    {
        var client = new DeviceSyncClient(_database, new HttpClient(_server) { BaseAddress = new Uri("http://sync.invalid/") },
            _ => Task.FromResult<string?>(null), "device", NullLogger<DeviceSyncClient>.Instance);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.SyncAsync(Owner, CancellationToken.None));
        Assert.Empty(_server.PullRequests);
    }

    [Fact]
    public async Task A_refused_new_plan_gives_way_to_the_servers_plan_for_that_day()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            var mine = await FullRowAsync(connection, transaction, "DailyPlan", new()
            {
                ["Id"] = "dp:mine", ["UserProfileId"] = Owner, ["Date"] = "2026-12-19 00:00:00.0000000",
                ["Language"] = "korean", ["Strategy"] = "mine",
            });
            await connection.ExecuteAsync(transaction, InsertSql("DailyPlan", mine), CancellationToken.None);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, Owner, "DailyPlan", "dp:mine",
                [("Strategy", "mine")], DateTime.UtcNow, CancellationToken.None);
        }, CancellationToken.None);
        JsonObject? theirs = null;
        await _database.WriteAsync(async (connection, transaction) =>
        {
            theirs = await FullRowAsync(connection, transaction, "DailyPlan", new()
            {
                ["Id"] = "web-plan", ["UserProfileId"] = Owner, ["Date"] = "2026-12-19T00:00:00",
                ["Language"] = "korean", ["Strategy"] = "server",
            });
        }, CancellationToken.None);
        _server.PushAnswer = _ => SyncPushStatus.Refused;
        // Another client planned the day first, under its own ID.
        _server.PushCurrent = _ => Page(false, 0, null, ("DailyPlan", "web-plan", theirs!)).Rows[0];
        _server.Pulls.Enqueue(Page(more: false, position: 1, cursor: null));

        await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(["web-plan|server"], await ValuesAsync("SELECT \"Id\" || '|' || \"Strategy\" FROM \"DailyPlan\""));
    }

    [Fact]
    public async Task Deletes_and_plan_time_go_as_their_own_kinds_and_queued_time_holds_the_row()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, Owner, "StreamHistory", "clip",
                DateTime.UtcNow, CancellationToken.None);
            await DeviceOutbox.EnqueuePlanProgressAsync(connection, transaction, Owner,
                new SyncPlanProgress("dc:item", new DateTime(2026, 12, 19), "item", 3, false), DateTime.UtcNow,
                CancellationToken.None);
        }, CancellationToken.None);
        // While the pull is on its way the learner spends more time on the item: the pulled row
        // predates that time, so it is left alone until the time is sent.
        await _database.WriteAsync(async (connection, transaction) =>
        {
            var row = await FullRowAsync(connection, transaction, "DailyPlanCompletion", new()
            {
                ["Id"] = "dc:item", ["UserProfileId"] = Owner, ["PlanItemId"] = "item", ["MinutesSpent"] = 9,
            });
            _server.Pulls.Enqueue(Page(more: false, position: 2, cursor: null, ("DailyPlanCompletion", "dc:item", row)));
        }, CancellationToken.None);
        _server.DuringPull = () => _database.WriteAsync((connection, transaction) =>
            DeviceOutbox.EnqueuePlanProgressAsync(connection, transaction, Owner,
                new SyncPlanProgress("dc:item", new DateTime(2026, 12, 19), "item", 1, false), DateTime.UtcNow,
                CancellationToken.None), CancellationToken.None);

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(2, result.Pushed);
        Assert.Equal(0, result.Pulled);
        var sent = Assert.Single(_server.PushRequests).Changes;
        Assert.Equal([SyncChangeKinds.RowDelete, SyncChangeKinds.PlanProgress], sent.Select(change => change.Kind));
        Assert.Equal("clip", sent[0].Data.GetProperty("id").GetString());
        Assert.Equal(3, sent[1].Data.GetProperty("addMinutes").GetInt32());
        Assert.Equal("item", sent[1].Data.GetProperty("planItemId").GetString());
    }

    [Fact]
    public async Task A_refused_change_of_several_rows_puts_each_of_the_servers_copies_in_place()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "UserProfileId", "TargetLanguageTerm")
                VALUES ('new', '2026-12-18 12:00:00.0000000', '2026-12-18 12:00:00.0000000', @owner, '사과'),
                       ('kept', '2026-12-18 12:00:00.0000000', '2026-12-18 12:00:00.0000000', @owner, 'mine')
                """, CancellationToken.None, ("@owner", Owner));
            await connection.ExecuteAsync(transaction,
                """INSERT INTO "ResourceVocabularyMapping" VALUES ('rl:link', 'resource', 'new')""", CancellationToken.None);
            await DeviceOutbox.EnqueueVocabularyCreateAsync(connection, transaction, Owner, "new",
                [("TargetLanguageTerm", "사과")], ["resource"], DateTime.UtcNow, CancellationToken.None);
            await DeviceOutbox.EnqueueVocabularyUpdateAsync(connection, transaction, Owner, "kept",
                [("TargetLanguageTerm", "mine", "server")], DateTime.UtcNow, CancellationToken.None);
        }, CancellationToken.None);
        _server.PushAnswer = _ => SyncPushStatus.Refused;
        _server.PushRows = change => change.Kind == SyncChangeKinds.VocabularyCreate
            ? [new SyncPulledRow("VocabularyWord", "new", null), new SyncPulledRow("ResourceVocabularyMapping", "rl:link", null)]
            : [new SyncPulledRow("VocabularyWord", "kept", JsonDocument.Parse(
                $$"""{"Id":"kept","UserProfileId":"{{Owner}}","TargetLanguageTerm":"server","CreatedAt":"2026-12-18T12:00:00","UpdatedAt":"2026-12-18T12:00:00","LexicalUnitType":0}""").RootElement.Clone())];
        _server.Pulls.Enqueue(Page(more: false, position: 1, cursor: null));

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(2, result.Refused);
        Assert.Equal(["kept|server"], await ValuesAsync("SELECT \"Id\" || '|' || \"TargetLanguageTerm\" FROM \"VocabularyWord\""));
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"ResourceVocabularyMapping\""));
        var sent = Assert.Single(_server.PushRequests).Changes;
        Assert.Equal([SyncChangeKinds.VocabularyCreate, SyncChangeKinds.VocabularyUpdate], sent.Select(change => change.Kind));
        Assert.Equal(["resource"], sent[0].Data.GetProperty("resourceIds").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal("server", sent[1].Data.GetProperty("base").GetProperty("TargetLanguageTerm").GetString());
    }

    [Fact]
    public async Task A_device_that_pulled_before_copies_the_added_tables_and_keeps_its_position()
    {
        // A device that synced on schema 1 (position 40); schemas 2 and 4 added tables it had skipped, 5 a column.
        await _database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """INSERT INTO "_sync_state" ("OwnerId", "Position", "Cursor") VALUES (@owner, 40, NULL)""",
            CancellationToken.None, ("@owner", Owner)), CancellationToken.None);
        Assert.Equal(["19"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_catchup\""));
        var lookup = new JsonObject
        {
            ["Id"] = "l1", ["UserProfileId"] = Owner, ["Text"] = "사과", ["Translation"] = "apple",
            ["Language"] = "Korean", ["Direction"] = "ToNative", ["Activity"] = "Reading",
            ["FirstLookedUpAt"] = "2026-12-18T12:00:00+00:00", ["LastLookedUpAt"] = "2026-12-18T12:00:00+00:00",
        };
        _server.Pulls.Enqueue(Page(more: true, position: 0, cursor: "copy1:41:20:bA==", ("VocabularyLookup", "l1", lookup)));
        _server.Pulls.Enqueue(Page(more: false, position: 41, cursor: null,
            // A table that was not asked for is not taken from the catch-up copy.
            Setting("s1", "quiz.mode", "copy")));
        _server.Pulls.Enqueue(Page(more: false, position: 44, cursor: null, Setting("s2", "quiz.audio", "on")));

        var result = await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Equal(2, result.Pulled);
        Assert.Equal(3, _server.PullRequests.Count);
        var first = _server.PullRequests[0];
        Assert.Equal(0, first.Position);
        Assert.Null(first.Cursor);
        Assert.Equal(19, first.Tables!.Count);
        Assert.Contains("VocabularyLookup", first.Tables);
        Assert.Equal("copy1:41:20:bA==", _server.PullRequests[1].Cursor);
        Assert.Equal(first.Tables, _server.PullRequests[1].Tables);
        // The ordinary pull continues from the device's own position.
        Assert.Equal(40, _server.PullRequests[2].Position);
        Assert.Null(_server.PullRequests[2].Tables);
        Assert.Equal(["l1"], await ValuesAsync("SELECT \"Id\" FROM \"VocabularyLookup\""));
        Assert.Equal(["s2"], await ValuesAsync("SELECT \"Id\" FROM \"LearnerSetting\""));
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_catchup\""));
        Assert.Equal(["44"], await ValuesAsync("SELECT \"Position\" FROM \"_sync_state\""));

        // Done once: the next sync is an ordinary pull.
        _server.Pulls.Enqueue(Page(more: false, position: 44, cursor: null));
        await Client().SyncAsync(Owner, CancellationToken.None);
        Assert.Equal(44, _server.PullRequests[3].Position);
    }

    [Fact]
    public async Task A_catch_up_cut_short_resumes_from_its_cursor_after_the_push()
    {
        await _database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """INSERT INTO "_sync_state" ("OwnerId", "Position", "Cursor") VALUES (@owner, 40, NULL)""",
                CancellationToken.None, ("@owner", Owner));
            await connection.ExecuteAsync(transaction,
                """UPDATE "_sync_catchup" SET "Cursor" = 'copy1:41:20:bA=='""", CancellationToken.None);
            await connection.ExecuteAsync(transaction,
                """INSERT INTO "UserActivity" VALUES ('ua', 'Cloze', 'mine', 0, 0, @owner, @at, @at)""",
                CancellationToken.None, ("@owner", Owner), ("@at", DateTime.UtcNow));
            await DeviceOutbox.EnqueueHistoryAsync(connection, transaction, Owner, "UserActivity", "ua",
                [("Input", "mine")], DateTime.UtcNow, CancellationToken.None);
        }, CancellationToken.None);
        var serverCopy = new JsonObject
        {
            ["Id"] = "ua", ["Activity"] = "Cloze", ["Input"] = "server", ["Fluency"] = 0, ["Accuracy"] = 0,
            ["UserProfileId"] = Owner, ["CreatedAt"] = "2026-12-18T12:00:00+00:00", ["UpdatedAt"] = "2026-12-18T12:00:00+00:00",
        };
        _server.Pulls.Enqueue(Page(more: false, position: 41, cursor: null, ("UserActivity", "ua", serverCopy)));
        _server.Pulls.Enqueue(Page(more: false, position: 40, cursor: null));

        await Client().SyncAsync(Owner, CancellationToken.None);

        // The push went first (the scripted server answers it applied), then the catch-up resumed.
        Assert.Equal("copy1:41:20:bA==", _server.PullRequests[0].Cursor);
        Assert.Equal(["server"], await ValuesAsync("SELECT \"Input\" FROM \"UserActivity\""));
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_catchup\""));
    }

    [Fact]
    public async Task A_first_full_copy_clears_the_catch_up_list()
    {
        _server.Pulls.Enqueue(Page(more: false, position: 3, cursor: null, Setting("s1", "quiz.mode", "text")));

        await Client().SyncAsync(Owner, CancellationToken.None);

        Assert.Single(_server.PullRequests);
        Assert.Null(_server.PullRequests[0].Tables);
        Assert.Equal(["0"], await ValuesAsync("SELECT COUNT(*) FROM \"_sync_catchup\""));
    }

    private DeviceSyncClient Client(string deviceId = "device") => new(_database,
        new HttpClient(_server) { BaseAddress = new Uri("http://sync.invalid/") },
        _ => Task.FromResult<string?>("token"), deviceId, NullLogger<DeviceSyncClient>.Instance);

    private (string, string, JsonObject) Setting(string id, string name, string value) =>
        ("LearnerSetting", id, new JsonObject
        {
            ["Id"] = id, ["UserProfileId"] = Owner, ["Language"] = "ko", ["Name"] = name, ["Value"] = value,
            ["UpdatedAt"] = "2026-12-18T12:00:00.123456+00:00",
        });

    private static SyncPullResponse Page(bool more, long position, string? cursor,
        params (string Table, string Id, JsonObject Row)[] rows) =>
        new(rows.Select(row => new SyncPulledRow(row.Table, row.Id,
            JsonDocument.Parse(row.Row.ToJsonString()).RootElement.Clone())).ToList(), position, cursor, more);

    /// <summary>A row with every NOT NULL column filled, as the server's full rows are.</summary>
    private static async Task<JsonObject> FullRowAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string table, Dictionary<string, JsonNode?> values)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        var row = new JsonObject();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var name = reader.GetString(1);
            var type = reader.GetString(2);
            if (values.TryGetValue(name, out var given))
                row[name] = given?.DeepClone();
            else if (reader.GetInt32(3) == 1)
                row[name] = type == "TEXT" ? JsonValue.Create(name.EndsWith("At") ? "2026-12-18 12:00:00.0000000" : "x")
                    : JsonValue.Create(0);
        }
        return row;
    }

    private static string InsertSql(string table, JsonObject row) =>
        $"INSERT INTO \"{table}\" ("
        + string.Join(", ", row.Select(p => $"\"{p.Key}\""))
        + ") VALUES ("
        + string.Join(", ", row.Select(p => p.Value is null ? "NULL" : p.Value.GetValueKind() == JsonValueKind.String
            ? "'" + p.Value.GetValue<string>().Replace("'", "''") + "'" : p.Value.ToJsonString()))
        + ")";

    private async Task<List<string>> ValuesAsync(string sql)
    {
        await using var connection = await _database.OpenAsync(CancellationToken.None);
        return await connection.QueryAsync(sql, reader => Convert.ToString(reader.GetValue(0))!, CancellationToken.None);
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class ScriptedServer : HttpMessageHandler
    {
        public Queue<SyncPullResponse> Pulls { get; } = new();
        public List<SyncPullRequest> PullRequests { get; } = [];
        public List<SyncPushRequest> PushRequests { get; } = [];
        public Func<SyncPushedChange, string?> PushAnswer { get; set; } = _ => SyncPushStatus.Applied;
        public Func<Task>? DuringPull { get; set; }
        public Func<SyncPushedChange, SyncPulledRow?> PushCurrent { get; set; } = _ => null;
        public Func<SyncPushedChange, IReadOnlyList<SyncPulledRow>?> PushRows { get; set; } = _ => null;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            string json;
            if (request.RequestUri!.AbsolutePath.EndsWith("/pull"))
            {
                PullRequests.Add(JsonSerializer.Deserialize<SyncPullRequest>(body, Web)!);
                if (DuringPull is { } during)
                {
                    DuringPull = null;
                    await during();
                }
                json = JsonSerializer.Serialize(Pulls.Dequeue(), Web);
            }
            else
            {
                var push = JsonSerializer.Deserialize<SyncPushRequest>(body, Web)!;
                PushRequests.Add(push);
                var results = push.Changes
                    .Select(change => (change, status: PushAnswer(change)))
                    .Where(item => item.status is not null)
                    .Select(item => new SyncPushResult(item.change.ChangeId, item.status!, null, PushCurrent(item.change),
                        PushRows(item.change)))
                    .ToList();
                json = JsonSerializer.Serialize(new SyncPushResponse(results), Web);
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
