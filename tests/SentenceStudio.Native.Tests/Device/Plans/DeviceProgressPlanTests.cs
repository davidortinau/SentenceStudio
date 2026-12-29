using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Tests.Device.Plans;

/// <summary>
/// The plan members of the device <see cref="IProgressService"/> the shared pages call, on real
/// per-owner device databases: one plan a day, read back as the pages take it, cleared for a
/// regeneration without losing logged time, the activity log, and two owners apart.
/// </summary>
public sealed class DeviceProgressPlanTests : IDisposable
{
    private static readonly string A = "0d2f4b1e-0000-4000-8000-00000000000a";
    private static readonly string B = "0d2f4b1e-0000-4000-8000-00000000000b";

    private readonly DevicePlanHost _host = new();

    public void Dispose() => _host.Dispose();

    private DeviceProgressService Progress() => new(
        _host.Provider.GetRequiredService<DeviceDatabases>(),
        _host.Provider.GetRequiredService<IServiceScopeFactory>(),
        _host.ActiveOwner,
        NullLogger<DeviceProgressService>.Instance);

    private async Task SeedAsync(string owner)
    {
        await _host.SeedOwnerAsync(owner);
        var database = await _host.DatabaseAsync(owner);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language")
            VALUES (@id, 0, @at, @at, @owner, 'Episode on the device', 'Korean')
            """, CancellationToken.None, ("@id", "res-" + owner[..8]), ("@at", DevicePlanHost.Today), ("@owner", owner)),
            CancellationToken.None);
    }

    private async Task<T> ReadAsync<T>(string owner, Func<Microsoft.Data.Sqlite.SqliteConnection, Task<T>> read)
    {
        var database = await _host.DatabaseAsync(owner);
        await using var connection = await database.OpenAsync(CancellationToken.None);
        return await read(connection);
    }

    private Task<List<(string Kind, string? Table, string? Row)>> OutboxAsync(string owner) =>
        ReadAsync(owner, c => c.QueryAsync(
            "SELECT \"Kind\", \"TableName\", \"RowId\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            r => (r.Str("Kind"), r.StrOrNull("TableName"), r.StrOrNull("RowId")), CancellationToken.None));

    [Fact]
    public async Task Todays_plan_is_made_once_and_read_back_as_the_pages_take_it()
    {
        await SeedAsync(A);
        _host.Activate(A);
        var progress = Progress();
        Assert.Null(await progress.GetCachedPlanAsync());

        var plan = await progress.GenerateTodaysPlanAsync();

        Assert.Equal(DevicePlanHost.Today, plan.GeneratedForDate);
        Assert.True(plan.Items.Count >= 2);
        Assert.All(plan.Items, item =>
        {
            Assert.StartsWith("plan_item_", item.TitleKey, StringComparison.Ordinal);
            Assert.False(string.IsNullOrEmpty(item.Route));
        });
        var withResource = Assert.Single(plan.Items, item => item.ResourceId is not null);
        Assert.Equal("Episode on the device", withResource.ResourceTitle);
        Assert.Equal(plan.Items.Count, plan.TotalCount);
        Assert.Equal(6, plan.FocusVocabularyIds!.Count);

        var queued = (await OutboxAsync(A)).Count;
        var again = await progress.GenerateTodaysPlanAsync();
        var cached = await progress.GetCachedPlanAsync();
        Assert.Equal(plan.Items.Select(i => i.Id), again.Items.Select(i => i.Id));
        Assert.Equal(plan.Items.Select(i => i.Id), cached!.Items.Select(i => i.Id));
        Assert.Equal(queued, (await OutboxAsync(A)).Count);
        Assert.Equal(1L, await ReadAsync(A, c => c.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None)));
    }

    [Fact]
    public async Task A_clear_deletes_the_plan_archives_its_items_and_a_regeneration_keeps_the_logged_time()
    {
        await SeedAsync(A);
        _host.Activate(A);
        var progress = Progress();
        var plan = await progress.GenerateTodaysPlanAsync();
        var first = plan.Items[0];
        await progress.UpdatePlanItemProgressAsync(first.Id, 1);
        var planId = await ReadAsync(A, c => c.FirstOrDefaultAsync(null,
            "SELECT \"Id\" FROM \"DailyPlan\"", r => r.Str("Id"), CancellationToken.None));

        await progress.ClearCachedPlanAsync();

        Assert.Null(await progress.GetCachedPlanAsync());
        Assert.Equal(0L, await ReadAsync(A, c => c.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None)));
        Assert.Equal(0L, await ReadAsync(A, c => c.CountAsync(
            "SELECT COUNT(*) FROM \"DailyPlanCompletion\" WHERE \"IsArchived\" = 0", CancellationToken.None)));
        var outbox = await OutboxAsync(A);
        Assert.Contains((SyncChangeKinds.RowDelete, "DailyPlan", planId), outbox);

        // The archived rows are still history: the activity log has the minute.
        var log = await progress.GetActivityLogAsync(DevicePlanHost.Today.AddDays(-6), DevicePlanHost.Today);
        Assert.Equal(1, log.Sum(week => week.TotalMinutes));

        var regenerated = await progress.GenerateTodaysPlanAsync();
        Assert.Equal(planId, await ReadAsync(A, c => c.FirstOrDefaultAsync(null,
            "SELECT \"Id\" FROM \"DailyPlan\"", r => r.Str("Id"), CancellationToken.None)));
        Assert.Equal(1, Assert.Single(regenerated.Items, i => i.Id == first.Id).MinutesSpent);
    }

    [Fact]
    public async Task A_plan_made_again_keeps_its_row_and_what_is_done()
    {
        await SeedAsync(A);
        _host.Activate(A);
        var progress = Progress();
        var plan = await progress.GenerateTodaysPlanAsync();
        await progress.UpdatePlanItemProgressAsync(plan.Items[0].Id, plan.Items[0].EstimatedMinutes);

        var again = await progress.RemakeTodaysPlanAsync();

        var done = Assert.Single(again.Items, item => item.Id == plan.Items[0].Id);
        Assert.True(done.IsCompleted);
        Assert.Equal(plan.Items[0].EstimatedMinutes, done.MinutesSpent);
        Assert.Equal(1L, await ReadAsync(A, c => c.CountAsync("SELECT COUNT(*) FROM \"DailyPlan\"", CancellationToken.None)));
        _host.Activate(null!);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => progress.RemakeTodaysPlanAsync());
    }

    [Fact]
    public async Task The_activity_log_groups_the_days_items_with_their_titles_and_honours_the_filter()
    {
        await SeedAsync(A);
        _host.Activate(A);
        var progress = Progress();
        var plan = await progress.GenerateTodaysPlanAsync();
        foreach (var item in plan.Items)
            await progress.UpdatePlanItemProgressAsync(item.Id, 2);

        var weeks = await progress.GetActivityLogAsync(DevicePlanHost.Today.AddDays(-13), DevicePlanHost.Today);

        Assert.Equal(2 * plan.Items.Count, weeks.Sum(w => w.TotalMinutes));
        var day = Assert.Single(weeks.SelectMany(w => w.Days), d => d.Plans.Count > 0);
        Assert.Equal(DevicePlanHost.Today.Date, day.Date.Date);
        var entries = Assert.Single(day.Plans).Items;
        Assert.Equal(plan.Items.Count, entries.Count);
        Assert.Contains(entries, e => e.ResourceTitle == "Episode on the device");

        var input = await progress.GetActivityLogAsync(DevicePlanHost.Today.AddDays(-6), DevicePlanHost.Today,
            ActivityCategory.Input);
        Assert.All(input.SelectMany(w => w.Days).SelectMany(d => d.Plans).SelectMany(p => p.Items),
            e => Assert.Equal(ActivityCategory.Input, e.Category));
    }

    [Fact]
    public async Task Another_learner_sees_none_of_the_plan_and_no_learner_reads_or_writes_nothing()
    {
        await SeedAsync(A);
        await SeedAsync(B);
        _host.Activate(A);
        var progress = Progress();
        var plan = await progress.GenerateTodaysPlanAsync();
        var queued = (await OutboxAsync(A)).Count;

        _host.Activate(B);
        Assert.Null(await progress.GetCachedPlanAsync());
        Assert.Empty(await progress.GetActivityLogAsync(DevicePlanHost.Today.AddDays(-6), DevicePlanHost.Today));
        await progress.ClearCachedPlanAsync();

        _host.ActiveOwner.Owner = null;
        Assert.Null(await progress.GetCachedPlanAsync());
        Assert.Empty(await progress.GetActivityLogAsync(DevicePlanHost.Today.AddDays(-6), DevicePlanHost.Today));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => progress.GenerateTodaysPlanAsync());
        await progress.ClearCachedPlanAsync();
        Assert.Equal(new VocabProgressSummary(0, 0, 0, 0, 0, 0), await progress.GetVocabSummaryAsync(DateTime.UtcNow));

        _host.Activate(A);
        Assert.Equal(plan.Items.Select(i => i.Id), (await progress.GetCachedPlanAsync())!.Items.Select(i => i.Id));
        Assert.Equal(queued, (await OutboxAsync(A)).Count);
        Assert.Empty(await OutboxAsync(B));
    }
}
