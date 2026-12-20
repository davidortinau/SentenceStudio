using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Device.Study;

namespace SentenceStudio.Native.Tests.Device.Study;

/// <summary>
/// The shared Study page's day data on a device (the MAUI apps): the Recent write lands in the
/// owner's own database, queues one row for sync v2 and comes back first; another owner's file and
/// list are untouched; an absent owner reads nothing.
/// </summary>
public sealed class DeviceStudyDayStoreTests
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;

    [Fact]
    public async Task A_recent_combination_is_written_queued_once_per_start_and_read_back_for_its_owner_only()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        await db.SeedLearnerAsync(B);
        var store = new DeviceStudyDayStore(db.Databases, NullLogger<DeviceStudyDayStore>.Instance);
        var t0 = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

        var first = await store.RecordSelfStudyAsync(A, ["r2", "r1"], "k1", t0);
        await store.RecordSelfStudyAsync(A, ["r3"], null, t0.AddMinutes(5));
        var again = await store.RecordSelfStudyAsync(A, ["r1", "r2"], " k1 ", t0.AddMinutes(10));

        Assert.NotNull(first);
        Assert.Equal("Korean", first!.Value.Language);
        Assert.Equal(first.Value.Entry.Id, again!.Value.Entry.Id);
        var recent = await store.ReadRecentInTargetLanguageAsync(A, 10);
        Assert.Equal(2, recent.Length);
        Assert.Equal(first.Value.Entry.Id, recent[0].Id);
        Assert.Equal(t0.AddMinutes(10), recent[0].LastStudiedAt);
        Assert.Equal(["r1", "r2"], recent[0].ResourceIds.OrderBy(id => id));

        var queued = (await db.OutboxAsync(A)).Where(change => change.Table == "SelfStudyRecent").ToList();
        Assert.Equal(3, queued.Count);
        Assert.All(queued, change => Assert.Equal("row.upsert", change.Kind));
        Assert.Empty(await store.ReadRecentInTargetLanguageAsync(B, 10));
        Assert.Empty(await db.OutboxAsync(B));
    }

    [Fact]
    public async Task Nothing_to_record_and_an_absent_owner_write_and_read_nothing()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = new DeviceStudyDayStore(db.Databases, NullLogger<DeviceStudyDayStore>.Instance);

        Assert.Null(await store.RecordSelfStudyAsync(A, [], "  ", DateTime.UtcNow));
        Assert.Empty(await db.OutboxAsync(A));
        Assert.Null(await store.GetLanguageMenuAsync(""));
        Assert.Null(await store.GetLanguageMenuAsync(null));
        Assert.Empty(await store.ReadRecentInTargetLanguageAsync("", 10));
    }

    [Fact]
    public async Task The_language_switch_and_start_view_follow_the_owners_profile_and_content()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "word-1");
        var store = new DeviceStudyDayStore(db.Databases, NullLogger<DeviceStudyDayStore>.Instance);

        var menu = await store.GetLanguageMenuAsync(A);

        Assert.NotNull(menu);
        Assert.Equal("Korean", menu!.Current);
        Assert.Contains("Korean", menu.Studied);
        Assert.DoesNotContain("English", menu.Addable);
        Assert.True(await store.HasStudyContentAsync(A, "Korean"));
        Assert.False(await store.HasStudyContentAsync(A, "Spanish"));
    }
}
