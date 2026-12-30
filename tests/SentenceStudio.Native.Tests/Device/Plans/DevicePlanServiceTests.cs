using SentenceStudio.Shared.Models;
using System.Text.Json;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests.Device.Plans;

/// <summary>
/// Today's plan on the device database end to end: read, create-if-absent, regenerate, progress
/// and completion, each write queued for sync in its own transaction, and two owners apart.
/// </summary>
public sealed class DevicePlanServiceTests : IDisposable
{
    private static readonly string A = "0d2f4b1e-0000-4000-8000-00000000000a";
    private static readonly string B = "0d2f4b1e-0000-4000-8000-00000000000b";
    private static readonly DateOnly TodayLocal = DateOnly.FromDateTime(DevicePlanHost.Today);

    private readonly DevicePlanHost _host = new();

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task The_lease_is_on_the_device_database_and_has_no_EF_context()
    {
        await _host.SeedOwnerAsync(A);
        using var lease = _host.Lease(A);

        Assert.IsType<DevicePlanService>(lease.Service);
        Assert.Null(lease.DataContext);
        Assert.Equal(TodayLocal, lease.LocalDate);
        Assert.Equal(DevicePlanHost.Today, lease.DayStartUtc);
    }

    [Fact]
    public async Task Create_if_absent_writes_the_plan_and_its_items_with_their_outbox_rows_once()
    {
        await _host.SeedOwnerAsync(A);
        _host.Activate(A);
        using (var lease = _host.Lease(A))
            Assert.Null(await lease.Service.GetTodayAsync());

        var created = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);

        Assert.True(created.Created);
        Assert.Equal(TodayLocal, created.Plan.GeneratedForDate);
        Assert.Contains(created.Plan.Items, item => item.ActivityType == "VocabularyReview");
        Assert.True(created.Plan.Items.Count >= 2);
        Assert.Equal(6, created.Plan.FocusVocabularyIds.Count);

