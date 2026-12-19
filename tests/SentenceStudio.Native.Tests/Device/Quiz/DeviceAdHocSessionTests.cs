using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Tests.Device.Quiz;

/// <summary>
/// Choose My Own on the device: an ad-hoc plan row for today under its per-day ID, queued whole,
/// after the owner checks; an untouched one can be discarded, queued as a delete.
/// </summary>
public sealed class DeviceAdHocSessionTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;

    private static DeviceProgressService Progress(DeviceTestDatabase db)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPlanDateContext>(new PlanDateContext(TimeZoneInfo.Utc));
        return new DeviceProgressService(db.Databases,
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), db.Scope,
            NullLogger<DeviceProgressService>.Instance);
    }

    private static DateTime Today => PlanDayRules.ToDateKey(DateOnly.FromDateTime(DateTime.UtcNow));

    [Fact]
    public async Task A_choose_my_own_start_makes_todays_adhoc_row_and_queues_it()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["w1"]);
        var resource = "resource-" + Owner[..8];

        var item = await Progress(db).StartAdHocSessionAsync(
            Owner, PlanActivityType.Reading, resource, skillId: null, vocabularyWordIds: ["w1"]);

        Assert.StartsWith("adhoc-", item);
        var expectedId = SyncIds.DailyPlanCompletion(Owner, Today, item);
        var rows = await db.QueryAsync(Owner,
            "SELECT \"Id\", \"ActivityType\", \"ResourceId\", \"MinutesSpent\", \"Priority\" FROM \"DailyPlanCompletion\"",
            r => (Id: r.Str("Id"), Type: r.Str("ActivityType"), Resource: r.StrOrNull("ResourceId"),
                Minutes: r.Int("MinutesSpent"), Priority: r.Int("Priority")));
        var row = Assert.Single(rows);
        Assert.Equal((expectedId, "Reading", resource, 0, 999), row);
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.RowUpsert, "DailyPlanCompletion", expectedId), (queued.Kind, queued.Table, queued.Row));

        // The timer's minutes then land on that row.
        Assert.True(await Progress(db).UpdatePlanItemProgressAsync(Owner, item, 3));
    }

    [Fact]
    public async Task A_start_naming_another_learners_resource_or_word_is_refused_and_writes_nothing()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["w1"]);
        var progress = Progress(db);

        Assert.Equal(string.Empty, await progress.StartAdHocSessionAsync(
            Owner, PlanActivityType.Reading, "resource-" + Other[..8], null, null));
        Assert.Equal(string.Empty, await progress.StartAdHocSessionAsync(
            Owner, PlanActivityType.VocabularyReview, null, null, ["not-theirs"]));
        Assert.Equal(string.Empty, await progress.StartAdHocSessionAsync(
            Other, PlanActivityType.Reading, null, null, null));
        Assert.Empty(await db.QueryAsync(Owner, "SELECT \"Id\" FROM \"DailyPlanCompletion\"", r => r.Str("Id")));
        Assert.Empty(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task An_untouched_adhoc_row_is_discarded_and_the_delete_queued_but_one_with_time_stays()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var progress = Progress(db);
        var untouched = await progress.StartAdHocSessionAsync(Owner, PlanActivityType.Reading, null, null, null);
        var timed = await progress.StartAdHocSessionAsync(Owner, PlanActivityType.Writing, null, null, null);
        Assert.True(await progress.UpdatePlanItemProgressAsync(Owner, timed, 2));

        Assert.True(await progress.DiscardAdHocSessionAsync(Owner, untouched));
        Assert.False(await progress.DiscardAdHocSessionAsync(Owner, timed));
        Assert.False(await progress.DiscardAdHocSessionAsync(Owner, "plan-item-1"));

        var left = await db.QueryAsync(Owner, "SELECT \"PlanItemId\" FROM \"DailyPlanCompletion\"", r => r.Str("PlanItemId"));
        Assert.Equal([timed], left);
        var delete = Assert.Single(await db.OutboxAsync(Owner), q => q.Kind == SyncChangeKinds.RowDelete);
        Assert.Equal(SyncIds.DailyPlanCompletion(Owner, Today, untouched), delete.Row);
    }

    [Fact]
    public async Task The_vocabulary_tiles_are_the_device_stores_counts_for_the_signed_in_learner()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["w1", "w2", "w3"]);
        var services = new ServiceCollection();
        Func<IPlanDateContext> date = () => new PlanDateContext(TimeZoneInfo.Utc);
        services.AddSingleton<IPlanDateContext>(_ => date());
        var store = new SentenceStudio.Native.Device.Stores.DeviceVocabularyProgressStore(db.Databases, db.Scope, date,
            NullLogger<SentenceStudio.Native.Device.Stores.DeviceVocabularyProgressStore>.Instance);
        services.AddSingleton<SentenceStudio.Data.Stores.IVocabularyProgressStore>(store);
        var progress = new DeviceProgressService(db.Databases,
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), db.Scope,
            NullLogger<DeviceProgressService>.Instance);

        var summary = await progress.GetVocabSummaryAsync(DateTime.UtcNow);

        var counts = await store.GetVocabSummaryCountsAsync(Owner);
        Assert.Equal(new VocabProgressSummary(counts.New, counts.Learning, counts.Familiar, counts.Review, counts.Known,
            await store.GetSuccessRate7dAsync(Owner)), summary);
        Assert.Equal(3, summary.New);
    }

    [Fact]
    public async Task The_owner_less_members_the_MAUI_timer_calls_act_for_the_signed_in_learner_only()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var progress = Progress(db);

        var item = await progress.StartAdHocSessionAsync(PlanActivityType.Writing, null, null);
        Assert.StartsWith("adhoc-", item);
        await progress.UpdatePlanItemProgressAsync(item, 4);
        var minutes = await db.QueryAsync(Owner, "SELECT \"MinutesSpent\" FROM \"DailyPlanCompletion\"", r => r.Int("MinutesSpent"));
        Assert.Equal([4], minutes);
        progress.InvalidateCachedPlan();

        // Nobody signed in: nothing is written, and the start says so with an empty ID.
        db.Scope.Owner = null;
        Assert.Equal(string.Empty, await progress.StartAdHocSessionAsync(PlanActivityType.Reading, null, null));
        await progress.UpdatePlanItemProgressAsync(item, 9);
        db.Scope.Owner = Owner;
        Assert.Equal([4], await db.QueryAsync(Owner, "SELECT \"MinutesSpent\" FROM \"DailyPlanCompletion\"", r => r.Int("MinutesSpent")));
    }
}
