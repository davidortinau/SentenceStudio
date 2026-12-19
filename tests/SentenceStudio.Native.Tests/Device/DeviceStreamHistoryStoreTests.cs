using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device;

/// <summary>The audio history on a real device database: the signed-in learner's rows only, saves and deletes queued.</summary>
public sealed class DeviceStreamHistoryStoreTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    private static DeviceStreamHistoryStore Store(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceStreamHistoryStore>.Instance);

    [Fact]
    public async Task Saved_history_is_listed_read_and_deleted_with_a_queued_row_delete()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var store = Store(db);

        Assert.Equal(Owner, store.ActiveOwnerId());
        var row = new StreamHistory { Phrase = "안녕하세요", VoiceId = "voice", Duration = 1.5 };
        Assert.Equal(1, await store.SaveStreamHistoryAsync(row));
        Assert.Equal(row.Id, Assert.Single(await store.GetAllStreamHistoryAsync()).Id);
        Assert.Equal("안녕하세요", (await store.GetStreamHistoryAsync(row.Id))!.Phrase);

        Assert.Equal(0, await store.DeleteStreamHistoryAsync(new StreamHistory { Id = row.Id, UserProfileId = DeviceTestDatabase.OwnerB }));
        Assert.Equal(1, await store.DeleteStreamHistoryAsync(row));
        Assert.Empty(await store.GetAllStreamHistoryAsync());
        Assert.Equal(0, await store.DeleteStreamHistoryAsync(row));
        var queued = await db.OutboxAsync(Owner);
        Assert.Equal((SyncChangeKinds.RowDelete, "StreamHistory", row.Id),
            (queued[^1].Kind, queued[^1].Table, queued[^1].Row));
    }

    [Fact]
    public async Task With_no_signed_in_learner_nothing_is_read_or_written()
    {
        using var db = new DeviceTestDatabase(signedIn: null);
        var store = Store(db);

        Assert.Null(store.ActiveOwnerId());
        Assert.Empty(await store.GetAllStreamHistoryAsync());
        Assert.Equal(0, await store.SaveStreamHistoryAsync(new StreamHistory { Phrase = "x" }));
    }
}
