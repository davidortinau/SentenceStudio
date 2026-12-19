using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;

namespace SentenceStudio.Native.Tests.Device.Sync;

/// <summary>
/// A write that queues a change for the server says so, so the app syncs soon after it. Seen in
/// phase 3: a resource import and a word edit stayed in the outbox until the app restarted,
/// because no device store asked for a sync after its write.
/// </summary>
public sealed class DeviceOutboxQueuedTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;

    [Fact]
    public async Task Only_a_write_that_queued_a_change_raises_the_event_with_its_owner()
    {
        using var db = new DeviceTestDatabase();
        var raised = new List<string>();
        db.Databases.OutboxQueued += raised.Add;
        var database = await db.Databases.ForOwnerAsync(Owner, default);

        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            "CREATE TABLE IF NOT EXISTS \"Scratch\" (\"Id\" TEXT)", default), default);
        Assert.Empty(raised);

        await database.WriteAsync((connection, transaction) => DeviceOutbox.EnqueueAsync(connection, transaction,
            Owner, "row.upsert", "LearnerSetting", "x", "{}", DateTime.UtcNow, default), default);
        Assert.Equal([Owner], raised);

        // The sync client removing sent changes is not a new change.
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            "DELETE FROM \"_sync_outbox\"", default), default);
        Assert.Equal([Owner], raised);
    }

    [Fact]
    public async Task A_write_that_fails_raises_nothing()
    {
        using var db = new DeviceTestDatabase();
        var raised = new List<string>();
        db.Databases.OutboxQueued += raised.Add;
        var database = await db.Databases.ForOwnerAsync(Owner, default);

        await Assert.ThrowsAsync<InvalidOperationException>(() => database.WriteAsync(async (connection, transaction) =>
        {
            await DeviceOutbox.EnqueueAsync(connection, transaction, Owner, "row.upsert", "LearnerSetting", "x", "{}",
                DateTime.UtcNow, default);
            throw new InvalidOperationException("rolled back");
        }, default));

        Assert.Empty(raised);
        Assert.Empty(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task A_failing_listener_does_not_fail_the_committed_write()
    {
        using var db = new DeviceTestDatabase();
        db.Databases.OutboxQueued += _ => throw new InvalidOperationException("listener");
        var database = await db.Databases.ForOwnerAsync(Owner, default);

        await database.WriteAsync((connection, transaction) => DeviceOutbox.EnqueueAsync(connection, transaction,
            Owner, "row.upsert", "LearnerSetting", "x", "{}", DateTime.UtcNow, default), default);

        Assert.Single(await db.OutboxAsync(Owner));
    }
}
