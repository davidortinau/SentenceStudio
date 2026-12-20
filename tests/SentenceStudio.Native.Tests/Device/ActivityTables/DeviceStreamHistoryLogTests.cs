using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

/// <summary>How Do You Say's history on a real device database.</summary>
public sealed class DeviceStreamHistoryLogTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;

    private static Task Row(DeviceTestDatabase db, string owner, string id, string phrase, int minutesAgo) =>
        db.ExecAsync(owner,
            """
            INSERT INTO "StreamHistory" ("Id", "UserProfileId", "Phrase", "CreatedAt", "UpdatedAt", "Duration", "VoiceId")
            VALUES (@id, @owner, @phrase, @at, @at, 1.5, 'voice')
            """, ("@id", id), ("@owner", owner), ("@phrase", phrase), ("@at", DateTime.UtcNow.AddMinutes(-minutesAgo)));

    [Fact]
    public async Task The_owners_rows_list_newest_first_and_a_phrase_is_found_by_voice()
    {
        using var db = new DeviceTestDatabase();
        await Row(db, Owner, "old", "안녕", 10);
        await Row(db, Owner, "new", "감사", 1);
        var log = new DeviceStreamHistoryLog(db.Databases, db.Scope, NullLogger<DeviceStreamHistoryLog>.Instance);

        Assert.Equal(["new", "old"], (await log.GetAllAsync()).Select(r => r.Id));
        Assert.Equal("new", (await log.GetByPhraseAndVoiceAsync("감사", "voice"))!.Id);
        Assert.Null(await log.GetByPhraseAndVoiceAsync("감사", "another voice"));
        db.Scope.Owner = Other;
        Assert.Empty(await log.GetAllAsync());
        Assert.Null(await log.GetByPhraseAndVoiceAsync("감사", "voice"));
    }

    [Fact]
    public async Task A_delete_removes_the_owners_row_and_queues_it_and_refuses_anothers()
    {
        using var db = new DeviceTestDatabase();
        await Row(db, Owner, "mine", "안녕", 10);
        await Row(db, Other, "theirs", "감사", 10);
        var log = new DeviceStreamHistoryLog(db.Databases, db.Scope, NullLogger<DeviceStreamHistoryLog>.Instance);

        Assert.Equal(0, await log.DeleteAsync(new StreamHistory { Id = "theirs" }));
        Assert.Equal(0, await log.DeleteAsync(new StreamHistory { Id = "mine", UserProfileId = Other }));
        Assert.Equal(1, await log.DeleteAsync(new StreamHistory { Id = "mine", UserProfileId = Owner }));
        Assert.Equal(0, await log.DeleteAsync(new StreamHistory { Id = "mine" }));

        Assert.Empty(await log.GetAllAsync());
        Assert.Single(await db.QueryAsync(Other, "SELECT 1 FROM \"StreamHistory\"", r => 1));
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.RowDelete, "StreamHistory", "mine"), (queued.Kind, queued.Table, queued.Row));
        db.Scope.Owner = null;
        Assert.Equal(0, await log.DeleteAsync(new StreamHistory { Id = "mine" }));
    }
}
