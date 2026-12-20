using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>
/// Keep Apart, Undo and the AI's duplicate calls on the device data layer (a real SQLite file):
/// made here at once under the decision IDs every client gives them, queued as
/// vocabulary.keepApart, vocabulary.merge with its decision and vocabulary.undoDecision, and
/// owner-scoped.
/// </summary>
public sealed class DeviceDuplicateDecisionTests
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;

    private static ILearningResourceAppStore Store(DeviceTestDatabase db) =>
        new DeviceLearningResourceStore(db.Databases, db.Scope, NullLogger<DeviceLearningResourceStore>.Instance);

    /// <summary>Two copies of 배: one "pear", one "ship" (different meanings, so a group to review).</summary>
    private static async Task SeedTwoSensesAsync(DeviceTestDatabase db)
    {
        await db.SeedLearnerAsync(A, "LearnerLed", "w1", "w2");
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"TargetLanguageTerm\" = '배'");
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"NativeLanguageTerm\" = 'pear' WHERE \"Id\" = 'w1'");
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"NativeLanguageTerm\" = 'ship' WHERE \"Id\" = 'w2'");
    }

    private static Task<List<string>> MeaningsAsync(DeviceTestDatabase db) =>
        db.QueryAsync(A, "SELECT \"Id\" || '=' || \"NativeLanguageTerm\" AS \"V\" FROM \"VocabularyWord\" ORDER BY \"Id\"",
            r => r.Str("V"));

    [Fact]
    public async Task Kept_apart_copies_leave_the_scan_until_undone_and_both_are_queued()
    {
        using var db = new DeviceTestDatabase();
        await SeedTwoSensesAsync(db);
        var store = Store(db);
        Assert.Equal(1, (await store.FindDuplicateVocabularyGroupsAsync()).TotalGroupCount);

        Assert.True(await store.KeepDuplicatesApartAsync(["w1", "w2"], VocabularyDuplicateDecider.Learner, "two words"));

        Assert.Equal(0, (await store.FindDuplicateVocabularyGroupsAsync()).TotalGroupCount);
        var id = SyncIds.VocabularyDuplicateDecision(A, VocabularyDuplicateDecisionKind.KeptApart, "배", ["w1", "w2"]);
        var decision = Assert.Single(await store.GetStandingDuplicateDecisionsAsync());
        Assert.Equal((id, VocabularyDuplicateDecisionKind.KeptApart, VocabularyDuplicateDecider.Learner),
            (decision.Id, decision.Kind, decision.DecidedBy));
        var queued = Assert.Single(await db.OutboxAsync(A));
        Assert.Equal((SyncChangeKinds.VocabularyKeepApart, "VocabularyDuplicateDecision", id),
            (queued.Kind, queued.Table, queued.Row));
        var sent = JsonSerializer.Deserialize<SyncVocabularyKeepApart>(queued.Data, JsonSerializerOptions.Web)!;
        Assert.Equal(["w1", "w2"], sent.Copies.Select(copy => copy.Id));
        Assert.Equal(("Learner", "two words"), (sent.DecidedBy, sent.Reason));

        Assert.True(await store.UndoDuplicateDecisionAsync(id));
        Assert.False(await store.UndoDuplicateDecisionAsync(id));
        Assert.Equal(1, (await store.FindDuplicateVocabularyGroupsAsync()).TotalGroupCount);
        Assert.Empty(await store.GetStandingDuplicateDecisionsAsync());
        Assert.Equal([SyncChangeKinds.VocabularyKeepApart, SyncChangeKinds.VocabularyUndoDecision],
            (await db.OutboxAsync(A)).Select(change => change.Kind));
    }

    [Fact]
    public async Task Keep_apart_refuses_another_learner_and_copies_of_different_terms()
    {
        using var db = new DeviceTestDatabase();
        await SeedTwoSensesAsync(db);
        await db.ExecAsync(A,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES ('w3', @now, @now, '학교', 'school', 'Korean', @owner)
            """, ("@now", DateTime.UtcNow), ("@owner", A));
        var store = Store(db);

        Assert.False(await store.KeepDuplicatesApartAsync(["w1", "w2"], VocabularyDuplicateDecider.Learner, null,
            userProfileId: B));
        Assert.False(await store.KeepDuplicatesApartAsync(["w1", "w3"], VocabularyDuplicateDecider.Learner, null));
        Assert.False(await store.KeepDuplicatesApartAsync(["w1"], VocabularyDuplicateDecider.Learner, null));
        Assert.False(await store.UndoDuplicateDecisionAsync("dd:nobodys"));
        Assert.Empty(await db.OutboxAsync(A));
        Assert.Empty(await store.GetStandingDuplicateDecisionsAsync());
    }

    [Fact]
    public async Task The_AI_sees_the_group_to_review_with_its_sense_clues()
    {
        using var db = new DeviceTestDatabase();
        await SeedTwoSensesAsync(db);
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"MnemonicText\" = 'a fruit' WHERE \"Id\" = 'w1'");
        var store = Store(db);

        var group = Assert.Single(await store.GetDuplicateGroupsForAiAsync());
        Assert.Equal(("배", 2), (group.GroupId, group.Copies.Count));
        var pear = group.Copies.Single(copy => copy.Id == "w1");
        Assert.Equal(("pear", "a fruit"), (pear.Meaning, pear.MemoryAid));
        Assert.Equal(["Words"], pear.Resources);
        Assert.Empty(await store.GetDuplicateGroupsForAiAsync(userProfileId: B));
    }

    [Fact]
    public async Task A_sure_same_word_call_merges_with_its_decision_and_undo_brings_the_copy_back()
    {
        using var db = new DeviceTestDatabase();
        await SeedTwoSensesAsync(db);
        var store = Store(db);
        var asked = await store.GetDuplicateGroupsForAiAsync();
        var call = new VocabularyDuplicateAiCall("배", VocabularyDuplicateAiVerdict.SameWord,
            [new VocabularyDuplicateAiSet(["w1", "w2"], "pear", null)], 0.99, "both the fruit", null);

        var result = await store.ApplyDuplicateResolutionAsync(asked, [new VocabularyDuplicateAiResult(call, AiTier.Fast)]);

        var applied = Assert.Single(result.Applied);
        Assert.Equal(1, applied.RemovedCopies);
        var keeper = Assert.Single(await store.GetAllVocabularyWordsAsync());
        var merged = SyncIds.VocabularyDuplicateDecision(A, VocabularyDuplicateDecisionKind.Merged, "배", ["w1", "w2"]);
        Assert.Equal([merged], applied.DecisionIds);
        var queued = (await db.OutboxAsync(A)).Single(change => change.Kind == SyncChangeKinds.VocabularyMerge);
        var sent = JsonSerializer.Deserialize<SyncVocabularyMerge>(queued.Data, JsonSerializerOptions.Web)!;
        Assert.Equal((keeper.Id, "배", "Ai", "pear"),
            (sent.KeeperId, sent.Decision!.TermKey, sent.Decision.DecidedBy, sent.Decision.Meaning));

        Assert.True(await store.UndoDuplicateDecisionAsync(merged));

        var other = keeper.Id == "w1" ? "w2" : "w1";
        var restored = SyncIds.RestoredDuplicateCopy(merged, other);
        var words = (await store.GetAllVocabularyWordsAsync()).ToDictionary(word => word.Id);
        Assert.Equal(new[] { keeper.Id, restored }.Order(StringComparer.Ordinal), words.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(other == "w2" ? "ship" : "pear", words[restored].NativeLanguageTerm);
        Assert.Single(await db.QueryAsync(A,
            "SELECT 1 AS \"One\" FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @id",
            r => r.Int("One"), ("@id", restored)));
        Assert.Equal(SyncChangeKinds.VocabularyUndoDecision, (await db.OutboxAsync(A))[^1].Kind);
    }

    [Fact]
    public async Task A_sure_different_words_call_keeps_them_apart_with_clarified_meanings_and_undo_puts_them_back()
    {
        using var db = new DeviceTestDatabase();
        await SeedTwoSensesAsync(db);
        var store = Store(db);
        var asked = await store.GetDuplicateGroupsForAiAsync();
        var call = new VocabularyDuplicateAiCall("배", VocabularyDuplicateAiVerdict.DifferentWords,
            [new VocabularyDuplicateAiSet(["w1"], "pear (fruit)", null), new VocabularyDuplicateAiSet(["w2"], "ship", null)],
            0.99, "a fruit and a boat", null);

        var result = await store.ApplyDuplicateResolutionAsync(asked, [new VocabularyDuplicateAiResult(call, AiTier.Fast)]);

        Assert.Equal(1, result.KeptApartGroups);
        Assert.Equal(["w1=pear (fruit)", "w2=ship"], await MeaningsAsync(db));
        Assert.Equal(0, (await store.FindDuplicateVocabularyGroupsAsync()).TotalGroupCount);
        var sent = JsonSerializer.Deserialize<SyncVocabularyKeepApart>(
            Assert.Single(await db.OutboxAsync(A)).Data, JsonSerializerOptions.Web)!;
        Assert.Equal(("Ai", "pear (fruit)"), (sent.DecidedBy, sent.Copies.Single(copy => copy.Id == "w1").Meaning));

        Assert.True(await store.UndoDuplicateDecisionAsync(Assert.Single(result.Applied).DecisionIds.Single()));
        Assert.Equal(["w1=pear", "w2=ship"], await MeaningsAsync(db));
    }

    [Fact]
    public async Task A_call_on_a_group_that_changed_since_the_AI_saw_it_is_refused_and_an_unsure_one_is_left()
    {
        using var db = new DeviceTestDatabase();
        await SeedTwoSensesAsync(db);
        var store = Store(db);
        var asked = await store.GetDuplicateGroupsForAiAsync();
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"NativeLanguageTerm\" = 'boat' WHERE \"Id\" = 'w2'");
        var sure = new VocabularyDuplicateAiCall("배", VocabularyDuplicateAiVerdict.SameWord,
            [new VocabularyDuplicateAiSet(["w1", "w2"], "pear", null)], 0.99, "same", null);
        var unsure = sure with { GroupId = "other", Confidence = 0.2 };

        var result = await store.ApplyDuplicateResolutionAsync(asked,
            [new VocabularyDuplicateAiResult(sure, AiTier.Fast), new VocabularyDuplicateAiResult(unsure, AiTier.Fast)]);

        Assert.Empty(result.Applied);
        Assert.Equal("Vocabulary_DuplicatesChangedSinceAi", Assert.Single(result.Refused).RefusalKey);
        Assert.Single(result.NeedsYou);
        Assert.Equal(2, (await store.GetAllVocabularyWordsAsync()).Count);
        Assert.Empty(await db.OutboxAsync(A));
    }
}
