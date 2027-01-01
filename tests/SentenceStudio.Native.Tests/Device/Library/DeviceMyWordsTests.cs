using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Progress;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>
/// Every word is in at least one resource (docs/sync-contract.md, "My Words"), on real device
/// databases: what the native Library and the shared pages' store do when a word would be left in none.
/// </summary>
public sealed class DeviceMyWordsTests : IDisposable
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private const string Resource = "resource-11111111";
    private static readonly string Korean = SyncIds.MyWords(A, "Korean");
    private static readonly string German = SyncIds.MyWords(A, "German");

    private readonly DeviceTestDatabase _db = new();
    private readonly DeviceResourceStore _library;
    private readonly DeviceLearningResourceStore _pages;
    private readonly DeviceVocabularyProgressStore _progress;

    public DeviceMyWordsTests()
    {
        _library = new DeviceResourceStore(_db.Databases, _db.Scope, NullLogger<DeviceResourceStore>.Instance);
        _pages = new DeviceLearningResourceStore(_db.Databases, _db.Scope, NullLogger<DeviceLearningResourceStore>.Instance);
        _progress = new DeviceVocabularyProgressStore(_db.Databases, _db.Scope,
            () => new PlanDateContext(TimeZoneInfo.Utc), NullLogger<DeviceVocabularyProgressStore>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private async Task<string> AddWordAsync(string term, string? language, params string[] resources)
    {
        var made = await _library.CreateOwnedVocabularyAsync(_db.Scope.Owner!, new NativeVocabularyEditDraft(string.Empty,
            default, term, "meaning of " + term, null, language, null, null, null, LexicalUnitType.Word, resources), default);
        Assert.Equal(NativeVocabularySaveStatus.Saved, made.Status);
        return made.WordId!;
    }

    private Task<List<string>> ResourcesOfAsync(string word, string owner = A) => _db.QueryAsync(owner,
        "SELECT \"ResourceId\" FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @w ORDER BY \"ResourceId\"",
        r => r.Str("ResourceId"), ("@w", word));

    private async Task<NativeVocabularySaveStatus> SaveAsync(string word, Func<NativeVocabularyEditDraft, NativeVocabularyEditDraft> edit) =>
        await _library.SaveOwnedVocabularyAsync(A, edit((await _library.GetOwnedVocabularyAsync(A, word, default))!.Draft), default);

    [Fact]
    public async Task A_word_added_with_no_resource_goes_into_its_languages_list_and_the_plan_reaches_it()
    {
        await _db.SeedLearnerAsync(A);

        var word = await AddWordAsync("사과", "Korean");
        var second = await AddWordAsync("배", null);
        var german = await AddWordAsync("Brot", "german");

        Assert.Equal([Korean], await ResourcesOfAsync(word));
        // No language of its own: the learner's target language.
        Assert.Equal([Korean], await ResourcesOfAsync(second));
        Assert.Equal([German], await ResourcesOfAsync(german));
        var lists = await _pages.GetAllResourcesLightweightAsync();
        Assert.Equal(["German", "Korean"], lists.Select(list => list.Language!).Order());
        Assert.All(lists, list =>
        {
            Assert.Equal(("My Words", "my-words", "Vocabulary List", false),
                (list.Title, list.Tags, list.MediaType, list.IsSmartResource));
        });

        Assert.Equal(2, (await _progress.GetVocabSummaryCountsAsync()).New);
        var answers = new DeviceVocabularyProgressService(_db.Databases, _db.Scope,
            NullLogger<DeviceVocabularyProgressService>.Instance);
        foreach (var id in new[] { word, second, german })
            await answers.RecordAttemptAsync(new VocabularyAttempt
            {
                VocabularyWordId = id, UserId = A, Activity = "VocabularyQuiz", InputMode = "Text", WasCorrect = true,
                DifficultyWeight = 1f, ContextType = "Isolated", UserInput = id, ExpectedAnswer = id, ResponseTimeMs = 900,
            });
        await _db.ExecAsync(A, "UPDATE \"VocabularyProgress\" SET \"NextReviewDate\" = @due", ("@due", DateTime.UtcNow.AddDays(-2)));
        Assert.Equal(new[] { word, second }.Order(),
            (await _progress.GetDueVocabularyAsync(DateTime.UtcNow)).Select(row => row.VocabularyWordId).Order());
    }

    [Fact]
    public async Task The_word_and_its_list_are_queued_together_and_the_list_is_made_once()
    {
        await _db.SeedLearnerAsync(A);

        var first = await AddWordAsync("사과", "Korean");
        await AddWordAsync("배", "Korean");

        var queued = await _db.OutboxAsync(A);
        Assert.Equal([SyncChangeKinds.VocabularyCreate, SyncChangeKinds.ResourceCreate,
            SyncChangeKinds.VocabularyCreate, SyncChangeKinds.ResourceCreate], queued.Select(change => change.Kind));
        Assert.All(queued.Where(change => change.Kind == SyncChangeKinds.ResourceCreate),
            change => Assert.Equal(Korean, change.Row));
        Assert.Contains(first, queued[1].Data);
        Assert.Single(await _pages.GetAllResourcesLightweightAsync());
    }

    [Fact]
    public async Task A_word_with_a_resource_stays_out_and_one_given_another_resource_stays_in_both()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");

        Assert.Equal([Resource], await ResourcesOfAsync(await AddWordAsync("사과", "Korean", Resource)));

        var word = await AddWordAsync("배", "Korean");
        Assert.Equal(NativeResourceMutationResult.Success,
            await _library.AttachVocabularyAsync(A, Resource, word, "Korean", default));
        Assert.Equal(new[] { Korean, Resource }.Order(StringComparer.Ordinal), await ResourcesOfAsync(word));
    }

    [Fact]
    public async Task Taking_a_word_out_of_its_last_resource_puts_it_in_My_Words()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회", "집");

        Assert.Equal(NativeResourceMutationResult.Success, await _library.RemoveVocabularyAsync(A, Resource, "학교", default));
        Assert.True(await _pages.RemoveVocabularyFromResourceAsync(Resource, "교회"));
        Assert.Equal(NativeVocabularySaveStatus.Saved, await SaveAsync("집", draft => draft with { ResourceIds = [] }));

        foreach (var word in new[] { "학교", "교회", "집" })
            Assert.Equal([Korean], await ResourcesOfAsync(word));
    }

    [Fact]
    public async Task Deleting_a_resource_keeps_only_its_otherwise_homeless_words_in_My_Words()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        var other = (await _library.CreateAsync(A, new NativeResourceDraft("Other", null, null, Language: "Korean"), default)).ResourceId!;
        await _library.AttachVocabularyAsync(A, other, "교회", "Korean", default);

        Assert.Equal(NativeResourceMutationResult.Success, await _library.DeleteAsync(A, Resource, default));

        Assert.Equal([Korean], await ResourcesOfAsync("학교"));
        Assert.Equal([other], await ResourcesOfAsync("교회"));
    }

    [Fact]
    public async Task A_word_without_a_language_takes_that_of_the_resource_it_leaves()
    {
        await _db.SeedLearnerAsync(A);
        var german = (await _library.CreateAsync(A, new NativeResourceDraft("Deutsch", null, null, Language: "German"), default)).ResourceId!;
        var (removed, left) = (await AddWordAsync("Brot", null, german), await AddWordAsync("Haus", null, german));

        Assert.True(await _pages.RemoveVocabularyFromResourceAsync(german, removed));
        Assert.Equal(1, await _pages.DeleteResourceAsync(new LearningResource { Id = german }));

        Assert.Equal([German], await ResourcesOfAsync(removed));
        Assert.Equal([German], await ResourcesOfAsync(left));
    }

    [Fact]
    public async Task My_Words_keeps_a_word_that_is_in_no_other_resource()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var word = await AddWordAsync("사과", "Korean");
        var before = (await _db.OutboxAsync(A)).Count;

        Assert.Equal(NativeResourceMutationResult.LastResource, await _library.DeleteAsync(A, Korean, default));
        Assert.Equal(NativeResourceMutationResult.LastResource, await _library.RemoveVocabularyAsync(A, Korean, word, default));
        Assert.Equal(NativeVocabularySaveStatus.LastResource, await SaveAsync(word, draft => draft with { ResourceIds = [] }));
        Assert.Equal(0, await _pages.DeleteResourceAsync(new LearningResource { Id = Korean }));
        Assert.False(await _pages.RemoveVocabularyFromResourceAsync(Korean, word));
        Assert.Equal(1, await _pages.CountWordsOnlyInResourceAsync(Korean));
        Assert.Equal(before, (await _db.OutboxAsync(A)).Count);

        // Moved to another resource, or deleted, and it is allowed.
        Assert.Equal(NativeVocabularySaveStatus.Saved, await SaveAsync(word, draft => draft with { ResourceIds = [Resource] }));
        Assert.Equal([Resource], await ResourcesOfAsync(word));
        var second = await AddWordAsync("배", "Korean");
        Assert.Equal(NativeVocabularyDeleteStatus.Deleted, await _library.DeleteOwnedVocabularyAsync(A, second, default));
        Assert.Equal(NativeResourceMutationResult.Success, await _library.DeleteAsync(A, Korean, default));

        // A later word makes the same list again.
        Assert.Equal([Korean], await ResourcesOfAsync(await AddWordAsync("감", "Korean")));
    }

    [Fact]
    public async Task Deleting_a_word_makes_no_list()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");

        await _library.DeleteOwnedVocabularyAsync(A, "학교", default);
        await _pages.DeleteVocabularyWordAsync("교회");

        Assert.Equal([Resource], (await _pages.GetAllResourcesLightweightAsync()).Select(resource => resource.Id));
    }

    [Fact]
    public async Task A_word_whose_language_changes_moves_to_that_languages_list()
    {
        await _db.SeedLearnerAsync(A);
        var (word, bulk) = (await AddWordAsync("Brot", "Korean"), await AddWordAsync("Haus", "Korean"));

        Assert.Equal(NativeVocabularySaveStatus.Saved, await SaveAsync(word, draft => draft with { Language = "German" }));
        Assert.Equal(1, await _pages.BulkSetLanguageAsync([bulk], "German"));

        Assert.Equal([German], await ResourcesOfAsync(word));
        Assert.Equal([German], await ResourcesOfAsync(bulk));
    }

    [Fact]
    public async Task A_list_the_learner_gave_another_language_is_not_used_for_its_first_one()
    {
        await _db.SeedLearnerAsync(A);
        await AddWordAsync("사과", "Korean");
        await _db.ExecAsync(A, "UPDATE \"LearningResource\" SET \"Language\" = 'German', \"Title\" = 'Mine', \"Tags\" = NULL WHERE \"Id\" = @id",
            ("@id", Korean));

        Assert.Equal([SyncIds.MyWords(A, "Korean", 1)], await ResourcesOfAsync(await AddWordAsync("배", "Korean")));
    }

    [Fact]
    public async Task A_page_that_links_its_new_word_itself_ends_with_the_check()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var (linked, homeless) = (new VocabularyWord { TargetLanguageTerm = "사과", Language = "Korean" },
            new VocabularyWord { TargetLanguageTerm = "배", Language = "Korean" });
        await _pages.SaveWordAsync(linked);
        await _pages.SaveWordAsync(homeless);
        Assert.Empty(await ResourcesOfAsync(homeless.Id));

        await _pages.AddVocabularyToResourceAsync(Resource, linked.Id);
        Assert.True(await _pages.EnsureWordsHaveResourceAsync([linked.Id, homeless.Id]));

        Assert.Equal([Resource], await ResourcesOfAsync(linked.Id));
        Assert.Equal([Korean], await ResourcesOfAsync(homeless.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_list_given_another_language_keeps_only_that_languages_words(bool nativeSave)
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var (korean, plain) = (await AddWordAsync("사과", "Korean"), await AddWordAsync("배", null));
        await _library.AttachVocabularyAsync(A, Korean, "학교", "Korean", default);

        if (nativeSave)
        {
            var original = (await _library.GetAsync(A, Korean, default))!.OriginalContent!;
            Assert.Equal(ResourceMetadataUpdateResult.Success, await _library.SaveContentAsync(A, Korean, original,
                new ResourceContentUpdate("My Words", null, "my-words", "Vocabulary List", "German", null, null, null), default));
        }
        else
        {
            var list = (await _pages.GetResourceAsync(Korean))!;
            list.Language = "German";
            Assert.Equal(Korean, await _pages.SaveResourceAsync(list));
        }

        var second = SyncIds.MyWords(A, "Korean", 1);
        Assert.Equal([second], await ResourcesOfAsync(korean));
        Assert.Equal([second], await ResourcesOfAsync(plain));
        Assert.Equal([Resource], await ResourcesOfAsync("학교"));
    }

    [Fact]
    public async Task A_new_word_a_page_saves_names_its_resources_in_its_own_change()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var word = new VocabularyWord { TargetLanguageTerm = "사과", Language = "Korean" };

        Assert.Equal(1, await _pages.SaveWordAsync(word, resourceIds: [Resource]));
        Assert.Equal(-1, await _pages.SaveWordAsync(new VocabularyWord { TargetLanguageTerm = "감" }, resourceIds: ["nobodys"]));

        var queued = Assert.Single(await _db.OutboxAsync(A));
        Assert.Equal(SyncChangeKinds.VocabularyCreate, queued.Kind);
        Assert.Contains(Resource, queued.Data);
        Assert.Equal([Resource], await ResourcesOfAsync(word.Id));
        Assert.Equal(VocabularyWordSaveResult.Saved, await _pages.SaveLearnersVocabularyWordAsync(
            new VocabularyWord { Id = "배", TargetLanguageTerm = "배", Language = "Korean" }, A, resourceIds: []));
        Assert.Equal([Korean], await ResourcesOfAsync("배"));
    }

    [Fact]
    public async Task A_word_moved_to_another_resource_is_linked_before_it_is_unlinked()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var other = (await _library.CreateAsync(A, new NativeResourceDraft("Other", null, null, Language: "Korean"), default)).ResourceId!;

        await SaveAsync("학교", draft => draft with { ResourceIds = [other] });

        Assert.Equal([SyncChangeKinds.ResourceCreate, SyncChangeKinds.ResourceLink, SyncChangeKinds.ResourceUnlink],
            (await _db.OutboxAsync(A)).Select(change => change.Kind));
    }

    [Fact]
    public async Task A_word_without_a_language_takes_that_of_the_resource_it_was_meant_for()
    {
        await _db.SeedLearnerAsync(A);
        var word = new VocabularyWord { TargetLanguageTerm = "Brot" };
        await _pages.SaveWordAsync(word);

        Assert.True(await _pages.EnsureWordsHaveResourceAsync([word.Id], resourceLanguage: "German"));

        Assert.Equal([German], await ResourcesOfAsync(word.Id));
    }

    [Fact]
    public async Task An_import_that_rewrites_a_word_takes_it_out_of_another_languages_list()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var word = await AddWordAsync("사과", "korean");
        await _db.ExecAsync(A, "UPDATE \"LearningResource\" SET \"Language\" = 'German' WHERE \"Id\" = @id", ("@id", Korean));
        var import = new DeviceContentImport(null!, _db.Databases, _db.Scope, NullLoggerFactory.Instance);

        var done = await import.CommitAsync(A, new ContentImportCommit
        {
            Target = new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = Resource },
            DedupMode = DedupMode.Update, HarvestWords = true,
            Preview = new ContentImportPreview { Rows = [new ImportRow { RowNumber = 1, TargetLanguageTerm = "사과",
                NativeLanguageTerm = "an apple", LexicalUnitType = LexicalUnitType.Word }] },
        }, default);

        Assert.Equal(1, done.Result!.UpdatedCount);
        Assert.Equal([Resource], await ResourcesOfAsync(word));
    }

    [Fact]
    public async Task Another_orphan_is_left_as_it_was()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교", "교회");
        await _db.ExecAsync(A, "DELETE FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = '교회'");

        await AddWordAsync("사과", "Korean");

        Assert.Empty(await ResourcesOfAsync("교회"));
    }

    [Fact]
    public async Task Each_learner_has_their_own_list_and_nobody_signed_in_writes_nothing()
    {
        await _db.SeedLearnerAsync(A);
        await _db.SeedLearnerAsync(B);
        await AddWordAsync("사과", "Korean");
        _db.Scope.Owner = B;
        var word = await AddWordAsync("사과", "Korean");

        Assert.Equal([SyncIds.MyWords(B, "Korean")], await ResourcesOfAsync(word, B));
        Assert.NotEqual(Korean, SyncIds.MyWords(B, "Korean"));
        Assert.False(await _pages.EnsureWordsHaveResourceAsync([word], A));
        _db.Scope.Owner = null;
        Assert.False(await _pages.EnsureWordsHaveResourceAsync([word]));
        Assert.Equal(0, await _pages.CountWordsOnlyInResourceAsync(Korean));
    }

    [Fact]
    public async Task A_merge_undone_after_a_copys_resource_was_deleted_leaves_no_word_without_one()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "학교");
        var other = (await _library.CreateAsync(A, new NativeResourceDraft("Other", null, null, Language: "Korean"), default)).ResourceId!;
        var (keeper, copy) = (await AddWordAsync("사과", "Korean", Resource), string.Empty);
        await _db.ExecAsync(A,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES ('copy', @now, @now, '사과', 'apology', 'Korean', @owner);
            INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId") VALUES ('copy-link', @other, 'copy');
            """, ("@now", DateTime.UtcNow), ("@owner", A), ("@other", other));
        copy = "copy";
        var asked = (await _pages.GetDuplicateGroupsForAiAsync()).Single();
        var applied = await _pages.ApplyDuplicateResolutionAsync([asked], [new VocabularyDuplicateAiResult(
            new VocabularyDuplicateAiCall(asked.GroupId, VocabularyDuplicateAiVerdict.SameWord,
                [new VocabularyDuplicateAiSet([keeper, copy], "apple", null)], 0.99, "one word", null), AiTier.Fast)]);
        Assert.Single(applied.Applied);
        await _library.DeleteAsync(A, other, default);

        var decision = (await _pages.GetStandingDuplicateDecisionsAsync()).Single();
        Assert.True(await _pages.UndoDuplicateDecisionAsync(decision.Id));

        var homeless = await _db.QueryAsync(A,
            """
            SELECT w."Id" FROM "VocabularyWord" w WHERE NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId" WHERE m."VocabularyWordId" = w."Id" AND r."IsSmartResource" = 0)
            """, r => r.Str("Id"));
        Assert.Empty(homeless);
        Assert.Equal(3, (await _pages.GetAllVocabularyWordsAsync()).Count);
    }
}
