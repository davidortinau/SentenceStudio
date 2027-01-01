using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Library;

/// <summary>
/// Where a word came from on a real device database: what the Vocabulary list and the word's page show
/// and filter by, and when a resource's source is stored and sent (docs/sync-contract.md, "Where a
/// resource is from").
/// </summary>
public sealed class DeviceWordSourceTests : IDisposable
{
    private const string A = DeviceTestDatabase.OwnerA;
    private const string B = DeviceTestDatabase.OwnerB;
    private static readonly DateTime Day = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly DeviceTestDatabase _db = new();

    private DeviceResourceStore Library =>
        new(_db.Databases, _db.Scope, NullLogger<DeviceResourceStore>.Instance);

    private ILearningResourceAppStore Shared =>
        new DeviceLearningResourceStore(_db.Databases, _db.Scope, NullLogger<DeviceLearningResourceStore>.Instance);

    public void Dispose() => _db.Dispose();

    private Task ResourceAsync(string owner, string id, string? type, string? kind = null, int day = 0, bool smart = false,
        params string[] words) => ResourceAtAsync(owner, id, type, kind, Day.AddDays(day), smart, words);

    private async Task ResourceAtAsync(string owner, string id, string? type, string? kind, object created, bool smart,
        params string[] words)
    {
        await _db.ExecAsync(owner,
            """
            INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language",
                "MediaType", "SourceKind")
            VALUES (@id, @smart, @created, @now, @owner, @id, 'Korean', @type, @kind)
            """, ("@id", id), ("@smart", smart), ("@created", created), ("@now", Day), ("@owner", owner), ("@type", type), ("@kind", kind));
        foreach (var word in words)
            await _db.ExecAsync(owner,
                """INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId") VALUES (@id, @resource, @word)""",
                ("@id", id + ":" + word), ("@resource", id), ("@word", word));
    }

    private Task WordAsync(string owner, string id) => _db.ExecAsync(owner,
        """
        INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
        VALUES (@id, @now, @now, @id, @id, 'Korean', @owner)
        """, ("@id", id), ("@now", Day), ("@owner", owner));

    private async Task<JsonElement> LastFieldsAsync()
    {
        var change = (await _db.OutboxAsync(A)).Last();
        return JsonDocument.Parse(change.Data).RootElement.GetProperty("fields").Clone();
    }

    private async Task<string?> StoredAsync(string id) => (await _db.QueryAsync(A,
        "SELECT coalesce(\"SourceKind\", 'null') FROM \"LearningResource\" WHERE \"Id\" = @id", r => r.GetString(0), ("@id", id))).Single();

    [Fact]
    public async Task The_list_the_words_page_and_the_shared_pages_give_each_word_the_same_source_of_its_own_learner()
    {
        foreach (var owner in new[] { A, B })
        {
            await _db.SeedLearnerAsync(owner);
            foreach (var word in new[] { "두 곳", "스마트만", "내 단어만", "없음" })
                await WordAsync(owner, word);
            await ResourceAsync(owner, "later", "Video", day: 5, words: "두 곳");
            await ResourceAsync(owner, "first", "Article", owner == A ? null : WordSources.Class, day: 1, words: "두 곳");
            // Production has dates of minus infinity: no date, so not the oldest.
            await ResourceAtAsync(owner, "undated", "Podcast", null, "-infinity", false, "두 곳");
            await ResourceAsync(owner, "smart", "Video", smart: true, words: ["두 곳", "스마트만"]);
            await ResourceAsync(owner, SyncIds.MyWords(owner, "Korean"), MyWords.MediaType, words: "내 단어만");
        }

        foreach (var (owner, expected) in new[] { (A, WordSources.Reading), (B, WordSources.Class) })
        {
            _db.Scope.Owner = owner;
            var catalog = await Library.ListOwnedVocabularyAsync(owner, default);
            var sources = catalog.Words.ToDictionary(word => word.Id, word => word.Source);
            Assert.Equal(expected, sources["두 곳"]);
            Assert.Null(sources["스마트만"]);
            Assert.Null(sources["내 단어만"]);
            Assert.Null(sources["없음"]);
            Assert.Equal(expected, (await Library.GetOwnedVocabularyAsync(owner, "두 곳", default))!.Word.Source);
            foreach (var word in await Shared.GetAllVocabularyWordsWithResourcesAsync(owner))
                Assert.Equal(sources[word.Id], WordSources.OfWord(word.LearningResources));

            var filters = new VocabularyFilterState(null, _ => { });
            filters.ChangeFilter("source", expected, live: true);
            Assert.Equal(["두 곳"], filters.Filter(catalog.Words, "added", true).Select(word => word.Id));
            filters.ChangeFilter("source", WordSources.Unsorted, live: true);
            Assert.Equal(3, filters.Filter(catalog.Words, "added", true).Count);
        }

        _db.Scope.Owner = A;
        Assert.Empty((await Library.ListOwnedVocabularyAsync(B, default)).Words);
    }

