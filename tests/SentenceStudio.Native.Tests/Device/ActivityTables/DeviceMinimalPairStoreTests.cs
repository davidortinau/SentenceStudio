using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.ActivityTables;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests.Device.ActivityTables;

/// <summary>Minimal Pairs on a real device database: what each call writes, queues and refuses.</summary>
public sealed class DeviceMinimalPairStoreTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;

    private static DeviceMinimalPairStore Store(DeviceTestDatabase db) => new(db.Databases, db.Scope,
        new DeviceHistoryWriter(db.Databases, db.Scope, NullLogger<DeviceHistoryWriter>.Instance),
        NullLogger<DeviceMinimalPairStore>.Instance);

    [Fact]
    public async Task A_pair_is_ordered_stored_under_the_shared_id_and_queued_as_a_row()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["b-word", "a-word"]);
        var store = Store(db);

        var pair = await store.CreatePairAsync(Owner, "b-word", "a-word", "  tense  ", default);

        Assert.NotNull(pair);
        Assert.Equal(("a-word", "b-word", "tense"), (pair.VocabularyWordAId, pair.VocabularyWordBId, pair.ContrastLabel));
        Assert.Equal(SyncIds.MinimalPair(Owner, "a-word", "b-word"), pair.Id);
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.RowUpsert, "MinimalPair", pair.Id), (queued.Kind, queued.Table, queued.Row));
        using var data = JsonDocument.Parse(queued.Data);
        var fields = data.RootElement.GetProperty("fields");
        Assert.Equal("a-word", fields.GetProperty("VocabularyWordAId").GetString());
        Assert.Equal("tense", fields.GetProperty("ContrastLabel").GetString());
        // The server names the owner; the device does not send it.
        Assert.False(fields.TryGetProperty("UserId", out _));

        Assert.Null(await store.CreatePairAsync(Owner, "a-word", "b-word", null, default));
        Assert.Single(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task The_shared_pages_stores_create_read_practise_and_delete_a_pair()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["b-word", "a-word"]);
        var store = Store(db);
        SentenceStudio.Data.Stores.IMinimalPairStore pairs = store;
        SentenceStudio.Data.Stores.IMinimalPairSessionStore sessions = store;

        var pair = await pairs.CreatePairAsync(Owner, "a-word", "b-word");

        Assert.NotNull(pair);
        Assert.Equal(pair.Id, Assert.Single(await pairs.GetUserPairsAsync(Owner)).Id);
        Assert.Equal(pair.Id, (await pairs.GetPairByIdAsync(Owner, pair.Id))!.Id);
        Assert.Null(await pairs.GetPairByIdAsync(Other, pair.Id));
        var session = await sessions.StartSessionAsync(Owner, "Mixed", 4);
        Assert.NotNull(session);
        Assert.NotNull(await sessions.RecordAttemptAsync(Owner, session.Id, pair.Id, "a-word", "a-word", true));
        Assert.True(await sessions.EndSessionAsync(Owner, session.Id));
        Assert.True(await pairs.DeletePairAsync(Owner, pair.Id));
        Assert.Empty(await pairs.GetUserPairsAsync(Owner));
    }

    [Fact]
    public async Task A_pair_of_the_same_word_or_of_a_word_that_is_not_the_owners_is_refused()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["mine", "mine-too"]);
        await db.ExecAsync(Owner,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "Language", "UserProfileId")
            VALUES ('theirs', @now, @now, 'theirs', 'Korean', @other), ('nobodys', @now, @now, 'nobodys', 'Korean', NULL)
            """, ("@now", DateTime.UtcNow), ("@other", Other));
        var store = Store(db);

        Assert.Null(await store.CreatePairAsync(Owner, "mine", "mine", null, default));
        Assert.Null(await store.CreatePairAsync(Owner, "mine", "theirs", null, default));
        Assert.Null(await store.CreatePairAsync(Owner, "mine", "nobodys", null, default));
        Assert.Empty(await db.OutboxAsync(Owner));
        Assert.Empty(await db.QueryAsync(Owner, "SELECT 1 FROM \"MinimalPair\"", r => 1));
    }

    [Fact]
    public async Task Pairs_list_oldest_first_with_both_words_in_the_target_language_only()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["a", "b", "c", "japanese"]);
        await db.ExecAsync(Owner, "UPDATE \"VocabularyWord\" SET \"Language\" = 'Japanese' WHERE \"Id\" = 'japanese'");
        var store = Store(db);
        var first = await store.CreatePairAsync(Owner, "a", "b", null, default);
        await Task.Delay(5);
        var second = await store.CreatePairAsync(Owner, "b", "c", null, default);
        // Stored (a pair made while the learner studied Japanese) but not listed.
        await store.CreatePairAsync(Owner, "c", "japanese", null, default);

        var pairs = await store.ListPairsAsync(Owner, default);

        Assert.Equal([first!.Id, second!.Id], pairs.Select(p => p.Id));
        Assert.Equal("a", pairs[0].VocabularyWordA!.TargetLanguageTerm);
        Assert.Equal("b", pairs[0].VocabularyWordB!.TargetLanguageTerm);
        Assert.Equal(3, (await db.QueryAsync(Owner, "SELECT 1 FROM \"MinimalPair\"", r => 1)).Count);
        Assert.Equal(["a", "b", "c"], (await store.ListWordsAsync(Owner, default)).Select(w => w.Id));
        Assert.Equal([second.Id, first.Id], (await store.GetPairsAsync(Owner, [second.Id, first.Id, "unknown"], default)).Select(p => p.Id));
    }

    [Fact]
    public async Task Another_learners_pairs_are_never_listed_and_a_signed_out_device_reads_nothing()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["a", "b"]);
        var store = Store(db);
        await store.CreatePairAsync(Owner, "a", "b", null, default);

        Assert.Empty(await store.ListPairsAsync(Other, default));
        Assert.Empty(await store.ListWordsAsync(Other, default));
        Assert.Null(await store.CreatePairAsync(Other, "a", "b", null, default));
        db.Scope.Owner = null;
        Assert.Empty(await store.ListPairsAsync(Owner, default));
        Assert.Null(await store.CreatePairAsync(Owner, "a", "b", null, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.StartSessionAsync(Owner, "Focus", 10, default));
        Assert.Single(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task Deleting_a_pair_queues_a_delete_and_keeps_its_answers()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["a", "b"]);
        var store = Store(db);
        var pair = (await store.CreatePairAsync(Owner, "a", "b", null, default))!;
        var session = await store.StartSessionAsync(Owner, "Focus", 10, default);
        await store.RecordAttemptAsync(Owner, session.Id, pair.Id, "a", "b", false, default);

        Assert.False(await store.DeletePairAsync(Other, pair.Id, default));
        Assert.True(await store.DeletePairAsync(Owner, pair.Id, default));
        Assert.False(await store.DeletePairAsync(Owner, pair.Id, default));

        Assert.Empty(await store.ListPairsAsync(Owner, default));
        Assert.Single(await db.QueryAsync(Owner, "SELECT 1 FROM \"MinimalPairAttempt\"", r => 1));
        var last = (await db.OutboxAsync(Owner)).Last();
        Assert.Equal((SyncChangeKinds.RowDelete, "MinimalPair", pair.Id), (last.Kind, last.Table, last.Row));
    }

    [Fact]
    public async Task A_session_numbers_its_attempts_and_queues_the_session_then_each_answer()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, words: ["a", "b", "c"]);
        var store = Store(db);
        var pair = (await store.CreatePairAsync(Owner, "a", "b", null, default))!;
        var session = await store.StartSessionAsync(Owner, "Mixed", 20, default);

        var one = await store.RecordAttemptAsync(Owner, session.Id, pair.Id, "a", "a", true, default);
        var two = await store.RecordAttemptAsync(Owner, session.Id, pair.Id, "b", "a", false, default);
        // c is not in the pair; another learner's session or pair is refused.
        Assert.Null(await store.RecordAttemptAsync(Owner, session.Id, pair.Id, "a", "c", false, default));
        Assert.Null(await store.RecordAttemptAsync(Owner, "no-session", pair.Id, "a", "b", false, default));
        Assert.Null(await store.RecordAttemptAsync(Other, session.Id, pair.Id, "a", "b", false, default));
        Assert.True(await store.EndSessionAsync(Owner, session.Id, default));
        Assert.False(await store.EndSessionAsync(Other, session.Id, default));

        Assert.Equal([1, 2], [one!.SequenceNumber, two!.SequenceNumber]);
        var kinds = (await db.OutboxAsync(Owner)).Select(q => (q.Kind, q.Table)).ToArray();
        Assert.Equal(
        [
            (SyncChangeKinds.RowUpsert, "MinimalPair"), (SyncChangeKinds.RowUpsert, "MinimalPairSession"),
            (SyncChangeKinds.HistoryAdd, "MinimalPairAttempt"), (SyncChangeKinds.HistoryAdd, "MinimalPairAttempt"),
            (SyncChangeKinds.RowUpsert, "MinimalPairSession"),
        ], kinds);
        var ended = await db.QueryAsync(Owner, "SELECT \"EndedAt\" FROM \"MinimalPairSession\"", r => r.StrOrNull("EndedAt"));
        Assert.NotNull(Assert.Single(ended));
    }
}
