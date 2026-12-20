using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

// Batch B (docs/nativeaot-phase2-plan.md): the Library, lookups and import on real device SQLite files.
public sealed class DeviceLibraryTests : IDisposable
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private readonly DeviceTestDatabase _db = new();
    private readonly DeviceResourceStore _store;

    public DeviceLibraryTests()
    {
        _store = new DeviceResourceStore(_db.Databases, _db.Scope, NullLogger<DeviceResourceStore>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private static NativeResourceDraft Draft(string title) => new(title, "desc", "tag", Language: "Korean");

    private async Task<string> NewResourceAsync(string owner = A, string title = "Mine")
    {
        var created = await _store.CreateAsync(owner, Draft(title), default);
        Assert.Equal(NativeResourceMutationResult.Success, created.Result);
        return created.ResourceId!;
    }

    private async Task<string> NewWordAsync(string resource, string target, string native, string owner = A)
    {
        var made = await _store.CreateVocabularyAsync(owner, resource,
            new NativeResourceVocabularyRow(string.Empty, target, native), "Korean", default);
        Assert.Equal(NativeResourceMutationResult.Success, made);
        return (await _db.QueryAsync(owner,
            "SELECT \"Id\" FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = @t", r => r.Str("Id"), ("@t", target))).Single();
    }

    // ----- Resources

    [Fact]
    public async Task Create_list_get_and_queue_a_resource_create()
    {
        await _db.SeedLearnerAsync(A);
        var id = await NewResourceAsync();

        var list = await _store.ListAsync(A, default);
        Assert.Contains(list, item => item.Id == id && item.Title == "Mine");
        var detail = await _store.GetAsync(A, id, default);
        Assert.NotNull(detail);
        Assert.Equal(0, detail!.VocabularyCount);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "resource.create");
    }

    [Fact]
    public async Task A_resource_is_owner_scoped_and_no_owner_means_no_data_and_no_write()
    {
        await _db.SeedLearnerAsync(A);
        await _db.SeedLearnerAsync(B);
        var id = await NewResourceAsync();

        Assert.Empty(await _store.ListAsync(B, default));
        Assert.Null(await _store.GetAsync(B, id, default));
        Assert.Equal(NativeResourceMutationResult.NotFoundOrForbidden, await _store.DeleteAsync(B, id, default));

        _db.Scope.Owner = null;
        Assert.Empty(await _store.ListAsync(A, default));
        Assert.NotEqual(NativeResourceMutationResult.Success, (await _store.CreateAsync(A, Draft("x"), default)).Result);
        _db.Scope.Owner = A;
        Assert.Single(await _db.QueryAsync(A, "SELECT 1 FROM \"LearningResource\"", r => 1));
    }

    [Fact]
    public async Task Save_metadata_queues_an_upsert_and_a_stale_original_is_a_conflict()
    {
        await _db.SeedLearnerAsync(A);
        var id = await NewResourceAsync();
        var original = (await _store.GetAsync(A, id, default))!.OriginalMetadata;

        var saved = await _store.SaveMetadataAsync(A, id, original, "Renamed", "d2", "t2", default);
        Assert.Equal(ResourceMetadataUpdateResult.Success, saved);
        Assert.Equal("Renamed", (await _store.GetAsync(A, id, default))!.Title);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "row.upsert" && q.Table == "LearningResource" && q.Row == id);

        var stale = await _store.SaveMetadataAsync(A, id, original, "Again", "d3", "t3", default);
        Assert.Equal(ResourceMetadataUpdateResult.Conflict, stale);
        Assert.Equal("Renamed", (await _store.GetAsync(A, id, default))!.Title);
    }

    [Fact]
    public async Task Delete_resource_keeps_its_words_and_queues_resource_delete()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var word = await NewWordAsync(resource, "사과", "apple");

        Assert.Equal(NativeResourceMutationResult.Success, await _store.DeleteAsync(A, resource, default));
        Assert.Empty(await _db.QueryAsync(A, "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @i", r => 1, ("@i", resource)));
        Assert.NotEmpty(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @i", r => 1, ("@i", word)));
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "resource.delete");
    }

    [Fact]
    public async Task Words_in_a_resource_search_attach_import_and_unlink()
    {
        await _db.SeedLearnerAsync(A);
        var one = await NewResourceAsync(title: "One");
        var two = await NewResourceAsync(title: "Two");
        var word = await NewWordAsync(one, "사과", "apple");

        var found = await _store.SearchVocabularyAsync(A, two, "Korean", "사과", default);
        Assert.Contains(found, row => row.Id == word);
        Assert.Equal(NativeResourceMutationResult.Success, await _store.AttachVocabularyAsync(A, two, word, "Korean", default));
        Assert.Equal(NativeResourceMutationResult.AlreadyPresent, await _store.AttachVocabularyAsync(A, two, word, "Korean", default));
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "resource.link");

        var imported = await _store.ImportVocabularyAsync(A, two, "Korean",
            [new NativeResourceVocabularyRow(string.Empty, "배", "pear"), new NativeResourceVocabularyRow(string.Empty, "사과", "apple")],
            default);
        Assert.Equal(1, imported.Added);
        Assert.Equal(1, imported.Skipped);
        Assert.Equal(2, (await _store.GetAsync(A, two, default))!.VocabularyCount);

        Assert.Equal(NativeResourceMutationResult.Success, await _store.RemoveVocabularyAsync(A, two, word, default));
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "resource.unlink");
        Assert.NotEmpty(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @i", r => 1, ("@i", word)));
    }

    // ----- Vocabulary

    [Fact]
    public async Task Vocabulary_catalog_and_detail_are_the_owners_and_hide_deleted_words()
    {
        await _db.SeedLearnerAsync(A);
        await _db.SeedLearnerAsync(B);
        var resource = await NewResourceAsync();
        var word = await NewWordAsync(resource, "사과", "apple");
        await _db.ExecAsync(B,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES ('theirs', @now, @now, '배', 'pear', 'Korean', @owner)
            """, ("@now", DateTime.UtcNow), ("@owner", B));

        var catalog = await _store.ListOwnedVocabularyAsync(A, default);
        Assert.True(catalog.OwnerValid);
        Assert.Equal(["사과"], catalog.Words.Select(w => w.TargetTerm));
        Assert.NotNull(await _store.GetOwnedVocabularyAsync(A, word, default));
        Assert.Null(await _store.GetOwnedVocabularyAsync(B, word, default));

        Assert.Equal(NativeVocabularyDeleteStatus.Deleted, await _store.DeleteOwnedVocabularyAsync(A, word, default));
        Assert.Empty((await _store.ListOwnedVocabularyAsync(A, default)).Words);
        Assert.Null(await _store.GetOwnedVocabularyAsync(A, word, default));
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "vocabulary.delete");
    }

    [Fact]
    public async Task Deleting_a_word_keeps_its_answers()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var word = await NewWordAsync(resource, "사과", "apple");
        await _db.ExecAsync(A,
            """
            INSERT INTO "VocabularyProgress" ("Id", "UserId", "VocabularyWordId", "CreatedAt", "UpdatedAt", "FirstSeenAt", "LastPracticedAt", "ApplicationAttempts", "ApplicationCorrect", "CorrectAttempts", "CurrentPhase", "CurrentStreak", "EaseFactor", "ExposureCount", "IsCompleted", "IsPromoted", "IsUserDeclared", "MasteryScore", "MultipleChoiceCorrect", "ProductionAttempts", "ProductionCorrect", "ProductionInStreak", "RecognitionAttempts", "RecognitionCorrect", "ReviewInterval", "TextEntryCorrect", "TotalAttempts", "VerificationState")
            VALUES ('p1', @owner, @w, @now, @now, @now, @now, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            """, ("@owner", A), ("@w", word), ("@now", DateTime.UtcNow));
        await _db.ExecAsync(A,
            """
            INSERT INTO "VocabularyLearningContext" ("Id", "VocabularyProgressId", "Activity", "InputMode", "WasCorrect",
                "DifficultyScore", "ResponseTimeMs", "LearnedAt", "CorrectAnswersInContext", "CreatedAt", "UpdatedAt")
            VALUES ('answer-1', 'p1', 'VocabularyQuiz', 'Text', 1, 0, 0, @now, 0, @now, @now)
            """, ("@now", DateTime.UtcNow));

        await _store.DeleteOwnedVocabularyAsync(A, word, default);
        Assert.Single(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyLearningContext\" WHERE \"Id\" = 'answer-1'", r => 1));
        // The server keeps the word's progress, hidden, and never sends it to a device again.
        Assert.Empty(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyProgress\" WHERE \"Id\" = 'p1'", r => 1));
    }

    [Fact]
    public async Task Edit_save_queues_an_update_a_stale_draft_conflicts_and_a_duplicate_is_refused()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var word = await NewWordAsync(resource, "사과", "apple");
        await NewWordAsync(resource, "배", "pear");
        var draft = (await _store.GetOwnedVocabularyAsync(A, word, default))!.Draft;

        Assert.Equal(NativeVocabularySaveStatus.Saved,
            await _store.SaveOwnedVocabularyAsync(A, draft with { NativeTerm = "apples" }, default));
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "vocabulary.update" && q.Row == word);
        Assert.Equal(NativeVocabularySaveStatus.Conflict,
            await _store.SaveOwnedVocabularyAsync(A, draft with { NativeTerm = "again" }, default));
        var fresh = (await _store.GetOwnedVocabularyAsync(A, word, default))!.Draft;
        Assert.Equal(NativeVocabularySaveStatus.Duplicate,
            await _store.SaveOwnedVocabularyAsync(A, fresh with { TargetTerm = "배", NativeTerm = "pear" }, default));
        Assert.Equal(NativeVocabularySaveStatus.NotFoundOrForbidden,
            await _store.SaveOwnedVocabularyAsync(B, fresh, default));
    }

    [Fact]
    public async Task Create_vocabulary_queues_vocabulary_create_with_its_resources()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var draft = new NativeVocabularyEditDraft(string.Empty, default, "포도", "grape", null, "Korean", null, null, null,
            LexicalUnitType.Word, [resource]);

        var made = await _store.CreateOwnedVocabularyAsync(A, draft, default);
        Assert.True(made.Saved);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "vocabulary.create" && q.Row == made.WordId);
        Assert.Equal(NativeVocabularySaveStatus.Duplicate, (await _store.CreateOwnedVocabularyAsync(A, draft, default)).Status);
    }

    [Fact]
    public async Task Bulk_language_and_tags_queue_one_update_per_word()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var one = await NewWordAsync(resource, "사과", "apple");
        var two = await NewWordAsync(resource, "배", "pear");

        Assert.Equal(2, (await _store.AddOwnedVocabularyTagsAsync(A, [one, two], ["fruit"], default)).Changed);
        Assert.Equal(2, (await _store.SetOwnedVocabularyLanguageAsync(A, [one, two], "English", default)).Changed);
        Assert.Equal(0, (await _store.AddOwnedVocabularyTagsAsync(B, [one], ["x"], default)).Changed);
        var updates = (await _db.OutboxAsync(A)).Where(q => q.Kind == "vocabulary.update").ToList();
        Assert.True(updates.Count >= 2);
        Assert.Contains("fruit", (await _store.GetOwnedVocabularyAsync(A, one, default))!.Draft.Tags);
    }

    [Fact]
    public async Task Marks_go_through_the_learner_marks_and_refuse_a_foreign_word()
    {
        await _db.SeedLearnerAsync(A);
        await _db.SeedLearnerAsync(B);
        var resource = await NewResourceAsync();
        var word = await NewWordAsync(resource, "사과", "apple");

        var mark = await _store.ApplyLearnerActionAsync(A, [word], VocabularyLearnerAction.MarkKnown, default);
        Assert.Equal(1, mark.Changed);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "vocabulary.mark");
        Assert.Equal(0, (await _store.ApplyLearnerActionAsync(B, [word], VocabularyLearnerAction.MarkKnown, default)).Changed);
    }

    [Fact]
    public async Task Examples_add_edit_core_flag_and_delete_queue_row_changes()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var word = await NewWordAsync(resource, "사과", "apple");

        var added = await _store.AddOwnedExampleAsync(A, word,
            new NativeExampleSentenceDraft("저는 사과를 먹어요.", "I eat an apple."), ExampleSentenceSource.UserAuthored, false, default);
        Assert.True(added.Saved, added.Status.ToString());
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "row.upsert" && q.Table == "ExampleSentence");
        var detail = (await _store.GetOwnedVocabularyAsync(A, word, default))!;
        var example = Assert.Single(detail.Examples);
        Assert.True((await _store.SetOwnedExampleFlagAsync(A, word, example.Id, true, default)).Saved);
        Assert.True((await _store.DeleteOwnedExampleAsync(A, word, example.Id, default)).Saved);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "row.delete" && q.Table == "ExampleSentence");
        Assert.Empty((await _store.GetOwnedVocabularyAsync(A, word, default))!.Examples);
    }

    [Fact]
    public async Task Duplicates_scan_merge_move_links_and_queue_vocabulary_merge()
    {
        await _db.SeedLearnerAsync(A);
        var one = await NewResourceAsync(title: "One");
        var two = await NewResourceAsync(title: "Two");
        var first = await NewWordAsync(one, "사과", "apple");
        await _db.ExecAsync(A,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES ('copy', @now, @now, '사과', 'apple', 'Korean', @owner)
            """, ("@now", DateTime.UtcNow), ("@owner", A));
        await _db.ExecAsync(A,
            "INSERT INTO \"ResourceVocabularyMapping\" (\"Id\", \"ResourceId\", \"VocabularyWordId\") VALUES ('m2', @r, 'copy')",
            ("@r", two));

        var scan = await _store.FindOwnedVocabularyDuplicatesAsync(A, null, 0, 50, default);
        var group = Assert.Single(scan.Groups);
        Assert.Equal(2, group.Words.Count);

        var keeper = group.RecommendedKeeperId;
        var other = group.Words.Select(w => w.Id).Single(id => id != keeper);
        var merged = await _store.MergeOwnedVocabularyDuplicatesAsync(A, keeper, [other], default);
        Assert.Equal(1, merged.Removed);
        Assert.Single(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyWord\"", r => 1));
        Assert.Equal(2, (await _db.QueryAsync(A,
            "SELECT 1 FROM \"ResourceVocabularyMapping\" WHERE \"VocabularyWordId\" = @k", r => 1, ("@k", (object?)keeper))).Count);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "vocabulary.merge");
    }

    [Fact]
    public async Task The_library_stays_fast_with_three_thousand_words()
    {
        await _db.SeedLearnerAsync(A);
        var resource = await NewResourceAsync();
        var database = await _db.Databases.ForOwnerAsync(A, default);
        await database.WriteAsync(async (connection, transaction) =>
        {
            for (var i = 0; i < 3000; i++)
            {
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
                    VALUES (@id, @now, @now, @t, @t, 'Korean', @owner)
                    """, default, ("@id", "w" + i), ("@now", DateTime.UtcNow), ("@t", "term" + i), ("@owner", A));
                await connection.ExecuteAsync(transaction,
                    "INSERT INTO \"ResourceVocabularyMapping\" (\"Id\", \"ResourceId\", \"VocabularyWordId\") VALUES (@id, @r, @w)",
                    default, ("@id", "m" + i), ("@r", resource), ("@w", "w" + i));
            }
        }, default);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var catalog = await _store.ListOwnedVocabularyAsync(A, default);
        var detail = await _store.GetAsync(A, resource, default);
        var scan = await _store.FindOwnedVocabularyDuplicatesAsync(A, null, 0, 50, default);
        watch.Stop();
        Assert.Equal(3000, catalog.Words.Count);
        Assert.Equal(3000, detail!.VocabularyCount);
        Assert.Empty(scan.Groups);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    // ----- Lookups

    [Fact]
    public async Task Lookups_record_one_row_per_text_list_newest_first_and_stay_owner_scoped()
    {
        await _db.SeedLearnerAsync(A);
        await _db.SeedLearnerAsync(B);
        var repository = new DeviceVocabularyLookupRepository(_db.Databases, _db.Scope,
            new DeviceLookupVocabularyWriter(_store), NullLogger<SentenceStudio.Native.Device.Library.DeviceVocabularyLookupRepository>.Instance);
        var entry = new VocabularyLookupEntry("사과", "apple", VocabularyLookupOrigin.OwnedTargetTerm, "Reading", null, "Korean");

        Assert.Equal(VocabularyLookupRecordStatus.Recorded, await repository.RecordAsync(A, entry, default));
        Assert.Equal(VocabularyLookupRecordStatus.Recorded, await repository.RecordAsync(A, entry, default));
        Assert.Single(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyLookup\"", r => 1));
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "row.upsert" && q.Table == "VocabularyLookup");

        Assert.Single((await repository.GetRecentAsync(A, 50, default)).Items);
        Assert.Equal(VocabularyLookupRecordStatus.Refused, await repository.RecordAsync(B, entry, default));
        Assert.Empty((await repository.GetRecentAsync(B, 50, default)).Items);
    }

    // ----- Study summary

    [Fact]
    public async Task Resource_study_summary_reads_the_owners_resource_and_refuses_another()
    {
        await _db.SeedLearnerAsync(A, "LearnerLed", "w1", "w2");
        var summaries = new DeviceResourceStudySummaryService(_db.Databases, _db.Scope,
            NullLogger<DeviceResourceStudySummaryService>.Instance);
        var summary = await summaries.GetAsync(A, "resource-" + A[..8], default);
        Assert.NotNull(summary);
        Assert.Equal(2, summary!.WordCount);
        Assert.Null(await summaries.GetAsync(B, "resource-" + A[..8], default));
    }

    // ----- Import

    private DeviceContentImport Importer() => new(null!, _db.Databases, _db.Scope, NullLoggerFactory.Instance);

    private static ContentImportCommit Commit(ImportTarget target, DedupMode mode = DedupMode.Skip, params (string Target, string Native)[] rows) => new()
    {
        Target = target, DedupMode = mode, HarvestWords = true,
        Preview = new ContentImportPreview
        {
            SourceText = "사과 배",
            Rows = rows.Select((row, i) => new ImportRow
            {
                RowNumber = i + 1, TargetLanguageTerm = row.Target, NativeLanguageTerm = row.Native,
                LexicalUnitType = LexicalUnitType.Word,
            }).ToList(),
        },
    };

    [Fact]
    public async Task Import_into_a_new_resource_is_one_resource_create_and_dedupes_by_term()
    {
        await _db.SeedLearnerAsync(A);
        var import = Importer();
        var target = new ImportTarget { Mode = ImportTargetMode.New, NewResourceTitle = "Imported", TargetLanguage = "Korean" };

        var done = await import.CommitAsync(A, Commit(target, DedupMode.Skip, ("사과", "apple"), ("배", "pear"), ("사과", "apple")), default);
        Assert.Equal(2, done.Result!.CreatedCount);
        Assert.Equal(1, done.Result.SkippedCount);
        var outbox = await _db.OutboxAsync(A);
        Assert.Single(outbox, q => q.Kind == "resource.create");
        Assert.Equal(2, (await _db.QueryAsync(A, "SELECT 1 FROM \"ResourceVocabularyMapping\"", r => 1)).Count);

        var again = await import.CommitAsync(A, Commit(new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = done.Result.ResourceId },
            DedupMode.Update, ("사과", "apples")), default);
        Assert.Equal(1, again.Result!.UpdatedCount);
        Assert.Contains(await _db.OutboxAsync(A), q => q.Kind == "vocabulary.update");
        Assert.Equal(["apples", "pear"], (await _db.QueryAsync(A, "SELECT \"NativeLanguageTerm\" FROM \"VocabularyWord\" ORDER BY 1", r => r.Str("NativeLanguageTerm"))));
    }

    [Fact]
    public async Task Import_refuses_another_owner_and_a_resource_that_is_not_the_owners()
    {
        await _db.SeedLearnerAsync(A);
        await _db.SeedLearnerAsync(B);
        var import = Importer();
        var target = new ImportTarget { Mode = ImportTargetMode.New, NewResourceTitle = "Imported", TargetLanguage = "Korean" };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => import.CommitAsync(B, Commit(target, rows: ("사과", "apple")), default));
        await Assert.ThrowsAnyAsync<Exception>(() => import.CommitAsync(A,
            Commit(new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = "nope" }, rows: ("사과", "apple")), default));
        Assert.Empty(await _db.QueryAsync(A, "SELECT 1 FROM \"VocabularyWord\"", r => 1));
    }
}