    [Fact]
    public async Task A_new_resource_sends_its_source_only_when_one_was_chosen()
    {
        await _db.SeedLearnerAsync(A);

        var plain = (await Library.CreateAsync(A, new NativeResourceDraft("Plain", null, null, MediaType: "Video"), default)).ResourceId!;
        Assert.False((await LastFieldsAsync()).TryGetProperty("SourceKind", out _));
        Assert.Equal("null", await StoredAsync(plain));
        // A server from before the column refuses what names it, and the device then drops the resource.
        var none = new LearningResource { Title = "None again" };
        await Shared.CreateOwnedResourceWithVocabularyAsync(none, [], A);
        Assert.False((await LastFieldsAsync()).TryGetProperty("SourceKind", out _));

        var chosen = (await Library.CreateAsync(A,
            new NativeResourceDraft("Chosen", null, null, MediaType: "Video", SourceKind: WordSources.Class), default)).ResourceId!;
        Assert.Equal(WordSources.Class, (await LastFieldsAsync()).GetProperty("SourceKind").GetString());
        Assert.Equal(WordSources.Class, (await Library.ListAsync(A, default)).Single(item => item.Id == chosen).Source);
    }

    [Fact]
    public async Task An_edit_sends_the_source_only_when_the_learner_changed_it()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Video", WordSources.Class);

        async Task SaveAsync(string title, string? source)
        {
            var original = (await Library.GetAsync(A, "film", default))!.OriginalContent!;
            Assert.Equal(ResourceMetadataUpdateResult.Success, await Library.SaveContentAsync(A, "film", original,
                new ResourceContentUpdate(title, null, null, original.MediaType, original.Language, null, null, null, source), default));
        }

