using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Activities;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>
/// The vocabulary-driven activities' device stores (docs/nativeaot-phase2-plan.md, batch C) on a
/// real device database: what each query reads, what each write stores and queues, and that no
/// owner means no data and no write, and another learner's rows never show.
/// </summary>
public sealed class DeviceActivityStoresTests
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Other = DeviceTestDatabase.OwnerB;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static DeviceHistoryWriter History(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceHistoryWriter>.Instance);

    private static DeviceResourceStore Library(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, NullLogger<DeviceResourceStore>.Instance);

    private static DeviceActivityVocabulary Vocabulary(DeviceTestDatabase db) =>
        new(db.Databases, db.Scope, Library(db), NullLogger<DeviceActivityVocabulary>.Instance);

    // The activities record lookups through the shared repository; on the device it is batch B's.
    private static INativeLookupStore Lookups(DeviceTestDatabase db, TimeProvider? clock = null) =>
        new DeviceVocabularyLookupRepository(db.Databases, db.Scope, new DeviceLookupVocabularyWriter(Library(db)),
            NullLogger<SentenceStudio.Native.Device.Library.DeviceVocabularyLookupRepository>.Instance, clock);

    // ---- answer record ----

    [Fact]
    public async Task An_activity_answer_is_stored_once_and_queued_as_history()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var writer = new DeviceUserActivityWriter(History(db), NullLogger<DeviceUserActivityWriter>.Instance);
        var row = NativeUserActivity.Create(Owner, Activity.Clozure, "answer", 100);

        Assert.Equal(1, await writer.SaveAsync(row));
        Assert.Equal(1, await writer.SaveAsync(row));

        var stored = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"Activity\", \"Input\", \"Accuracy\", \"UserProfileId\" FROM \"UserActivity\"",
            r => (Activity: r.Str("Activity"), Input: r.Str("Input"), Accuracy: r.Double("Accuracy"), Owner: r.Str("UserProfileId"))));
        Assert.Equal(("Clozure", "answer", 100d, Owner), stored);
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.HistoryAdd, "UserActivity", row.Id), (queued.Kind, queued.Table, queued.Row));
    }

    [Fact]
    public async Task An_activity_answer_without_an_owner_or_for_another_learner_is_not_saved()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var writer = new DeviceUserActivityWriter(History(db), NullLogger<DeviceUserActivityWriter>.Instance);

        var unowned = NativeUserActivity.Create(Owner, Activity.Clozure, "x", 0);
        unowned.UserProfileId = string.Empty;
        Assert.Equal(-1, await writer.SaveAsync(unowned));
        Assert.Equal(-1, await writer.SaveAsync(NativeUserActivity.Create(Other, Activity.Clozure, "x", 0)));
        db.Scope.Owner = null;
        Assert.Equal(-1, await writer.SaveAsync(NativeUserActivity.Create(Owner, Activity.Clozure, "x", 0)));

        Assert.Empty(await db.OutboxAsync(Owner));
        Assert.Empty(await db.QueryAsync(Owner, "SELECT 1 FROM \"UserActivity\"", r => 1));
    }

    // ---- Word Association rounds ----

    [Fact]
    public async Task Word_association_rounds_give_the_owners_best_score_overall_and_since_a_time()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var store = new DeviceWordAssociationScoreStore(db.Databases, db.Scope, History(db),
            NullLogger<DeviceWordAssociationScoreStore>.Instance);
        var now = DateTime.UtcNow;
        Assert.Equal(0, await store.BestScoreAsync(Owner, null, default));

        await store.AddAsync(new WordAssociationScore { UserProfileId = Owner, RoundScore = 7, CreatedAt = now.AddDays(-10), UpdatedAt = now.AddDays(-10) }, default);
        await store.AddAsync(new WordAssociationScore { UserProfileId = Owner, RoundScore = 4, CreatedAt = now.AddDays(-1), UpdatedAt = now.AddDays(-1) }, default);

        Assert.Equal(7, await store.BestScoreAsync(Owner, null, default));
        Assert.Equal(4, await store.BestScoreAsync(Owner, now.AddDays(-2), default));
        Assert.Equal(0, await store.BestScoreAsync(Owner, now, default));
        Assert.Equal(2, (await db.OutboxAsync(Owner)).Count(q => q.Kind == SyncChangeKinds.HistoryAdd && q.Table == "WordAssociationScore"));
        // Another learner's rounds are never read, and no owner reads nothing.
        await db.ExecAsync(Owner,
            "INSERT INTO \"WordAssociationScore\" (\"Id\", \"UserProfileId\", \"RoundScore\", \"TotalClues\", \"WordCount\", \"CreatedAt\", \"UpdatedAt\") VALUES ('x', @other, 99, 1, 1, @now, @now)",
            ("@other", Other), ("@now", now));
        Assert.Equal(7, await store.BestScoreAsync(Owner, null, default));
        Assert.Equal(0, await store.BestScoreAsync(string.Empty, null, default));
    }

    [Fact]
    public async Task A_word_association_round_for_another_learner_is_refused()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var store = new DeviceWordAssociationScoreStore(db.Databases, db.Scope, History(db),
            NullLogger<DeviceWordAssociationScoreStore>.Instance);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.AddAsync(new WordAssociationScore { UserProfileId = Other, RoundScore = 3 }, default));
        Assert.Empty(await db.OutboxAsync(Owner));
    }

    // ---- owned words ----

    [Fact]
    public async Task Words_are_found_by_term_among_the_owners_words_only()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, "LearnerLed", "사과", "책");
        await db.ExecAsync(Owner,
            "UPDATE \"VocabularyWord\" SET \"NativeLanguageTerm\" = 'apple' WHERE \"Id\" = '사과'");
        // A word recorded to another learner, and one to no one, are not the owner's.
        await db.ExecAsync(Owner,
            "INSERT INTO \"VocabularyWord\" (\"Id\", \"CreatedAt\", \"UpdatedAt\", \"TargetLanguageTerm\", \"NativeLanguageTerm\", \"Language\", \"UserProfileId\") VALUES ('theirs', @now, @now, '사과', 'apple', 'Korean', @other), ('nobodys', @now, @now, '사과', 'apple', 'Korean', NULL)",
            ("@now", DateTime.UtcNow), ("@other", Other));
        var words = Vocabulary(db);

        Assert.Equal("사과", (await words.GetWordByTargetTermAsync(" 사과 ", Owner))!.Id);
        Assert.Equal("사과", (await words.GetWordByNativeTermAsync("apple", Owner))!.Id);
        Assert.Null(await words.GetWordByTargetTermAsync("없음", Owner));
        Assert.Null(await words.GetWordByTargetTermAsync("   ", Owner));
        // As the EF repository: no named owner means the signed-in learner, and with none nothing is read.
        Assert.Equal("사과", (await words.GetWordByTargetTermAsync("사과", string.Empty))!.Id);
        Assert.Null(await words.GetWordByTargetTermAsync("사과", Other));
        db.Scope.Owner = null;
        Assert.Null(await words.GetWordByTargetTermAsync("사과", string.Empty));
        Assert.Null(await words.GetWordByNativeTermAsync("apple", string.Empty));
    }

    [Fact]
    public async Task A_linked_word_comes_before_an_unlinked_one_with_the_same_term()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, "LearnerLed", "z-linked");
        await db.ExecAsync(Owner,
            "UPDATE \"VocabularyWord\" SET \"TargetLanguageTerm\" = '같다' WHERE \"Id\" = 'z-linked'");
        await db.ExecAsync(Owner,
            "INSERT INTO \"VocabularyWord\" (\"Id\", \"CreatedAt\", \"UpdatedAt\", \"TargetLanguageTerm\", \"Language\", \"UserProfileId\") VALUES ('a-unlinked', @now, @now, '같다', 'Korean', @owner)",
            ("@now", DateTime.UtcNow), ("@owner", Owner));

        Assert.Equal("z-linked", (await Vocabulary(db).GetWordByTargetTermAsync("같다", Owner))!.Id);
    }

    [Fact]
    public async Task Remembering_a_new_word_stores_it_and_its_link_and_queues_one_create()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, "LearnerLed", "existing");
        var resource = "resource-" + Owner[..8];
        var word = new VocabularyWord { TargetLanguageTerm = "  나무 ", NativeLanguageTerm = " tree " };

        var status = await Vocabulary(db).CreateAndAttachOwnedVocabularyAsync(resource, word, "Korean", Owner);

        Assert.Equal(ResourceVocabularyWriteStatus.Success, status);
        var stored = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"Id\", \"UserProfileId\", \"TargetLanguageTerm\", \"NativeLanguageTerm\", \"Language\" FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = '나무'",
            r => (Id: r.Str("Id"), Owner: r.Str("UserProfileId"), Target: r.Str("TargetLanguageTerm"), Native: r.Str("NativeLanguageTerm"), Language: r.Str("Language"))));
        Assert.Equal((Owner, "나무", "tree", "Korean"), (stored.Owner, stored.Target, stored.Native, stored.Language));
        Assert.Equal(word.Id, stored.Id);
        var link = Assert.Single(await db.QueryAsync(Owner,
            "SELECT \"Id\" FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @word", r => r.Str("Id"), ("@word", stored.Id)));
        Assert.Equal(SyncIds.ResourceLink(resource, stored.Id), link);
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.VocabularyCreate, "VocabularyWord", stored.Id), (queued.Kind, queued.Table, queued.Row));
        var create = JsonSerializer.Deserialize<SyncVocabularyCreate>(queued.Data, Web)!;
        Assert.Equal([resource], create.ResourceIds);
        Assert.Equal("나무", create.Fields.GetProperty("TargetLanguageTerm").GetString());

        // The same word again is already in the resource: nothing more is stored or queued.
        Assert.Equal(ResourceVocabularyWriteStatus.AlreadyPresent,
            await Vocabulary(db).CreateAndAttachOwnedVocabularyAsync(resource, new VocabularyWord { TargetLanguageTerm = "나무" }, "Korean", Owner));
        Assert.Single(await db.OutboxAsync(Owner));
    }

    [Fact]
    public async Task Remembering_a_word_the_owner_already_has_links_it_without_a_second_word()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, "LearnerLed", "word-1");
        await db.ExecAsync(Owner,
            "UPDATE \"VocabularyWord\" SET \"TargetLanguageTerm\" = '책' WHERE \"Id\" = 'word-1'");
        await db.ExecAsync(Owner,
            "INSERT INTO \"LearningResource\" (\"Id\", \"IsSmartResource\", \"CreatedAt\", \"UpdatedAt\", \"UserProfileId\", \"Title\", \"Language\") VALUES ('second', 0, @now, @now, @owner, 'Second', 'Korean')",
            ("@now", DateTime.UtcNow), ("@owner", Owner));

        var status = await Vocabulary(db).CreateAndAttachOwnedVocabularyAsync(
            "second", new VocabularyWord { TargetLanguageTerm = "책", NativeLanguageTerm = "book" }, "Korean", Owner);

        Assert.Equal(ResourceVocabularyWriteStatus.Success, status);
        Assert.Equal(1, (await db.QueryAsync(Owner, "SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = '책'", r => r.GetInt32(0))).Single());
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal(SyncChangeKinds.ResourceLink, queued.Kind);
        var links = JsonSerializer.Deserialize<SyncResourceLinks>(queued.Data, Web)!;
        Assert.Equal("second", links.ResourceId);
        Assert.Equal(["word-1"], links.WordIds);
    }

    [Fact]
    public async Task Remembering_a_word_is_refused_for_another_learners_smart_or_missing_resources_and_when_signed_out()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, "LearnerLed", "w");
        var now = DateTime.UtcNow;
        await db.ExecAsync(Owner,
            "INSERT INTO \"LearningResource\" (\"Id\", \"IsSmartResource\", \"CreatedAt\", \"UpdatedAt\", \"UserProfileId\", \"Title\", \"Language\") VALUES ('smart', 1, @now, @now, @owner, 'Smart', 'Korean'), ('theirs', 0, @now, @now, @other, 'Theirs', 'Korean')",
            ("@now", now), ("@owner", Owner), ("@other", Other));
        var words = Vocabulary(db);
        VocabularyWord New() => new() { TargetLanguageTerm = "새" };

        Assert.Equal(ResourceVocabularyWriteStatus.SmartReadOnly, await words.CreateAndAttachOwnedVocabularyAsync("smart", New(), "Korean", Owner));
        Assert.Equal(ResourceVocabularyWriteStatus.NotFoundOrForbidden, await words.CreateAndAttachOwnedVocabularyAsync("theirs", New(), "Korean", Owner));
        Assert.Equal(ResourceVocabularyWriteStatus.NotFoundOrForbidden, await words.CreateAndAttachOwnedVocabularyAsync("nowhere", New(), "Korean", Owner));
        Assert.Equal(ResourceVocabularyWriteStatus.Invalid, await words.CreateAndAttachOwnedVocabularyAsync("resource-" + Owner[..8], New(), "Japanese", Owner));
        Assert.Equal(ResourceVocabularyWriteStatus.Invalid, await words.CreateAndAttachOwnedVocabularyAsync("resource-" + Owner[..8], new VocabularyWord { TargetLanguageTerm = " " }, "Korean", Owner));
        Assert.Equal(ResourceVocabularyWriteStatus.NotFoundOrForbidden, await words.CreateAndAttachOwnedVocabularyAsync("resource-" + Owner[..8], New(), "Korean", Other));
        Assert.Equal(ResourceVocabularyWriteStatus.NotFoundOrForbidden, await words.CreateAndAttachOwnedVocabularyAsync("resource-" + Owner[..8], New(), "Korean", string.Empty));
        db.Scope.Owner = null;
        Assert.Equal(ResourceVocabularyWriteStatus.NotFoundOrForbidden, await words.CreateAndAttachOwnedVocabularyAsync("resource-" + Owner[..8], New(), "Korean", Owner));

        Assert.Empty(await db.OutboxAsync(Owner));
        Assert.Empty(await db.QueryAsync(Owner, "SELECT 1 FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = '새'", r => 1));
    }

    // ---- lookups ----

    [Fact]
    public async Task A_lookup_is_recorded_once_per_text_and_a_repeat_updates_it()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner, "LearnerLed", "w");
        var resource = "resource-" + Owner[..8];
        var first = new FixedClock(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));

        var status = await Lookups(db, first).RecordAsync(Owner, new VocabularyLookupEntry(
            "  사과 ", "apple", VocabularyLookupOrigin.OwnedTargetTerm, VocabularyLookupActivity.Reading, resource));
        Assert.Equal(VocabularyLookupRecordStatus.Recorded, status);

        first.Now = first.Now.AddHours(2);
        Assert.Equal(VocabularyLookupRecordStatus.Recorded, await Lookups(db, first).RecordAsync(Owner,
            new VocabularyLookupEntry("사과", "an apple", VocabularyLookupOrigin.OwnedTargetTerm, VocabularyLookupActivity.Writing)));

        var row = Assert.Single(await db.QueryAsync(Owner, "SELECT * FROM \"VocabularyLookup\"", r => (
            Id: r.Str("Id"), Text: r.Str("Text"), Translation: r.Str("Translation"), Language: r.Str("Language"),
            Direction: r.Str("Direction"), Activity: r.Str("Activity"), Resource: r.StrOrNull("ResourceId"),
            First: r.Time("FirstLookedUpAt"), Last: r.Time("LastLookedUpAt"))));
        Assert.Equal(SyncIds.VocabularyLookup(Owner, "Korean", VocabularyLookupDirection.ToNative, "사과"), row.Id);
        Assert.Equal(("사과", "an apple", "Korean", "ToNative", VocabularyLookupActivity.Writing, (string?)null),
            (row.Text, row.Translation, row.Language, row.Direction, row.Activity, row.Resource));
        Assert.Equal(new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc), row.First);
        Assert.Equal(new DateTime(2026, 12, 19, 11, 0, 0, DateTimeKind.Utc), row.Last);

        var queued = await db.OutboxAsync(Owner);
        Assert.Equal(2, queued.Count);
        Assert.All(queued, q => Assert.Equal((SyncChangeKinds.RowUpsert, "VocabularyLookup", row.Id), (q.Kind, q.Table, q.Row)));
        var newRow = JsonDocument.Parse(queued[0].Data).RootElement.GetProperty("fields");
        foreach (var column in new[] { "Text", "Translation", "Language", "Direction", "Activity", "FirstLookedUpAt", "LastLookedUpAt" })
            Assert.True(newRow.TryGetProperty(column, out _), column);
        Assert.Equal("ToNative", newRow.GetProperty("Direction").GetString());
    }

    [Fact]
    public async Task A_lookup_is_not_recorded_without_the_signed_in_owner_a_direction_or_text()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var recorder = Lookups(db);
        var entry = new VocabularyLookupEntry("사과", "apple", VocabularyLookupOrigin.OwnedTargetTerm, VocabularyLookupActivity.Reading);

        Assert.Equal(VocabularyLookupRecordStatus.Refused, await recorder.RecordAsync(Other, entry));
        Assert.Equal(VocabularyLookupRecordStatus.Refused, await recorder.RecordAsync(string.Empty, entry));
        Assert.Equal(VocabularyLookupRecordStatus.Invalid, await recorder.RecordAsync(Owner, entry with { Text = " " }));
        Assert.Equal(VocabularyLookupRecordStatus.Invalid, await recorder.RecordAsync(Owner, entry with { Translation = "" }));
        // An English translation of a non-English learner has no known direction.
        await db.ExecAsync(Owner, "UPDATE \"UserProfile\" SET \"NativeLanguage\" = 'Spanish'");
        Assert.Equal(VocabularyLookupRecordStatus.DirectionUnknown, await recorder.RecordAsync(Owner,
            entry with { Origin = VocabularyLookupOrigin.TranslatedToEnglish }));
        db.Scope.Owner = null;
        Assert.Equal(VocabularyLookupRecordStatus.Refused, await recorder.RecordAsync(Owner, entry));

        Assert.Empty(await db.OutboxAsync(Owner));
        Assert.Empty(await db.QueryAsync(Owner, "SELECT 1 FROM \"VocabularyLookup\"", r => 1));
    }

    [Fact]
    public async Task A_lookup_naming_a_resource_that_is_not_the_owners_is_recorded_without_it()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        await db.ExecAsync(Owner,
            "INSERT INTO \"LearningResource\" (\"Id\", \"IsSmartResource\", \"CreatedAt\", \"UpdatedAt\", \"UserProfileId\", \"Title\", \"Language\") VALUES ('theirs', 0, @now, @now, @other, 'Theirs', 'Korean')",
            ("@now", DateTime.UtcNow), ("@other", Other));

        Assert.Equal(VocabularyLookupRecordStatus.Recorded, await Lookups(db).RecordAsync(Owner, new VocabularyLookupEntry(
            "물", "water", VocabularyLookupOrigin.OwnedTargetTerm, VocabularyLookupActivity.Reading, "theirs")));

        Assert.Null(Assert.Single(await db.QueryAsync(Owner, "SELECT \"ResourceId\" FROM \"VocabularyLookup\"", r => r.StrOrNull("ResourceId"))));
    }

    // ---- scene gallery ----

    [Fact]
    public async Task The_scene_gallery_lists_adds_and_removes_only_the_owners_images()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        await db.ExecAsync(Owner,
            "INSERT INTO \"SceneImage\" (\"Id\", \"Url\", \"IsSelected\", \"UserProfileId\") VALUES ('theirs', 'https://x.invalid/t', 0, @other), ('old', 'https://x.invalid/o', 0, NULL)",
            ("@other", Other));
        var rows = new DeviceSceneImageRows(db.Databases, db.Scope, NullLogger<DeviceSceneImageRows>.Instance);

        var saved = await rows.AddAsync(Owner, new SceneImage { Url = "https://x.invalid/a", Description = "A park" }, default);
        Assert.Equal(Owner, saved.UserProfileId);

        // The owner's images and those saved before images had an owner; never another learner's.
        Assert.Equal(new[] { "old", saved.Id }.Order(), (await rows.ListAsync(Owner, default)).Select(i => i.Id).Order());
        Assert.Equal("A park", (await rows.ListAsync(Owner, default)).Single(i => i.Id == saved.Id).Description);
        Assert.Empty(await rows.ListAsync(string.Empty, default));

        // Another learner's image cannot be removed, nor anything when the owner has gone.
        Assert.Empty(await rows.DeleteAsync(Owner, ["theirs"], () => true, default));
        Assert.Empty(await rows.DeleteAsync(Owner, [saved.Id], () => false, default));
        Assert.Equal(2, (await rows.ListAsync(Owner, default)).Count);
        var removed = await rows.DeleteAsync(Owner, [saved.Id, "theirs"], () => true, default);
        Assert.Equal([saved.Id], removed.Select(i => i.Id));
        Assert.Equal(["old"], (await rows.ListAsync(Owner, default)).Select(i => i.Id));
        Assert.Equal(1, (await db.QueryAsync(Owner, "SELECT COUNT(*) FROM \"SceneImage\" WHERE \"Id\" = 'theirs'", r => r.GetInt32(0))).Single());

        // Adding a link image is local (no write rule for scene image rows); removing the owner's
        // image is queued for the server (sceneImage.delete), and only the owner's.
        var queued = Assert.Single(await db.OutboxAsync(Owner));
        Assert.Equal((SentenceStudio.Contracts.Sync.SyncChangeKinds.SceneImageDelete, "SceneImage", saved.Id),
            (queued.Kind, queued.Table, queued.Row));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => rows.AddAsync(Other, new SceneImage { Url = "https://x.invalid/b" }, default));
    }

    // ---- conversation scenarios ----

    [Fact]
    public async Task Conversation_scenarios_are_the_built_ins_seeded_once_and_the_owners_own()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(Owner);
        var now = DateTime.UtcNow;
        await db.ExecAsync(Owner, "INSERT INTO \"UserProfile\" (\"Id\", \"Name\", \"NativeLanguage\", \"TargetLanguage\", \"PreferredSessionMinutes\", \"CreatedAt\", \"LearningMode\") VALUES (@other, 'Other', 'English', 'Korean', 20, @now, 'LearnerLed')", ("@other", Other), ("@now", now));
        await db.ExecAsync(Owner,
            """
            INSERT INTO "ConversationScenario" ("Id", "Name", "PersonaName", "PersonaDescription", "SituationDescription", "ConversationType", "IsPredefined", "CreatedAt", "UpdatedAt", "UserProfileId")
            VALUES ('mine', 'Aardvark', 'P', 'd', 's', 0, 0, @now, @now, @owner), ('theirs', 'Zebra', 'P', 'd', 's', 0, 0, @now, @now, @other)
            """, ("@now", now), ("@owner", Owner), ("@other", Other));
        var scenarios = new DeviceConversationScenarios(db.Databases, db.Scope, ActiveOwner(db),
            NullLogger<DeviceConversationScenarios>.Instance);

        var all = await scenarios.GetAllAsync(Owner, default);
        var again = await scenarios.GetAllAsync(Owner, default);

        var builtIns = ScenarioService.PredefinedScenarios();
        Assert.Equal(builtIns.Select(s => s.Id).Order(), all.Where(s => s.IsPredefined).Select(s => s.Id).Order());
        Assert.Equal(builtIns.Length + 1, all.Count);
        Assert.Equal(all.Select(s => s.Id), again.Select(s => s.Id));
        Assert.Equal("mine", all[^1].Id);
        Assert.DoesNotContain(all, s => s.Id == "theirs");
        Assert.All(all.Where(s => s.IsPredefined), s => Assert.Null(s.UserProfileId));
        var first = all.Single(s => s.Id == SyncIds.BuiltInScenario("First Meeting"));
        Assert.Equal(("첫 만남", ConversationType.OpenEnded), (first.NameKorean, first.ConversationType));
        // Built-ins never sync: nothing is queued.
        Assert.Empty(await db.OutboxAsync(Owner));

        Assert.Empty(await scenarios.GetAllAsync(Other, default));
        Assert.Empty(await scenarios.GetAllAsync(string.Empty, default));
    }

    private static NativeActivityOwner ActiveOwner(DeviceTestDatabase db)
    {
        var scope = new SentenceStudio.Services.DeviceUserScopeProvider();
        scope.SetActiveUser(db.Scope.Owner);
        var preferences = new NativeSliceFixture.ScratchPreferences();
        preferences.Set(ActiveProfile.PreferenceKey, db.Scope.Owner ?? string.Empty);
        return new NativeActivityOwner(scope, preferences);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