        var database = await _host.DatabaseAsync(A);
        await using (var connection = await database.OpenAsync(CancellationToken.None))
        {
            Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None));
            Assert.Equal(created.Plan.Items.Count, await connection.CountAsync(
                "SELECT COUNT(*) FROM \"DailyPlanCompletion\" WHERE \"IsArchived\" = 0", CancellationToken.None));
            // Every new row is queued with all its fields, for this owner only.
            var outbox = await Outbox(connection);
            Assert.Equal(1 + created.Plan.Items.Count, outbox.Count);
            Assert.All(outbox, change => Assert.Equal(A, change.Owner));
            var plan = Assert.Single(outbox, change => change.Table == "DailyPlan");
            Assert.Equal("Korean", plan.Fields.GetProperty("Language").GetString());
            Assert.Equal(A, plan.Fields.GetProperty("UserProfileId").GetString());
            Assert.True(plan.Fields.TryGetProperty("FocusVocabularyFacts", out _));
            var item = outbox.First(change => change.Table == "DailyPlanCompletion");
            Assert.Equal(19, item.Fields.EnumerateObject().Count());
            Assert.False(item.Fields.GetProperty("IsCompleted").GetBoolean());
        }

        // A second call finds the plan and writes nothing.
        var again = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);
        Assert.False(again.Created);
        Assert.Equal(created.Plan.Items.Select(i => i.Id), again.Plan.Items.Select(i => i.Id));
        await using (var connection = await database.OpenAsync(CancellationToken.None))
            Assert.Equal(1 + created.Plan.Items.Count, (await Outbox(connection)).Count);

        using (var lease = _host.Lease(A))
        {
            var today = await lease.Service.GetTodayAsync();
            Assert.NotNull(today);
            Assert.Equal(created.Plan.Items.Select(i => i.Id), today!.Items.Select(i => i.Id));
            Assert.Equal(created.Plan.Narrative?.Story, today.Narrative?.Story);
        }
    }

    /// <summary>A step of a newer build, synced here, is not shown; the plan is still today's and its row stays.</summary>
    [Fact]
    public async Task A_step_of_an_unknown_type_is_left_out_and_its_row_is_kept()
    {
        await _host.SeedOwnerAsync(A);
        _host.Activate(A);
        var created = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);
        var database = await _host.DatabaseAsync(A);
        var newer = created.Plan.Items[0].Id;
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            "UPDATE \"DailyPlanCompletion\" SET \"ActivityType\" = 'MoonWalk' WHERE \"PlanItemId\" = @item",
            CancellationToken.None, ("@item", newer)), CancellationToken.None);

        var again = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);

        Assert.False(again.Created);
        Assert.Equal(created.Plan.Items.Skip(1).Select(i => i.Id), again.Plan.Items.Select(i => i.Id));
        Assert.Equal(again.Plan.Items.Count, again.Plan.TotalCount);
        await using var connection = await database.OpenAsync(CancellationToken.None);
        Assert.Equal(1, await connection.CountAsync(
            "SELECT COUNT(*) FROM \"DailyPlanCompletion\" WHERE \"ActivityType\" = 'MoonWalk' AND \"IsArchived\" = 0",
            CancellationToken.None));
    }

    /// <summary>
    /// A day of nothing but newer steps: reading it changes nothing; generating adds this build's
    /// steps beside them, and one that fails leaves the plan and its steps as they were.
    /// </summary>
    [Fact]
    public async Task A_day_of_only_unknown_steps_is_kept_whether_generating_works_or_not()
    {
        await _host.SeedOwnerAsync(A);
        _host.Activate(A);
        var created = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);
        var database = await _host.DatabaseAsync(A);
        Task<int> Sql(string sql) => database.WriteAsync((connection, transaction) =>
            connection.ExecuteAsync(transaction, sql, CancellationToken.None), CancellationToken.None);
        await Sql("UPDATE \"DailyPlanCompletion\" SET \"ActivityType\" = 'MoonWalk', \"Id\" = 'moon-' || \"Id\", \"PlanItemId\" = 'moon-' || \"PlanItemId\"");
        async Task<string> Stored()
        {
            await using var connection = await database.OpenAsync(CancellationToken.None);
            var rows = await connection.QueryAsync("SELECT \"Id\", \"IsArchived\" FROM \"DailyPlanCompletion\" ORDER BY \"Id\"",
                r => r.Str("Id") + r.Int("IsArchived"), CancellationToken.None);
            var plan = await connection.QueryAsync("SELECT \"Id\", \"NarrativeFacts\" FROM \"DailyPlan\"",
                r => r.Str("Id") + r.StrOrNull("NarrativeFacts"), CancellationToken.None);
            return string.Join('|', [.. rows, .. plan, (await Outbox(connection)).Count.ToString()]);
        }
        var before = await Stored();

        using (var lease = _host.Lease(A))
            Assert.Empty((await lease.Service.GetTodayAsync())!.Items);
        Assert.Equal(before, await Stored());

        // Fails half way: the plan row is already updated when the first step is written.
        await Sql("CREATE TRIGGER fail_step BEFORE INSERT ON \"DailyPlanCompletion\" BEGIN SELECT RAISE(ABORT, 'no room'); END");
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None));
        Assert.Equal(before, await Stored());

        await Sql("DROP TRIGGER fail_step");
        var again = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);
        Assert.True(again.Created);
        Assert.Equal(created.Plan.Items.Select(i => i.Id), again.Plan.Items.Select(i => i.Id));
        Assert.Contains("moon-", await Stored());
        await using var check = await database.OpenAsync(CancellationToken.None);
        Assert.Equal(created.Plan.Items.Count, await check.CountAsync(
            "SELECT COUNT(*) FROM \"DailyPlanCompletion\" WHERE \"ActivityType\" = 'MoonWalk' AND \"IsArchived\" = 0",
            CancellationToken.None));
    }

    [Fact]
    public async Task Create_if_absent_refuses_another_owner_than_the_active_one()
    {
        await _host.SeedOwnerAsync(A);
        await _host.SeedOwnerAsync(B);
        _host.Activate(B);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None));

        var database = await _host.DatabaseAsync(A);
        await using var connection = await database.OpenAsync(CancellationToken.None);
        Assert.Equal(0, await connection.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None));
    }

    [Fact]
    public async Task Create_if_absent_refuses_active_items_without_a_plan_and_writes_nothing()
    {
        await _host.SeedOwnerAsync(A);
        _host.Activate(A);
        var database = await _host.DatabaseAsync(A);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "DailyPlanCompletion" ("Id", "UserProfileId", "Date", "PlanItemId", "ActivityType",
                "IsCompleted", "MinutesSpent", "EstimatedMinutes", "Priority", "TitleKey", "DescriptionKey",
                "Rationale", "CreatedAt", "UpdatedAt", "IsArchived", "Language")
            VALUES ('orphan', @owner, @date, 'old-item', 'Reading', 0, 0, 5, 1, '', '', '', @date, @date, 0, 'Korean')
            """, CancellationToken.None, ("@owner", A), ("@date", DevicePlanHost.Today)), CancellationToken.None);

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None));

        await using var connection = await database.OpenAsync(CancellationToken.None);
        Assert.Equal(0, await connection.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None));
        Assert.Empty(await Outbox(connection));
    }

    [Fact]
    public async Task Regenerating_keeps_progress_and_archives_what_left_the_plan()
    {
        await _host.SeedOwnerAsync(A);
        using var lease = _host.Lease(A);
        var first = await lease.GenerateNativeTodayAsync(CancellationToken.None);
        var review = first.Items.Single(item => item.ActivityType == "VocabularyReview");
        var input = first.Items.First(item => item.ActivityType != "VocabularyReview");

        _host.NowUtc = _host.NowUtc.AddMinutes(1);
        using (var progress = _host.Lease(A))
        {
            Assert.True(await progress.Service.UpdateProgressAsync(TodayLocal, review.Id, 4));
            Assert.True(await progress.Service.UpdateProgressAsync(TodayLocal, review.Id, 2)); // never backwards
        }

        // The resource is gone: its items leave the plan; the review stays with its minutes.
        _host.Stores.Resources[A] = [];
        _host.NowUtc = _host.NowUtc.AddMinutes(30);
        using var later = _host.Lease(A);
        var second = await later.GenerateNativeTodayAsync(CancellationToken.None);

        var kept = Assert.Single(second.Items);
        Assert.Equal(review.Id, kept.Id);
        Assert.Equal(4, kept.MinutesSpent);

        var database = await _host.DatabaseAsync(A);
        await using var connection = await database.OpenAsync(CancellationToken.None);
        Assert.True(await connection.ExistsAsync(
            "SELECT 1 FROM \"DailyPlanCompletion\" WHERE \"PlanItemId\" = @item AND \"IsArchived\" = 1",
            CancellationToken.None, ("@item", input.Id)));
        Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None));

        var outbox = await Outbox(connection);
        // The archived item's change names only what changed.
        var archived = outbox.Where(change => change.Table == "DailyPlanCompletion" && change.Fields.TryGetProperty("IsArchived", out _)
            && change.Fields.EnumerateObject().Count() < 19).ToList();
        Assert.NotEmpty(archived);
        Assert.All(archived, change => Assert.Equal(
            ["IsArchived", "UpdatedAt"], change.Fields.EnumerateObject().Select(p => p.Name).Order().ToArray()));
        // Progress queued the minutes it added, not a total; the lower value the second time
        // changed nothing and queued nothing.
        var queued = Assert.Single(outbox, change => change.Kind == SyncChangeKinds.PlanProgress);
        Assert.Equal(4, queued.Data.GetProperty("addMinutes").GetInt32());
        Assert.False(queued.Data.GetProperty("completed").GetBoolean());
        Assert.Equal(review.Id, queued.Data.GetProperty("planItemId").GetString());
        // The plan and its items have the IDs every device makes for that day and item.
        var dateKey = PlanDayRules.ToDateKey(TodayLocal);
        Assert.Equal(SyncIds.DailyPlanCompletion(A, dateKey, review.Id), queued.Row);
        Assert.Contains(outbox, change => change.Table == "DailyPlan"
            && change.Row == SyncIds.DailyPlan(A, dateKey, PlanLanguageRules.Normalize("Korean")));
        // The plan row update carries the refreshed facts, not its identity.
        var planUpdate = outbox.Last(change => change.Table == "DailyPlan");
        Assert.False(planUpdate.Fields.TryGetProperty("UserProfileId", out _));
        Assert.True(planUpdate.Fields.TryGetProperty("GeneratedAtUtc", out _));
    }

    [Fact]
    public async Task Remaking_the_plan_keeps_todays_resource_and_the_step_done_on_it()
    {
        await _host.SeedOwnerAsync(A);
        using var lease = _host.Lease(A);
        var first = await lease.GenerateNativeTodayAsync(CancellationToken.None);
        var input = first.Items.First(item => item.ResourceId is not null);
        // The day's resource is now one used today, and there is a fresh one beside it.
        var used = _host.Stores.Resources[A].Single(resource => resource.Id == input.ResourceId);
        _host.Stores.Resources[A] = [used, new LearningResource
        {
            Id = "fresh", UserProfileId = A, Title = "Fresh", Language = used.Language, MediaType = used.MediaType, MediaUrl = used.MediaUrl,
            Transcript = used.Transcript, CreatedAt = used.CreatedAt, UpdatedAt = used.UpdatedAt,
        }];
        _host.NowUtc = _host.NowUtc.AddMinutes(1);
        using (var progress = _host.Lease(A))
            Assert.True(await progress.Service.UpdateProgressAsync(TodayLocal, input.Id, input.EstimatedMinutes));

        using var again = _host.Lease(A);
        var remade = await again.RemakeTodayAsync(CancellationToken.None);

        Assert.Equal(input.EstimatedMinutes, remade.Items.Single(item => item.Id == input.Id).MinutesSpent);
        Assert.DoesNotContain(remade.Items, item => item.ResourceId == "fresh");
    }

    [Fact]
    public async Task Mark_complete_is_idempotent_keeps_the_first_time_and_carries_the_plan_words()
    {
        await _host.SeedOwnerAsync(A);
        using var lease = _host.Lease(A);
        var plan = await lease.GenerateNativeTodayAsync(CancellationToken.None);
        var review = plan.Items.Single(item => item.ActivityType == "VocabularyReview");

        _host.NowUtc = _host.NowUtc.AddMinutes(1);
        using var first = _host.Lease(A);
        var done = await first.Service.MarkCompleteAsync(TodayLocal, review.Id, 7);
        _host.NowUtc = _host.NowUtc.AddMinutes(5);
        using var later = _host.Lease(A);
        var again = await later.Service.MarkCompleteAsync(TodayLocal, review.Id, 3);

        Assert.NotNull(done);
        Assert.True(again!.IsCompleted);
        Assert.Equal(7, again.MinutesSpent);
        Assert.Equal(done!.CompletedAtUtc, again.CompletedAtUtc);
        Assert.Equal(plan.FocusVocabularyIds, again.FocusVocabularyIds);
        Assert.Null(await later.Service.MarkCompleteAsync(TodayLocal, "no-such-item", 1));
        Assert.False(await later.Service.UpdateProgressAsync(TodayLocal, "no-such-item", 1));

        var today = await later.Service.GetTodayAsync();
        Assert.Equal(1, today!.CompletedCount);
        Assert.Equal(1, today.Streak.CurrentStreak);

        var snapshot = await later.Service.GetTodaySnapshotAsync();
        Assert.Equal(today.Items.Count, snapshot.Items.Count);
        Assert.NotNull(snapshot.PlanId);

        var database = await _host.DatabaseAsync(A);
        await using var connection = await database.OpenAsync(CancellationToken.None);
        // One completion queued, with the minutes it added; the second call changed nothing.
        var completion = Assert.Single(await Outbox(connection), change => change.Kind == SyncChangeKinds.PlanProgress);
        Assert.True(completion.Data.GetProperty("completed").GetBoolean());
        Assert.Equal(7, completion.Data.GetProperty("addMinutes").GetInt32());
    }

    [Fact]
    public async Task Two_owners_plans_stay_in_their_own_databases()
    {
        await _host.SeedOwnerAsync(A);
        await _host.SeedOwnerAsync(B, dueWords: 8);
        using (var lease = _host.Lease(A))
            await lease.GenerateNativeTodayAsync(CancellationToken.None);

        using (var lease = _host.Lease(B))
        {
            Assert.Null(await lease.Service.GetTodayAsync());
            var plan = await lease.GenerateNativeTodayAsync(CancellationToken.None);
            Assert.All(plan.FocusVocabularyIds, id => Assert.StartsWith("word-" + B[..8], id));
        }

        foreach (var owner in new[] { A, B })
        {
            var database = await _host.DatabaseAsync(owner);
            await using var connection = await database.OpenAsync(CancellationToken.None);
            Assert.Equal(0, await connection.CountAsync(
                "SELECT COUNT(*) FROM \"DailyPlanCompletion\" WHERE \"UserProfileId\" <> @owner",
                CancellationToken.None, ("@owner", owner)));
            Assert.Equal(0, await connection.CountAsync(
                "SELECT COUNT(*) FROM \"_sync_outbox\" WHERE \"OwnerId\" <> @owner",
                CancellationToken.None, ("@owner", owner)));
            Assert.Equal(1, await connection.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None));
        }
    }

    [Fact]
    public async Task A_plan_in_another_language_is_its_own()
    {
        await _host.SeedOwnerAsync(A);
        using (var lease = _host.Lease(A))
            await lease.GenerateNativeTodayAsync(CancellationToken.None);

        var database = await _host.DatabaseAsync(A);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            "UPDATE \"UserProfile\" SET \"TargetLanguage\" = 'german' WHERE \"Id\" = @owner",
            CancellationToken.None, ("@owner", A)), CancellationToken.None);

        using var german = _host.Lease(A);
        Assert.Null(await german.Service.GetTodayAsync());
    }

    private sealed record OutboxChange(string Owner, string Kind, string? Table, string? Row, JsonElement Data)
    {
        /// <summary>A row change's fields; an empty object for other kinds.</summary>
        public JsonElement Fields => Data.TryGetProperty("fields", out var fields) ? fields : Empty;
    }

    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement.Clone();

    [Fact]
    public async Task Reset_today_deletes_the_plan_archives_its_items_and_queues_both()
    {
        await _host.SeedOwnerAsync(A);
        _host.Activate(A);
        var created = await _host.Creation.CreateIfAbsentAsync(A, TodayLocal, CancellationToken.None);
        var database = await _host.DatabaseAsync(A);
        string planId;
        await using (var connection = await database.OpenAsync(CancellationToken.None))
            planId = (await connection.FirstOrDefaultAsync(null, "SELECT \"Id\" FROM \"DailyPlan\"",
                r => r.Str("Id"), CancellationToken.None))!;

        using (var lease = _host.Lease(A))
            await lease.Service.ResetTodayAsync();

        await using var after = await database.OpenAsync(CancellationToken.None);
        Assert.Equal(0, await after.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None));
        Assert.Equal(created.Plan.Items.Count, await after.CountAsync(
            "SELECT COUNT(*) FROM \"DailyPlanCompletion\" WHERE \"IsArchived\" = 1", CancellationToken.None));
        var outbox = await Outbox(after);
        Assert.Contains(outbox, change => change.Kind == SyncChangeKinds.RowDelete && change.Row == planId);
        Assert.All(outbox, change => Assert.Equal(A, change.Owner));
    }

    private static async Task<List<OutboxChange>> Outbox(Microsoft.Data.Sqlite.SqliteConnection connection) =>
        await connection.QueryAsync(
            "SELECT \"OwnerId\", \"Kind\", \"TableName\", \"RowId\", \"Data\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            reader => new OutboxChange(reader.Str("OwnerId"), reader.Str("Kind"), reader.StrOrNull("TableName"),
                reader.StrOrNull("RowId"), JsonDocument.Parse(reader.Str("Data")).RootElement.Clone()),
            CancellationToken.None);
}