        await SaveAsync("Renamed", WordSources.Class);
        Assert.False((await LastFieldsAsync()).TryGetProperty("SourceKind", out _));
        Assert.Equal(WordSources.Class, await StoredAsync("film"));
        await SaveAsync("Renamed", WordSources.Reading);
        Assert.Equal(WordSources.Reading, (await LastFieldsAsync()).GetProperty("SourceKind").GetString());
        await SaveAsync("Renamed", null);
        Assert.Equal(JsonValueKind.Null, (await LastFieldsAsync()).GetProperty("SourceKind").ValueKind);
        Assert.Equal("null", await StoredAsync("film"));
    }

    [Fact]
    public async Task An_edit_sends_the_type_only_when_it_changed()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Transcript");

        foreach (var (type, sent) in new[] { ("Transcript", false), ("Article", true) })
        {
            var original = (await Library.GetAsync(A, "film", default))!.OriginalContent!;
            Assert.Equal(ResourceMetadataUpdateResult.Success, await Library.SaveContentAsync(A, "film", original,
                new ResourceContentUpdate("Native " + type, null, null, type, original.Language, null, null, null, null), default));
            Assert.Equal(sent, (await LastFieldsAsync()).TryGetProperty("MediaType", out _));
            await _db.ExecAsync(A, "DELETE FROM \"_sync_outbox\"");
        }
        foreach (var (type, sent) in new[] { ("Article", false), ("Video", true) })
        {
            var page = (await Shared.GetResourceAsync("film", A))!;
            (page.Title, page.MediaType) = ("Shared " + type, type);
            Assert.Equal("film", await Shared.SaveResourceAsync(page, A));
            Assert.Equal(sent, (await LastFieldsAsync()).TryGetProperty("MediaType", out _));
        }
        Assert.Equal("Video", (await Library.GetAsync(A, "film", default))!.MediaType);
    }

    [Fact]
    public async Task A_shared_page_that_read_the_resource_before_a_pull_keeps_the_pulled_source()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Video");
        var page = (await Shared.GetResourceAsync("film", A))!;
        await _db.ExecAsync(A, "UPDATE \"LearningResource\" SET \"SourceKind\" = 'reading' WHERE \"Id\" = 'film'");

        page.Title = "Renamed";
        Assert.Equal("film", await Shared.SaveResourceAsync(page, A));
        Assert.False((await LastFieldsAsync()).TryGetProperty("SourceKind", out _));
        Assert.Equal(WordSources.Reading, await StoredAsync("film"));

        page.SourceKind = WordSources.App;
        Assert.Equal("film", await Shared.SaveResourceAsync(page, A));
        Assert.Equal(WordSources.App, (await LastFieldsAsync()).GetProperty("SourceKind").GetString());
        Assert.Equal(WordSources.App, await StoredAsync("film"));
    }

    [Fact]
    public async Task A_shared_page_open_while_a_transcript_arrived_writes_and_sends_only_what_was_edited_in_it()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Video");
        var page = (await Shared.GetResourceAsync("film", A))!;
        await _db.ExecAsync(A, "UPDATE \"LearningResource\" SET \"MediaType\" = 'Transcript', \"Transcript\" = '안녕' WHERE \"Id\" = 'film'");

        page.Title = "Renamed";
        page.Tags = "";
        Assert.Equal("film", await Shared.SaveResourceAsync(page, A));
        Assert.Equal(["Title", "UpdatedAt"], (await LastFieldsAsync()).EnumerateObject().Select(field => field.Name));
        var stored = (await Library.GetAsync(A, "film", default))!;
        Assert.Equal(("Renamed", "Transcript", "안녕"), (stored.Title, stored.MediaType, stored.Transcript));
        Assert.Equal(("Transcript", "안녕"), (page.MediaType, page.Transcript));

        // Nothing edited is nothing to send; a word is linked without the form's fields.
        await WordAsync(A, "단어");
        page.Vocabulary.Add(new VocabularyWord { Id = "단어" });
        await Shared.SaveResourceAsync(page, A);
        await Shared.SaveResourceAsync(page, A);
        Assert.Equal(["row.upsert", "resource.link"], (await _db.OutboxAsync(A)).Select(change => change.Kind));
    }

    [Fact]
    public async Task A_shared_page_whose_save_failed_still_has_its_edit_to_save()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Video");
        var page = (await Shared.GetResourceAsync("film", A))!;
        page.Title = "Renamed";
        await _db.ExecAsync(A, "CREATE TRIGGER \"refuse\" BEFORE INSERT ON \"_sync_outbox\" BEGIN SELECT RAISE(ABORT, 'full'); END");
        await Assert.ThrowsAnyAsync<Exception>(() => Shared.SaveResourceAsync(page, A));
        await _db.ExecAsync(A, "DROP TRIGGER \"refuse\"");

        await Shared.SaveResourceAsync(page, A);
        Assert.Equal("Renamed", (await Shared.GetResourceAsync("film", A))!.Title);
        Assert.Equal("Renamed", (await LastFieldsAsync()).GetProperty("Title").GetString());
    }

    [Fact]
    public async Task A_native_form_sends_only_what_was_edited_in_it()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Video");
        async Task SaveAsync(Func<ResourceContentUpdate, ResourceContentUpdate> edit)
        {
            var original = (await Library.GetAsync(A, "film", default))!.OriginalContent!;
            Assert.Equal(ResourceMetadataUpdateResult.Success, await Library.SaveContentAsync(A, "film", original, edit(new ResourceContentUpdate(
                original.Metadata.Title!, original.Metadata.Description, original.Metadata.Tags, original.MediaType, original.Language,
                original.MediaUrl, original.Transcript, original.Translation, original.SourceKind)), default));
        }

        await SaveAsync(form => form with { Title = "Renamed", Description = "" });
        Assert.Equal(["Title", "UpdatedAt"], (await LastFieldsAsync()).EnumerateObject().Select(field => field.Name));
        await SaveAsync(form => form with { Transcript = "안녕", MediaType = "Transcript" });
        // The edit before it is not sent yet and goes with it, as one.
        Assert.Equal(["Title", "MediaType", "Transcript", "UpdatedAt"], (await LastFieldsAsync()).EnumerateObject().Select(field => field.Name));
        // Told from a harvest, which names the same two.
        Assert.True(JsonDocument.Parse((await _db.OutboxAsync(A)).Last().Data).RootElement.GetProperty("form").GetBoolean());
        await SaveAsync(form => form);
        Assert.Single(await _db.OutboxAsync(A));
        var metadata = (await Library.GetAsync(A, "film", default))!.OriginalMetadata;
        await Library.SaveMetadataAsync(A, "film", metadata, metadata.Title!, null, "new", default);
        Assert.Equal("new", (await LastFieldsAsync()).GetProperty("Tags").GetString());

        // Changed back before it was sent: what was there is sent, since an earlier push may have arrived.
        await SaveAsync(form => form with { Title = "film" });
        Assert.Equal("film", (await LastFieldsAsync()).GetProperty("Title").GetString());
        Assert.Single(await _db.OutboxAsync(A));
    }

    [Fact]
    public async Task A_harvest_and_the_edits_around_it_go_as_one_that_says_whose_the_type_is()
    {
        await _db.SeedLearnerAsync(A);
        async Task<(string[] Fields, bool Form)> EditAsync(bool harvest, DateTime at, params (string, string?)[] changes)
        {
            await (await _db.Databases.ForOwnerAsync(A, default)).WriteAsync((connection, transaction) =>
                DeviceLibraryRows.QueueEditAsync(connection, transaction, A, "film", changes, at, harvest, default), default);
            var data = JsonDocument.Parse(Assert.Single(await _db.OutboxAsync(A)).Data).RootElement;
            return ([.. data.GetProperty("fields").EnumerateObject().Select(field => field.Name + "=" + field.Value.GetString())],
                data.GetProperty("form").GetBoolean());
        }

        Assert.True((await EditAsync(false, Day.AddHours(1), ("Title", "1"))).Form);
        Assert.False((await EditAsync(true, Day.AddHours(3), ("Transcript", "안녕"), ("MediaType", "Transcript"))).Form);
        // The clock was set back: the edit keeps the later time.
        var (fields, form) = await EditAsync(false, Day.AddHours(2), ("Title", "2"));
        Assert.False(form);
        Assert.Equal(["Title=2", "Transcript=안녕", "MediaType=Transcript"], fields[..3]);
        Assert.StartsWith("UpdatedAt=2026-03-01T03:00", fields[3]);
        Assert.True((await EditAsync(false, Day.AddHours(4), ("MediaType", "Article"))).Form);
    }

    [Fact]
    public async Task A_video_given_a_transcript_by_an_import_stays_a_drama()
    {
        await _db.SeedLearnerAsync(A);
        await ResourceAsync(A, "film", "Video");
        await ResourceAsync(A, "lesson", "Video", WordSources.Class);
        var import = new DeviceContentImport(null!, _db.Databases, _db.Scope, NullLoggerFactory.Instance);

        foreach (var id in new[] { "film", "lesson" })
            await import.CommitAsync(A, new ContentImportCommit
            {
                Target = new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = id, TargetLanguage = "Korean" },
                HarvestTranscript = true, TranscriptText = "안녕하세요", Preview = new ContentImportPreview { SourceText = "안녕하세요" },
            }, default);

        var items = (await Library.ListAsync(A, default)).ToDictionary(item => item.Id);
        Assert.Equal(("Transcript", WordSources.Drama), (items["film"].MediaType, items["film"].Source));
        Assert.Equal(("Transcript", WordSources.Class), (items["lesson"].MediaType, items["lesson"].Source));
        // The server works it out from its own row, so a choice made on another device meanwhile stands.
        Assert.DoesNotContain(await _db.OutboxAsync(A), change => change.Data.Contains("SourceKind", StringComparison.Ordinal));
    }
}
