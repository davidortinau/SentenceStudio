using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>
/// The resource and vocabulary calls the shared Razor pages make (<see cref="ILearningResourceAppStore"/>),
/// answered by the device data layer on a real SQLite file for MAUI: owner-scoped, smart lists
/// left to the server, a deleted word hidden with its history kept, each write queued as its
/// sync change.
/// </summary>
public sealed class DeviceLearningResourceAppStoreTests
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private const string Resource = "resource-11111111";

    private static ILearningResourceAppStore Store(DeviceTestDatabase db) =>
        new DeviceLearningResourceStore(db.Databases, db.Scope, NullLogger<DeviceLearningResourceStore>.Instance);

    private static Task<List<string>> KindsAsync(DeviceTestDatabase db) =>
        db.OutboxAsync(A).ContinueWith(task => task.Result.Select(change => change.Kind).ToList());

    private static Task AddSmartListAsync(DeviceTestDatabase db, string id) =>
        db.ExecAsync(A,
            """
            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language")
            VALUES (@id, 1, @now, @now, @owner, 'Due', 'Korean')
            """, ("@id", id), ("@now", DateTime.UtcNow), ("@owner", A));

    [Fact]
    public async Task Nobody_signed_in_reads_nothing_and_writes_nothing()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교");
        db.Scope.Owner = null;
        var store = Store(db);

        Assert.Empty(await store.GetAllResourcesLightweightAsync());
        Assert.Empty(await store.GetAllVocabularyWordsAsync());
        Assert.Equal(-1, await store.SaveWordAsync(new VocabularyWord { TargetLanguageTerm = "x", NativeLanguageTerm = "y" }));
        Assert.Equal(string.Empty, await store.SaveResourceAsync(new LearningResource { Title = "T" }));
        Assert.Equal(VocabularyWordDeleteResult.NotFound, await store.DeleteVocabularyWordAsync("학교"));
        db.Scope.Owner = A;
        Assert.Empty(await db.OutboxAsync(A));
        Assert.Single(await store.GetAllVocabularyWordsAsync());
    }

    [Fact]
    public async Task Another_learner_is_refused_even_when_named()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var store = Store(db);

        Assert.Empty(await store.GetAllResourcesLightweightAsync(userProfileId: B));
        Assert.Null(await store.GetVocabularyWordForLearnerAsync("학교", B));
        Assert.False(await store.AddVocabularyToResourceAsync(Resource, "학교", B));
        Assert.Empty(await db.OutboxAsync(A));
    }

    [Fact]
    public async Task A_new_resource_with_listed_words_is_one_resource_create_and_an_edit_is_a_row_upsert_and_a_link()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        var store = Store(db);

        var resource = new LearningResource
        {
            Title = "AOT or Bust", Language = "Korean", MediaType = "Vocabulary List",
            Vocabulary = [new VocabularyWord { Id = "학교" }],
        };
        var id = await store.SaveResourceAsync(resource);
        Assert.NotEmpty(id);
        Assert.Equal(["학교"], (await store.GetResourceAsync(id))!.Vocabulary.Select(word => word.Id));

        resource.Title = "AOT or Bust 2";
        resource.Vocabulary = [new VocabularyWord { Id = "교회" }];
        Assert.Equal(id, await store.SaveResourceAsync(resource));
        var saved = (await store.GetResourceAsync(id))!;
        Assert.Equal("AOT or Bust 2", saved.Title);
        Assert.Equal(["교회", "학교"], saved.Vocabulary.Select(word => word.Id).Order());
        Assert.Equal([SyncChangeKinds.ResourceCreate, SyncChangeKinds.RowUpsert, SyncChangeKinds.ResourceLink],
            await KindsAsync(db));

        // A word that is not the learner's is refused, and nothing is queued.
        resource.Vocabulary = [new VocabularyWord { Id = "nobodys" }];
        Assert.Equal(string.Empty, await store.SaveResourceAsync(resource));
        Assert.Equal(3, (await db.OutboxAsync(A)).Count);
    }

    [Fact]
    public async Task Smart_lists_are_never_written_on_the_device()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교");
        await AddSmartListAsync(db, "smart");
        var store = Store(db);
        var smart = (await store.GetResourceAsync("smart"))!;

        Assert.False(await store.AddVocabularyToResourceAsync("smart", "학교"));
        Assert.False(await store.BulkAssociateWordsWithResourceAsync("smart", ["학교"]));
        Assert.Equal(string.Empty, await store.SaveResourceAsync(smart));
        Assert.Equal(0, await store.DeleteResourceAsync(smart));
        Assert.NotNull(await store.GetResourceAsync("smart"));
        Assert.Empty(await db.OutboxAsync(A));
        // Smart lists come first, as on the server.
        Assert.Equal("smart", (await store.GetAllResourcesLightweightAsync())[0].Id);
    }

    [Fact]
    public async Task Links_add_and_remove_with_their_change_kinds_and_a_resource_delete_keeps_its_words()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        var store = Store(db);

        Assert.True(await store.RemoveVocabularyFromResourceAsync(Resource, "교회"));
        // Taken out of its only resource, it is in My Words (DeviceMyWordsTests).
        Assert.Empty(await store.GetOrphanedVocabularyWordsAsync());
        Assert.True(await store.AddVocabularyToResourceAsync(Resource, "교회"));
        Assert.False(await store.AddVocabularyToResourceAsync(Resource, "교회"));
        Assert.Empty(await store.GetOrphanedVocabularyWordsAsync());

        Assert.Equal(1, await store.DeleteResourceAsync(new LearningResource { Id = Resource }));
        Assert.Null(await store.GetResourceAsync(Resource));
        Assert.Equal(2, (await store.GetAllVocabularyWordsAsync()).Count);
        Assert.Equal([SyncChangeKinds.ResourceUnlink, SyncChangeKinds.ResourceCreate, SyncChangeKinds.ResourceLink,
                SyncChangeKinds.ResourceDelete, SyncChangeKinds.ResourceCreate],
            await KindsAsync(db));
    }

    [Fact]
    public async Task A_word_made_in_a_resource_is_created_there_and_a_repeat_is_already_present()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var store = Store(db);

        Assert.Equal(ResourceVocabularyWriteStatus.Success, await store.CreateAndAttachOwnedVocabularyAsync(
            Resource, new VocabularyWord { TargetLanguageTerm = " 교회 ", NativeLanguageTerm = "church" }, "Korean", A));
        Assert.Equal(ResourceVocabularyWriteStatus.AlreadyPresent, await store.CreateAndAttachOwnedVocabularyAsync(
            Resource, new VocabularyWord { TargetLanguageTerm = "교회" }, "Korean", A));
        Assert.Equal(ResourceVocabularyWriteStatus.Invalid, await store.CreateAndAttachOwnedVocabularyAsync(
            Resource, new VocabularyWord { TargetLanguageTerm = "집" }, "Japanese", A));
        var made = (await store.GetWordByTargetTermAsync("교회"))!;
        Assert.Equal(A, made.UserProfileId);
        Assert.Equal([Resource], (await store.GetResourcesForVocabularyWordAsync(made.Id)).Select(r => r.Id));
        Assert.Equal([SyncChangeKinds.VocabularyCreate], await KindsAsync(db));
    }

    [Fact]
    public async Task A_new_resource_with_new_words_is_one_resource_create()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Store(db);
        var resource = new LearningResource { Id = Guid.NewGuid().ToString(), Title = "Import", Language = "Korean" };
        VocabularyWord[] words =
        [
            new() { Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "하교", NativeLanguageTerm = "leaving school" },
            new() { Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "교회", NativeLanguageTerm = "church" },
        ];

        var created = await store.CreateOwnedResourceWithVocabularyAsync(resource, words, A);
        Assert.Equal(ResourceCreationStatus.Success, created.Status);
        Assert.Equal(2, (await store.GetResourceAsync(resource.Id))!.Vocabulary.Count);
        Assert.Equal(ResourceCreationStatus.AlreadyExists,
            (await store.CreateOwnedResourceWithVocabularyAsync(resource, [], A)).Status);
        Assert.Equal([SyncChangeKinds.ResourceCreate], await KindsAsync(db));
    }

    [Fact]
    public async Task Words_imported_into_a_new_resource_are_found_by_the_language_filtered_search_of_another()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Store(db);
        var other = new LearningResource { Id = Guid.NewGuid().ToString(), Title = "Other Spanish", Language = "Spanish" };
        Assert.Equal(ResourceCreationStatus.Success,
            (await store.CreateOwnedResourceWithVocabularyAsync(other, [], A)).Status);
        var imported = new LearningResource { Id = Guid.NewGuid().ToString(), Title = "Imported Spanish", Language = "Spanish" };
        var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "manzana", NativeLanguageTerm = "apple" };

        Assert.Equal(ResourceCreationStatus.Success,
            (await store.CreateOwnedResourceWithVocabularyAsync(imported, [word], A)).Status);

        var found = await store.SearchVocabularyWordsForResourceAsync("manz", "Spanish", other.Id);
        Assert.Equal([word.Id], found.Select(w => w.Id));
    }

    [Fact]
    public async Task A_word_save_creates_then_updates_only_the_changed_fields()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A);
        var store = Store(db);
        var word = new VocabularyWord { TargetLanguageTerm = "학교", NativeLanguageTerm = "school", Language = "Korean" };

        Assert.Equal(VocabularyWordSaveResult.Saved, await store.SaveLearnersVocabularyWordAsync(word, A));
        word.NativeLanguageTerm = "a school";
        Assert.Equal(1, await store.SaveWordAsync(word));
        Assert.Equal(1, await store.SaveWordAsync(word));
        Assert.Equal(VocabularyWordTermsUpdateResult.Updated,
            await store.UpdateVocabularyWordTermsAsync(word.Id, "학교!", "school!"));
        var stored = (await store.GetVocabularyWordForLearnerAsync(word.Id, A))!;
        Assert.Equal(("학교!", "school!"), (stored.TargetLanguageTerm, stored.NativeLanguageTerm));

        var changes = await db.OutboxAsync(A);
        Assert.Equal([SyncChangeKinds.VocabularyCreate, SyncChangeKinds.VocabularyUpdate, SyncChangeKinds.VocabularyUpdate],
            changes.Select(change => change.Kind));
        Assert.Contains("NativeLanguageTerm", changes[1].Data);
        Assert.DoesNotContain("Lemma", changes[1].Data);
        Assert.Equal(VocabularyWordTermsUpdateResult.NotLearnersOwn,
            await store.UpdateVocabularyWordTermsAsync("nobodys", "a", "b"));
    }

    [Fact]
    public async Task A_deleted_word_leaves_this_device_with_its_progress_and_its_answers_stay()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        var now = DateTime.UtcNow;
        await db.ExecAsync(A,
            """
            INSERT INTO "VocabularyProgress" ("Id", "UserId", "VocabularyWordId", "CreatedAt", "UpdatedAt", "FirstSeenAt", "LastPracticedAt", "ApplicationAttempts", "ApplicationCorrect", "CorrectAttempts", "CurrentPhase", "CurrentStreak", "EaseFactor", "ExposureCount", "IsCompleted", "IsPromoted", "IsUserDeclared", "MasteryScore", "MultipleChoiceCorrect", "ProductionAttempts", "ProductionCorrect", "ProductionInStreak", "RecognitionAttempts", "RecognitionCorrect", "ReviewInterval", "TextEntryCorrect", "TotalAttempts", "VerificationState")
            VALUES ('p1', @owner, '학교', @now, @now, @now, @now, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            """, ("@owner", A), ("@now", now));
        await db.ExecAsync(A,
            """
            INSERT INTO "VocabularyLearningContext" ("Id", "VocabularyProgressId", "Activity", "InputMode", "WasCorrect",
                "DifficultyScore", "ResponseTimeMs", "LearnedAt", "CorrectAnswersInContext", "CreatedAt", "UpdatedAt")
            VALUES ('answer-1', 'p1', 'VocabularyQuiz', 'Text', 1, 0, 0, @now, 0, @now, @now)
            """, ("@now", now));
        var store = Store(db);

        Assert.Equal(VocabularyWordDeleteResult.Deleted, await store.DeleteVocabularyWordAsync("학교"));
        Assert.Equal(new VocabularyBulkDeleteResult(1, 0, 0, 1, 0),
            await store.BulkDeleteVocabularyWordsAsync(["교회", "학교"]));
        Assert.Empty(await store.GetAllVocabularyWordsAsync());
        // The server keeps the progress, hidden, and never sends it again; the answer is history.
        Assert.Empty(await db.QueryAsync(A, "SELECT \"Id\" FROM \"VocabularyProgress\" WHERE \"Id\" = 'p1'", r => r.Str("Id")));
        Assert.Single(await db.QueryAsync(A, "SELECT \"Id\" FROM \"VocabularyLearningContext\"", r => r.Str("Id")));
        Assert.Equal([SyncChangeKinds.VocabularyDelete, SyncChangeKinds.VocabularyDelete], await KindsAsync(db));
    }

    [Fact]
    public async Task Bulk_edits_change_only_the_learners_words_and_queue_one_update_each()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        var store = Store(db);

        Assert.Equal(2, await store.BulkAddTagsAsync(["학교", "교회", "nobodys"], ["place", " place "]));
        Assert.Equal(0, await store.BulkAddTagsAsync(["학교"], ["PLACE"]));
        Assert.Equal(2, await store.BulkUpdateLemmasAsync(new() { ["학교"] = "학교", ["교회"] = "교회", ["nobodys"] = "x" }));
        Assert.Equal(1, await store.BulkSetLanguageAsync(["학교"], "Japanese"));
        Assert.Equal("place", (await store.GetVocabularyWordForLearnerAsync("교회", A))!.Tags);
        Assert.All(await db.OutboxAsync(A), change => Assert.Equal(SyncChangeKinds.VocabularyUpdate, change.Kind));
    }

    [Fact]
    public async Task Phrase_parts_are_the_learners_words_and_queued_as_set_parts()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교에", "학교", "에");
        var store = Store(db);

        Assert.True(await store.SetPhraseConstituentsForLearnerAsync("학교에", ["학교", "에", "nobodys"], A));
        Assert.Equal(["에", "학교"], (await db.QueryAsync(A,
            "SELECT \"ConstituentWordId\" FROM \"PhraseConstituent\" WHERE \"PhraseWordId\" = '학교에' ORDER BY 1",
            r => r.Str("ConstituentWordId"))));
        Assert.True(await store.SetPhraseConstituentsForLearnerAsync("학교에", ["학교"], A));
        Assert.False(await store.SetPhraseConstituentsForLearnerAsync("nobodys", ["학교"], A));
        var changes = await db.OutboxAsync(A);
        Assert.Equal([SyncChangeKinds.PhraseSetParts, SyncChangeKinds.PhraseSetParts], changes.Select(c => c.Kind));
        Assert.DoesNotContain("nobodys", changes[0].Data);
    }

    [Fact]
    public async Task Duplicates_scan_and_merge_queue_one_vocabulary_merge()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "w1", "w2");
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"TargetLanguageTerm\" = '학교', \"NativeLanguageTerm\" = 'school'");
        var store = Store(db);

        var scan = await store.FindDuplicateVocabularyGroupsAsync();
        Assert.Equal(1, scan.TotalGroupCount);
        var merged = await store.MergeSafeDuplicateGroupsAsync();
        Assert.Equal((1, 1), (merged.MergedGroups, merged.RemovedCopies));
        Assert.Single(await store.GetAllVocabularyWordsAsync());
        Assert.Contains(SyncChangeKinds.VocabularyMerge, await KindsAsync(db));
        Assert.Equal(0, (await store.FindDuplicateVocabularyGroupsAsync()).TotalGroupCount);
        Assert.False(await store.UndoDuplicateDecisionAsync("any"));
        Assert.Empty(await store.GetStandingDuplicateDecisionsAsync());
    }

    [Fact]
    public async Task Reads_find_words_and_resources_the_way_the_pages_ask()
    {
        using var db = new DeviceTestDatabase();
        await db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        await db.ExecAsync(A, "UPDATE \"VocabularyWord\" SET \"NativeLanguageTerm\" = 'church' WHERE \"Id\" = '교회'");
        await db.ExecAsync(A,
            """
            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language", "Tags")
            VALUES ('other', 0, @now, @now, @owner, 'Empty', 'Korean', 'starter,vocabulary')
            """, ("@now", DateTime.UtcNow), ("@owner", A));
        var store = Store(db);

        Assert.Equal("교회", (await store.GetWordByNativeTermAsync("church"))!.Id);
        Assert.Equal("교회", (await store.FindDuplicateVocabularyWordAsync(" 교회 ", "church"))!.Id);
        Assert.True(await store.StarterResourceExistsAsync("Korean"));
        Assert.False(await store.StarterResourceExistsAsync("Japanese"));
        Assert.Equal(["Empty"], (await store.SearchResourcesAsync("Emp")).Select(r => r.Title));
        Assert.Equal(["교회", "학교"], (await store.SearchVocabularyWordsForResourceAsync("", "Korean", "other"))
            .Select(word => word.Id).Order());
        Assert.Equal("Korean", await store.GetTargetLanguageAsync());
        Assert.Equal(["Empty"], (await store.GetAllResourcesLightweightAsync(filterLanguages: ["Korean"]))
            .Where(r => r.Id == "other").Select(r => r.Title));
    }
}
