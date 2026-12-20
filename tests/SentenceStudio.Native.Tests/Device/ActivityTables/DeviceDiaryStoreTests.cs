using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

/// <summary>The diary on a real device database: one entry per day under the shared ID, later edits queued.</summary>
public sealed class DeviceDiaryStoreTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;
    private static readonly DateTime Today = new(2026, 12, 19, 17, 30, 0, DateTimeKind.Utc);

    private static DeviceDiaryStore Store(DeviceTestDatabase db, NativePendingWrites? pending = null) =>
        new(db.Databases, db.Scope, pending ?? Pending(), NullLogger<DeviceDiaryStore>.Instance);

    private static NativePendingWrites Pending() =>
        new NativePendingWrites().UsePersistentStore(new NativeSliceFixture.ScratchPreferences());

    private static DiaryEntry Entry(string content, string language = "Korean", string id = "") => new()
    {
        Id = id, EntryDate = Today, Language = language, PromptText = "Prompt", Content = content, WordGoal = 100,
    };

    [Fact]
    public async Task The_first_save_makes_the_days_entry_under_the_shared_id_and_queues_it_whole()
    {
        using var db = new DeviceTestDatabase();
        var pending = Pending();
        var store = Store(db, pending);

        var saved = await store.UpsertAsync(Owner, Entry("one two  three\nfour"), default);

        var day = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(SyncIds.DiaryEntry(Owner, day, "Korean"), saved.Id);
        Assert.Equal((day, 4, Owner), (saved.EntryDate, saved.WordCount, saved.UserProfileId));
        Assert.True(pending.IsPending(Owner));
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.RowUpsert, "DiaryEntry", saved.Id), (queued.Kind, queued.Table, queued.Row));
        using var data = JsonDocument.Parse(queued.Data);
        var fields = data.RootElement.GetProperty("fields");
        Assert.Equal("one two  three\nfour", fields.GetProperty("Content").GetString());
        Assert.Equal(4, fields.GetProperty("WordCount").GetInt32());
        Assert.True(fields.TryGetProperty("CreatedAt", out _));
        Assert.Equal(saved.Id, (await store.GetByDateAsync(Owner, Today.AddHours(3), "Korean", default))!.Id);
        Assert.Equal(saved.Id, (await store.GetByIdAsync(Owner, saved.Id, default))!.Id);
    }

    [Fact]
    public async Task The_shared_pages_store_reads_and_writes_for_the_signed_in_learner_only()
    {
        using var db = new DeviceTestDatabase();
        SentenceStudio.Data.Stores.IDiaryEntryStore pages = Store(db);

        var saved = await pages.UpsertAsync(Entry("hello world"));

        Assert.Equal(Owner, saved.UserProfileId);
        Assert.Equal(saved.Id, (await pages.GetByDateAsync(Today, "Korean"))!.Id);
        Assert.Equal(saved.Id, Assert.Single(await pages.ListAsync()).Id);
        Assert.NotNull(await pages.SaveFeedbackAsync(saved.Id, "better", "notes", "good"));

        using var signedOut = new DeviceTestDatabase(signedIn: null);
        SentenceStudio.Data.Stores.IDiaryEntryStore none = Store(signedOut);
        Assert.Empty(await none.ListAsync());
        await Assert.ThrowsAnyAsync<ArgumentException>(() => none.UpsertAsync(Entry("x")));
    }

    [Fact]
    public async Task A_later_save_of_the_same_day_edits_the_same_row_and_queues_the_edit()
    {
        using var db = new DeviceTestDatabase();
        var store = Store(db);
        var first = await store.UpsertAsync(Owner, Entry("one"), default);
        await Task.Delay(5);

        var second = await store.UpsertAsync(Owner, Entry("one two", id: first.Id), default);
        // Without the ID (a new presenter), still the day's one entry.
        var third = await store.UpsertAsync(Owner, Entry("one two three"), default);

        Assert.Equal([first.Id, first.Id], [second.Id, third.Id]);
        Assert.Equal(first.CreatedAt, third.CreatedAt);
        Assert.True(third.UpdatedAt > first.UpdatedAt);
        Assert.Single(await store.ListAsync(Owner, default));
        var queued = await db.OutboxAsync(Owner);
        Assert.Equal(3, queued.Count);
        using var last = JsonDocument.Parse(queued[2].Data);
        Assert.False(last.RootElement.GetProperty("fields").TryGetProperty("CreatedAt", out _));
        Assert.Equal(3, last.RootElement.GetProperty("fields").GetProperty("WordCount").GetInt32());
    }

    [Fact]
    public async Task An_entry_the_web_made_for_the_day_is_edited_under_its_own_id()
    {
        using var db = new DeviceTestDatabase();
        await db.ExecAsync(Owner,
            """
            INSERT INTO "DiaryEntry" ("Id", "UserProfileId", "EntryDate", "Language", "Content", "WordCount", "WordGoal", "CreatedAt", "UpdatedAt")
            VALUES ('web-guid', @owner, @day, 'Korean', 'from the web', 3, 200, @now, @now)
            """, ("@owner", Owner), ("@day", new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc)), ("@now", DateTime.UtcNow));
        var store = Store(db);

        var saved = await store.UpsertAsync(Owner, Entry("from the web and the phone"), default);

        Assert.Equal("web-guid", saved.Id);
        Assert.Single(await store.ListAsync(Owner, default));
        Assert.Equal("web-guid", Assert.Single(await db.OutboxAsync(Owner)).Row);
    }

    [Fact]
    public async Task Other_languages_get_their_own_entry_and_feedback_is_queued_with_the_edit_time()
    {
        using var db = new DeviceTestDatabase();
        var store = Store(db);
        var korean = await store.UpsertAsync(Owner, Entry("a"), default);
        var japanese = await store.UpsertAsync(Owner, Entry("b", "Japanese"), default);
        Assert.NotEqual(korean.Id, japanese.Id);

        var withFeedback = await store.SaveFeedbackAsync(Owner, korean.Id, "recommended", "notes", "strengths", default);

        Assert.True(withFeedback!.HasFeedback);
        Assert.Equal("notes", withFeedback.FeedbackNotes);
        Assert.Equal(2, (await store.ListAsync(Owner, default)).Count);
        var last = (await db.OutboxAsync(Owner)).Last();
        using var data = JsonDocument.Parse(last.Data);
        Assert.Equal("recommended", data.RootElement.GetProperty("fields").GetProperty("FeedbackRecommended").GetString());
        Assert.True(data.RootElement.GetProperty("fields").TryGetProperty("UpdatedAt", out _));
    }

    [Fact]
    public async Task Another_learners_entries_and_a_signed_out_device_are_refused()
    {
        using var db = new DeviceTestDatabase();
        var store = Store(db);
        var mine = await store.UpsertAsync(Owner, Entry("mine"), default);

        Assert.Empty(await store.ListAsync(Other, default));
        Assert.Null(await store.GetByIdAsync(Other, mine.Id, default));
        Assert.Null(await store.SaveFeedbackAsync(Other, mine.Id, "x", "x", "x", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.UpsertAsync(Other, Entry("theirs"), default));
        var foreign = Entry("claimed");
        foreign.UserProfileId = Other;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.UpsertAsync(Owner, foreign, default));
        db.Scope.Owner = null;
        Assert.Empty(await store.ListAsync(Owner, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.UpsertAsync(Owner, Entry("anon"), default));
        Assert.Single(await db.OutboxAsync(Owner));
    }
}
