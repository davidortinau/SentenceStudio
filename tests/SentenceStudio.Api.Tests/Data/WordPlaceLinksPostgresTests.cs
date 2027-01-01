using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Api.Tests.Sync;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using Xunit.Abstractions;

namespace SentenceStudio.Api.Tests.Data;

/// <summary>
/// The server links a learner's words to the texts that hold them (docs/word-places.md), whichever path the
/// text or the word came by. Skips without a scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class WordPlaceLinksPostgresTests(ITestOutputHelper output)
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);

    [ApplicationOperationPostgresFact]
    public async Task A_saved_text_is_linked_to_the_learners_own_words_in_its_language_and_to_nothing_else()
    {
        await using var run = await Run.StartAsync("wordplaces_save");
        var familiar = await run.WordAsync(run.Ada, "익숙하다", "to be familiar", VocabularyPartOfSpeech.Adjective);
        var ride = await run.WordAsync(run.Ada, "타다", "to ride", VocabularyPartOfSpeech.Verb);
        var german = await run.WordAsync(run.Ada, "Lied", "song", language: "German");
        var others = await run.WordAsync(run.Ben, "노래", "song");
        var text = new LearningResource { Title = "Song", MediaType = "Article", Language = "Korean", Transcript = "이 노래가 이제 익숙해졌어요. 타인의 노래예요." };

        (await run.Resources.SaveResourceAsync(text, run.Ada)).Should().Be(text.Id);
        (await run.ResourcesOfAsync(familiar)).Should().Equal(text.Id);
        foreach (var word in new[] { ride, german, others })
            (await run.ResourcesOfAsync(word)).Should().BeEmpty();

        // The link has the ID a device gives the same one, and saving the text again makes no second.
        var loaded = (await run.Resources.GetResourceAsync(text.Id, run.Ada))!;
        loaded.Transcript += " 버스를 타고 가요.";
        await run.Resources.SaveResourceAsync(loaded, run.Ada);
        await using var db = run.Context();
        (await db.ResourceVocabularyMappings.AsNoTracking().Where(link => link.ResourceId == text.Id).Select(link => link.Id).ToListAsync())
            .Should().BeEquivalentTo(SyncIds.ResourceLink(text.Id, familiar), SyncIds.ResourceLink(text.Id, ride));
    }

    [ApplicationOperationPostgresFact]
    public async Task A_new_word_is_linked_to_the_texts_that_hold_it_and_stays_in_My_Words()
    {
        await using var run = await Run.StartAsync("wordplaces_word");
        var (sea, city) = (await run.TextAsync(run.Ada, "어제 바다에 갔어요."), await run.TextAsync(run.Ada, "도시에 살아요."));
        var bens = await run.TextAsync(run.Ben, "바다가 좋아요.");
        var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "바다", NativeLanguageTerm = "sea", Language = "Korean" };

        (await run.Resources.SaveWordAsync(word, run.Ada, [])).Should().Be(1);

        (await run.ResourcesOfAsync(word.Id)).Should().BeEquivalentTo(sea, SyncIds.MyWords(run.Ada, "Korean"));

        // Given another spelling, it is looked for again; the link it had is never taken away.
        await using (var db = run.Context())
        {
            (await db.VocabularyWords.SingleAsync(row => row.Id == word.Id)).TargetLanguageTerm = "도시";
            await db.SaveChangesAsync();
        }
        (await run.ResourcesOfAsync(word.Id)).Should().BeEquivalentTo(sea, city, SyncIds.MyWords(run.Ada, "Korean")).And.NotContain(bens);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_word_the_learner_took_out_of_a_text_is_not_put_back()
    {
        await using var run = await Run.StartAsync("wordplaces_unlink");
        var (sea, city) = (await run.WordAsync(run.Ada, "바다", "sea"), await run.WordAsync(run.Ada, "도시", "city"));
        var text = await run.TextAsync(run.Ada, "바다에 갔어요.");
        (await run.ResourcesOfAsync(sea)).Should().Equal(text);

        (await run.Resources.RemoveVocabularyFromResourceAsync(text, sea, run.Ada)).Should().BeTrue();
        var loaded = (await run.Resources.GetResourceAsync(text, run.Ada))!;
        loaded.Transcript = "바다에 갔어요. 도시에도 갔어요.";
        await run.Resources.SaveResourceAsync(loaded, run.Ada);

        (await run.ResourcesOfAsync(city)).Should().Equal(text);
        (await run.ResourcesOfAsync(sea)).Should().Equal(SyncIds.MyWords(run.Ada, "Korean"));
    }

    [ApplicationOperationPostgresFact]
    public async Task A_smart_list_and_My_Words_are_never_linked_and_a_deleted_word_is_not_either()
    {
        await using var run = await Run.StartAsync("wordplaces_smart");
        var (sea, gone) = (await run.WordAsync(run.Ada, "바다", "sea"), await run.WordAsync(run.Ada, "도시", "city"));
        (await run.Resources.DeleteVocabularyWordAsync(gone, run.Ada, default)).Should().Be(VocabularyWordDeleteResult.Deleted);

        await run.TextAsync(run.Ada, "바다와 도시", smart: true);
        await run.TextAsync(run.Ada, "바다와 도시", id: SyncIds.MyWords(run.Ada, "Korean"));
        var text = await run.TextAsync(run.Ada, "바다와 도시");

        (await run.ResourcesOfAsync(sea)).Should().Equal(text);
        (await run.ResourcesOfAsync(gone)).Should().BeEmpty();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_save_stands_when_the_words_cannot_be_linked_and_a_rolled_back_one_links_nothing()
    {
        await using var run = await Run.StartAsync("wordplaces_failure");
        var sea = await run.WordAsync(run.Ada, "바다", "sea");
        await using (var db = run.Context())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.LearningResources.Add(Text(run.Ada, "바다"));
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION refuse_link() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'no link now'; END $$ LANGUAGE plpgsql;
                CREATE TRIGGER refuse_link BEFORE INSERT ON "ResourceVocabularyMapping" FOR EACH ROW EXECUTE FUNCTION refuse_link();
                """);
        }

        var text = await run.TextAsync(run.Ada, "바다에 갔어요.");

        (await run.ResourcesOfAsync(sea)).Should().BeEmpty();
        await using var check = run.Context();
        (await check.LearningResources.AsNoTracking().Select(resource => resource.Id).ToListAsync()).Should().Equal(text);
    }

    [ApplicationOperationPostgresFact]
    public async Task Everything_saved_in_one_transaction_is_linked_once_it_commits()
    {
        await using var run = await Run.StartAsync("wordplaces_transaction");
        var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = run.Ada, TargetLanguageTerm = "바다", NativeLanguageTerm = "sea", Language = "Korean" };
        var text = Text(run.Ada, "바다에 갔어요.");
        await using (var db = run.Context())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.LearningResources.Add(text);
            await db.SaveChangesAsync();
            db.VocabularyWords.Add(word);
            await db.SaveChangesAsync();
            (await run.ResourcesOfAsync(word.Id)).Should().BeEmpty();
            await transaction.CommitAsync();
        }

        (await run.ResourcesOfAsync(word.Id)).Should().Equal(text.Id);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_text_written_with_SQL_is_linked_too()
    {
        await using var run = await Run.StartAsync("wordplaces_sql");
        var sea = await run.WordAsync(run.Ada, "바다", "sea");
        var text = await run.TextAsync(run.Ada, "도시에 갔어요.");
        await using (var db = run.Context())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.LearningResources.Where(row => row.Id == text).ExecuteUpdateAsync(set => set.SetProperty(row => row.Transcript, "바다에 갔어요."));
            await WordPlaceLinkInterceptor.TextWrittenAsync(db, run.Ada, text);
            (await run.ResourcesOfAsync(sea)).Should().BeEmpty();
            await transaction.CommitAsync();
        }

        (await run.ResourcesOfAsync(sea)).Should().Equal(text);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_devices_text_and_word_are_linked_by_its_push_and_a_resent_one_finishes()
    {
        await using var run = await Run.StartAsync("wordplaces_push");
        var (sea, song) = (await run.WordAsync(run.Ada, "바다", "sea"), await run.WordAsync(run.Ada, "노래", "song"));
        var bens = await run.WordAsync(run.Ben, "바다", "sea");
        var (text, word) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var create = Change(SyncChangeKinds.ResourceCreate, new SyncResourceCreate(text,
            Fields(new { Title = "Sea", MediaType = "Article", Language = "Korean", Transcript = "바다에 갔어요." }), null, null));

        // The push that applied it ended before its repairs; the device sends it again.
        await run.PushAsync(run.Ada, repairs: false, create);
        (await run.ResourcesOfAsync(sea)).Should().BeEmpty();
        await run.PushAsync(run.Ada, repairs: true, create);
        (await run.ResourcesOfAsync(sea)).Should().Equal(text);

        await run.PushAsync(run.Ada, repairs: true,
            Change(SyncChangeKinds.RowUpsert, new SyncRowUpsert("LearningResource", text,
                Fields(new { Transcript = "바다에서 노래를 불렀어요.", UpdatedAt = DateTime.UtcNow.AddMinutes(1) })), DateTime.UtcNow.AddMinutes(1)),
            Change(SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(word,
                Fields(new { TargetLanguageTerm = "부르다", NativeLanguageTerm = "to sing", Language = "Korean" }))));
        (await run.ResourcesOfAsync(song)).Should().Equal(text);
        (await run.ResourcesOfAsync(word)).Should().BeEquivalentTo(text, SyncIds.MyWords(run.Ada, "Korean"));
        (await run.ResourcesOfAsync(bens)).Should().BeEmpty();

        // A device's own unlink, made offline before the server's link reached it, is the later word.
        await run.PushAsync(run.Ada, repairs: true, Change(SyncChangeKinds.ResourceUnlink, new SyncResourceLinks(text, [word])));
        (await run.ResourcesOfAsync(word)).Should().NotContain(text);
    }

    [ApplicationOperationPostgresFact]
    public async Task The_pass_over_what_is_there_is_off_counts_first_and_goes_on_where_it_stopped()
    {
        await using var run = await Run.StartAsync("wordplaces_pass", linking: false);
        var (sea, bens) = (await run.WordAsync(run.Ada, "바다", "sea"), await run.WordAsync(run.Ben, "바다", "sea"));
        var texts = new[] { await run.TextAsync(run.Ada, "바다에 갔어요."), await run.TextAsync(run.Ada, "바다가 좋아요.") };
        var other = await run.TextAsync(run.Ben, "바다는 넓어요.");
        var locks = 0;
        Task<WordPlaceLinks.Result> Pass(WordPlaceBackfillMode mode, int characters = 1000) => run.WithAsync(db => WordPlaceBackfill.RunAsync(db,
            new WordPlaceOptions { Backfill = mode, CharactersPerStart = characters }, NullLogger.Instance, () => locks++));

        new WordPlaceOptions().Backfill.Should().Be(WordPlaceBackfillMode.Off);
        (await Pass(WordPlaceBackfillMode.Off)).Should().Be(new WordPlaceLinks.Result(0, 0, true));
        (await Pass(WordPlaceBackfillMode.Count)).Should().Be(new WordPlaceLinks.Result(3, 3, true));
        (await run.ResourcesOfAsync(sea)).Should().BeEmpty();

        (await Pass(WordPlaceBackfillMode.Link, characters: 10)).Should().Be(new WordPlaceLinks.Result(1, 1, false));
        (await Pass(WordPlaceBackfillMode.Link)).Should().Be(new WordPlaceLinks.Result(2, 2, true));
        (await Pass(WordPlaceBackfillMode.Link)).Should().Be(new WordPlaceLinks.Result(0, 0, true));
        locks.Should().BeGreaterThan(5);
        (await run.ResourcesOfAsync(sea)).Should().BeEquivalentTo(texts);
        (await run.ResourcesOfAsync(bens)).Should().Equal(other);
    }

    [ApplicationOperationPostgresFact]
    public async Task Undoing_Sams_new_word_is_not_stopped_by_a_text_it_was_found_in()
    {
        await using var run = await Run.StartAsync("wordplaces_undo");
        var (text, list, chosen) = (await run.TextAsync(run.Ada, "바다에 갔어요."), await run.TextAsync(run.Ada, ""), await run.TextAsync(run.Ada, ""));
        var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), TargetLanguageTerm = "바다", NativeLanguageTerm = "sea", Language = "Korean" };
        await run.Resources.SaveWordAsync(word, run.Ada, [list]);
        (await run.ResourcesOfAsync(word.Id)).Should().BeEquivalentTo(text, list);

        Task<bool> ElsewhereAsync() => run.WithAsync(db => new CoachWriteOwnership(db).IsWordPutElsewhereAsync(run.Ada, list, word.Id, default));
        (await ElsewhereAsync()).Should().BeFalse();
        await run.Resources.AddVocabularyToResourceAsync(chosen, word.Id, run.Ada);
        (await ElsewhereAsync()).Should().BeTrue();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_big_library_is_gone_over_quickly()
    {
        await using var run = await Run.StartAsync("wordplaces_big", linking: false);
        const string syllables = "가나다라마바사아자차카파하고노도로모보소오조초코토포호구누두루무부수우주";
        var random = new Random(7);
        string Term(int length) => string.Concat(Enumerable.Range(0, length).Select(_ => syllables[random.Next(syllables.Length)]));
        await using (var db = run.Context())
        {
            db.VocabularyWords.AddRange(Enumerable.Range(0, 5000).Select(index => new VocabularyWord
            {
                Id = Guid.NewGuid().ToString(), UserProfileId = run.Ada, Language = "Korean", NativeLanguageTerm = "word " + index,
                TargetLanguageTerm = index % 3 == 0 ? Term(2) + "하다" : Term(2 + index % 3),
                PartOfSpeech = index % 3 == 0 ? VocabularyPartOfSpeech.Verb : VocabularyPartOfSpeech.Noun, CreatedAt = Monday, UpdatedAt = Monday,
            }));
            db.LearningResources.AddRange(Enumerable.Range(0, 200).Select(_ => Text(run.Ada,
                string.Join(' ', Enumerable.Range(0, 1200).Select(at => Term(2 + at % 2) + (at % 3 == 0 ? "에서" : at % 3 == 1 ? "도" : "했어요."))))));
            await db.SaveChangesAsync();
        }
        var clock = Stopwatch.StartNew();
        var result = await run.WithAsync(db => WordPlaceBackfill.RunAsync(db,
            new WordPlaceOptions { Backfill = WordPlaceBackfillMode.Link }, NullLogger.Instance));
        output.WriteLine($"pass: {result} in {clock.ElapsedMilliseconds} ms");
        var one = await run.WordAsync(run.Ada, "가나", "x");
        clock.Restart();
        var added = await run.WithAsync(db => WordPlaceLinks.LinkWordsAsync(db, run.Ada, [one], default));
        output.WriteLine($"one word: {added} in {clock.ElapsedMilliseconds} ms");
        result.Finished.Should().BeTrue();
        result.Texts.Should().Be(200);
    }

    private static LearningResource Text(string owner, string transcript) => new()
    {
        UserProfileId = owner, Title = "Text", MediaType = "Article", Language = "Korean", Transcript = transcript, CreatedAt = Monday, UpdatedAt = Monday,
    };

    private static JsonElement Fields(object fields) => JsonSerializer.SerializeToElement(fields);

    private static SyncPushedChange Change<T>(string kind, T data, DateTime? at = null) =>
        new($"change-{Guid.NewGuid():N}", kind, JsonSerializer.SerializeToElement(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)), at ?? DateTime.UtcNow);

    /// <summary>Two learners, and the API's registration of what saves and links.</summary>
    private sealed class Run(ApplicationOperationPostgresHarness harness, ServiceProvider app) : IAsyncDisposable
    {
        public string Ada { get; } = Guid.NewGuid().ToString();
        public string Ben { get; } = Guid.NewGuid().ToString();

        public LearningResourceRepository Resources => app.GetRequiredService<LearningResourceRepository>();

        public static async Task<Run> StartAsync(string label, bool linking = true)
        {
            var harness = await ApplicationOperationPostgresHarness.CreateAsync(label);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ApplicationDbContext>(options =>
            {
                options.UseNpgsql(harness.ConnectionString, npgsql => npgsql.EnableRetryOnFailure(1))
                    .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift);
                if (linking)
                    WordPlaceLinkInterceptor.AddTo(options);
            });
            services.AddSingleton<IFileSystemService, NoFiles>();
            services.AddSingleton<ISyncService, NoOpSyncService>();
            services.AddSingleton<LearningResourceRepository>();
            services.AddSingleton<VocabularyProgressRepository>();
            services.AddSingleton<SmartResourceService>();
            services.AddSingleton<VocabularyClassificationBackfillService>();
            services.AddSingleton<DeviceSyncRepairs>();
            services.AddScoped<SentenceStudio.Services.Plans.IPlanDateContext>(_ => new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
            var run = new Run(harness, services.BuildServiceProvider());
            await using var db = harness.NewContext();
            foreach (var learner in new[] { run.Ada, run.Ben })
                db.UserProfiles.Add(new UserProfile { Id = learner, Name = "L", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
            await db.SaveChangesAsync();
            return run;
        }

        /// <summary>A context as the host makes it, outside the retries so a test can hold a transaction.</summary>
        public ApplicationDbContext Context()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(harness.ConnectionString)
                .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift);
            if (app.GetRequiredService<DbContextOptions<ApplicationDbContext>>()
                .FindExtension<Microsoft.EntityFrameworkCore.Infrastructure.CoreOptionsExtension>()?.Interceptors?.Any() == true)
                WordPlaceLinkInterceptor.AddTo(options);
            return new ApplicationDbContext(options.Options);
        }

        public async Task<T> WithAsync<T>(Func<ApplicationDbContext, Task<T>> read)
        {
            await using var db = harness.NewContext();
            return await read(db);
        }

        public async Task<string> WordAsync(string owner, string term, string meaning, VocabularyPartOfSpeech? partOfSpeech = null, string language = "Korean")
        {
            await using var db = harness.NewContext();
            var word = new VocabularyWord { Id = Guid.NewGuid().ToString(), UserProfileId = owner, TargetLanguageTerm = term, NativeLanguageTerm = meaning,
                Language = language, PartOfSpeech = partOfSpeech, LexicalUnitType = LexicalUnitType.Word, CreatedAt = Monday, UpdatedAt = Monday };
            db.VocabularyWords.Add(word);
            await db.SaveChangesAsync();
            return word.Id;
        }

        public async Task<string> TextAsync(string owner, string transcript, bool smart = false, string? id = null)
        {
            await using var db = Context();
            var text = Text(owner, transcript);
            text.Id = id ?? text.Id;
            text.IsSmartResource = smart;
            db.LearningResources.Add(text);
            await db.SaveChangesAsync();
            return text.Id;
        }

        public async Task<List<string>> ResourcesOfAsync(string word)
        {
            await using var db = harness.NewContext();
            return await db.ResourceVocabularyMappings.AsNoTracking().Where(link => link.VocabularyWordId == word && !link.Resource.IsSmartResource)
                .Select(link => link.ResourceId).ToListAsync();
        }

        public async Task PushAsync(string owner, bool repairs, params SyncPushedChange[] changes)
        {
            await using var db = harness.NewContext();
            var answer = await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(TestDeviceIds.A, changes), NullLogger.Instance,
                CancellationToken.None, Resources, repairs ? app.GetRequiredService<DeviceSyncRepairs>() : null);
            answer.Results.Should().OnlyContain(result => result.Status != SyncPushStatus.Refused);
        }

        public async ValueTask DisposeAsync()
        {
            await app.DisposeAsync();
            await harness.DisposeAsync();
        }
    }

    private sealed class NoFiles : IFileSystemService
    {
        public string AppDataDirectory => AppContext.BaseDirectory;

        public Task<Stream> OpenAppPackageFileAsync(string filename) => Task.FromResult<Stream>(new MemoryStream());
    }
}
