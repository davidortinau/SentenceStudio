using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Sync;

/// <summary>
/// The repairs the server runs after a device's push (docs/sync-contract.md, "Server repairs"):
/// devices on sync v2 run none of them and receive the repaired rows through their pull.
/// Skips without a scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class DeviceSyncRepairsPostgresTests
{
    private static readonly DateTime Monday = new(2026, 11, 9, 8, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [ApplicationOperationPostgresFact]
    public async Task A_pushed_phrase_is_classified_gets_its_parts_and_its_smart_list_and_reaches_a_pull()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_repairs");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (apple, phrases, phrasesB) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = harness.NewContext())
        {
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = apple, UserProfileId = a, TargetLanguageTerm = "사과", NativeLanguageTerm = "apple",
                Language = "Korean", LexicalUnitType = LexicalUnitType.Word, CreatedAt = Monday, UpdatedAt = Monday,
            });
            db.LearningResources.AddRange(
                new LearningResource { Id = phrases, UserProfileId = a, Title = "Phrases", IsSmartResource = true, SmartResourceType = SmartResourceService.SmartResourceType_Phrases, CreatedAt = Monday, UpdatedAt = Monday },
                new LearningResource { Id = phrasesB, UserProfileId = b, Title = "Phrases", IsSmartResource = true, SmartResourceType = SmartResourceService.SmartResourceType_Phrases, CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        await using var app = App(harness.ConnectionString);
        var (phrase, dropped) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var position = (await PullAllAsync(harness, a, 0)).Position;

        // The device sends no classification: the server's rule decides it.
        var response = await PushAsync(harness, app, a,
            Attempt("0", apple),
            Change("1", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(phrase, Fields(new { TargetLanguageTerm = "사과 먹다", NativeLanguageTerm = "eat an apple", Language = "Korean" }))),
            Attempt("2", phrase),
            Change("3", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(dropped, Fields(new { TargetLanguageTerm = "사과 사다", NativeLanguageTerm = "buy an apple", Language = "Korean" }))),
            Attempt("4", dropped),
            Change("5", SyncChangeKinds.VocabularyDelete, new SyncVocabularyDelete(dropped), Monday.AddHours(1)));
        response.Results.Should().OnlyContain(result => result.Status == SyncPushStatus.Applied);

        await using (var check = harness.NewContext())
        {
            (await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == phrase)).LexicalUnitType
                .Should().Be(LexicalUnitType.Phrase);
            (await check.PhraseConstituents.AsNoTracking().Where(p => p.PhraseWordId == phrase)
                    .Select(p => p.ConstituentWordId).ToListAsync())
                .Should().Equal(apple);
            (await check.ResourceVocabularyMappings.AsNoTracking().Where(m => m.ResourceId == phrases)
                    .Select(m => m.VocabularyWordId).ToListAsync())
                .Should().Equal([phrase], "a deleted phrase is kept for its history but never listed");
            (await check.ResourceVocabularyMappings.AnyAsync(m => m.ResourceId == phrasesB))
                .Should().BeFalse("another learner's list is not refilled by this learner's push");
        }

        var pulled = (await PullAllAsync(harness, a, position)).Rows;
        pulled.Should().Contain(row => row.Table == "VocabularyWord" && row.Id == phrase
            && row.Row!.Value.GetProperty("LexicalUnitType").GetInt32() == (int)LexicalUnitType.Phrase);
        pulled.Should().Contain(row => row.Table == "PhraseConstituent" && row.Row != null
            && row.Row.Value.GetProperty("PhraseWordId").GetString() == phrase);
        pulled.Should().Contain(row => row.Table == "ResourceVocabularyMapping" && row.Row != null
            && row.Row.Value.GetProperty("ResourceId").GetString() == phrases);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_push_whose_My_Words_step_fails_still_runs_its_repairs_and_the_resend_finishes()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_mywordsfail");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        await using var app = App(harness.ConnectionString);
        await SqlAsync(harness, """
            CREATE FUNCTION refuse_list() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'no list now'; END $$ LANGUAGE plpgsql;
            CREATE TRIGGER refuse_list BEFORE INSERT ON "LearningResource" FOR EACH ROW WHEN (NEW."Id" LIKE 'mw:%') EXECUTE FUNCTION refuse_list();
            """);
        var phrase = Guid.NewGuid().ToString();
        var create = Change("1", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(phrase,
            Fields(new { TargetLanguageTerm = "사과 먹다", NativeLanguageTerm = "eat an apple", Language = "Korean" })));

        await ((Func<Task>)(() => PushAsync(harness, app, a, create))).Should().ThrowAsync<Exception>("the device must send it again");
        await using (var check = harness.NewContext())
            (await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == phrase)).LexicalUnitType
                .Should().Be(LexicalUnitType.Phrase);

        await SqlAsync(harness, "DROP TRIGGER refuse_list ON \"LearningResource\"");
        (await PushAsync(harness, app, a, create)).Results.Single().Status.Should().Be(SyncPushStatus.Duplicate);
        await using (var check = harness.NewContext())
            (await check.ResourceVocabularyMappings.AnyAsync(m => m.VocabularyWordId == phrase
                && m.ResourceId == SyncIds.MyWords(a, "Korean"))).Should().BeTrue();
    }

    [ApplicationOperationPostgresFact]
    public async Task A_resent_push_runs_the_repairs_its_first_arrival_never_reached()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_resendrepair");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        await using var app = App(harness.ConnectionString);
        var phrase = Guid.NewGuid().ToString();
        var create = Change("1", SyncChangeKinds.VocabularyCreate, new SyncVocabularyCreate(phrase,
            Fields(new { TargetLanguageTerm = "사과 먹다", NativeLanguageTerm = "eat an apple", Language = "Korean" })));
        await using (var db = harness.NewContext())
            await DeviceSyncEndpoints.PushAsync(db, a, new SyncPushRequest(TestDeviceIds.A, [create]), NullLogger.Instance,
                CancellationToken.None);

        (await PushAsync(harness, app, a, create)).Results.Single().Status.Should().Be(SyncPushStatus.Duplicate);

        await using var check = harness.NewContext();
        (await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == phrase)).LexicalUnitType
            .Should().Be(LexicalUnitType.Phrase);
    }

    private static async Task SqlAsync(ApplicationOperationPostgresHarness harness, string sql)
    {
        await using var db = harness.NewContext();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    [ApplicationOperationPostgresFact]
    public async Task A_push_of_plan_time_alone_runs_no_repair()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_norepair");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var word = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext())
        {
            // Unknown, and left so: nothing in the push touched words.
            db.VocabularyWords.Add(new VocabularyWord { Id = word, UserProfileId = a, TargetLanguageTerm = "사과 먹다", CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        await using var app = App(harness.ConnectionString);

        var touched = new DeviceSyncRepairs.Touched();
        touched.Add(Change("1", SyncChangeKinds.PlanProgress, new SyncPlanProgress("p", Monday.Date, "item", 5, false)));
        touched.Any.Should().BeFalse();
        await using (var db = harness.NewContext())
            await app.GetRequiredService<DeviceSyncRepairs>().RunAsync(db, a, touched, CancellationToken.None);

        await using var check = harness.NewContext();
        (await check.VocabularyWords.AsNoTracking().SingleAsync(w => w.Id == word)).LexicalUnitType
            .Should().Be(LexicalUnitType.Unknown);
    }

    private static async Task SeedProfilesAsync(ApplicationOperationPostgresHarness harness, string a, string b)
    {
        await using var db = harness.NewContext();
        db.UserProfiles.Add(new UserProfile { Id = a, Name = "A", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
        db.UserProfiles.Add(new UserProfile { Id = b, Name = "B", TargetLanguage = "Korean", NativeLanguage = "English", CreatedAt = Monday });
        await db.SaveChangesAsync();
    }

    private static async Task<SyncPushResponse> PushAsync(ApplicationOperationPostgresHarness harness,
        IServiceProvider app, string owner, params SyncPushedChange[] changes)
    {
        await using var db = harness.NewContext();
        var resources = new LearningResourceRepository(null!, NullLogger<LearningResourceRepository>.Instance, null!);
        return await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest(SentenceStudio.Api.Tests.Sync.TestDeviceIds.A, changes),
            NullLogger.Instance, CancellationToken.None, resources, app.GetRequiredService<DeviceSyncRepairs>());
    }

    private static async Task<SyncPullResponse> PullAllAsync(ApplicationOperationPostgresHarness harness, string owner, long position)
    {
        var rows = new List<SyncPulledRow>();
        string? cursor = null;
        while (true)
        {
            await using var db = harness.NewContext();
            var page = await DeviceSyncEndpoints.PullAsync(db, owner, new SyncPullRequest(position, cursor, 500),
                CancellationToken.None);
            rows.AddRange(page.Rows);
            position = page.Position;
            cursor = page.Cursor;
            if (!page.More)
                return page with { Rows = rows };
        }
    }

    /// <summary>The API's registration of the repairs and the smart lists they refill.</summary>
    private static ServiceProvider App(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options
            .UseNpgsql(connectionString)
            .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
        services.AddSingleton<IFileSystemService, StubFileSystemService>();
        services.AddSingleton<ISyncService, NoOpSyncService>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        services.AddSingleton<SmartResourceService>();
        services.AddSingleton<VocabularyClassificationBackfillService>();
        services.AddSingleton<DeviceSyncRepairs>();
        services.AddScoped<SentenceStudio.Services.Plans.IPlanDateContext>(
            _ => new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
        return services.BuildServiceProvider();
    }

    private static JsonElement Fields(object fields) => JsonSerializer.SerializeToElement(fields);

    private static SyncPushedChange Change<T>(string id, string kind, T data, DateTime? at = null) =>
        new($"change-{id}-{Guid.NewGuid():N}", kind, JsonSerializer.SerializeToElement(data, Web), at ?? Monday);

    private static SyncPushedChange Attempt(string id, string word) =>
        Change(id, SyncChangeKinds.VocabularyAttempt, new SyncVocabularyAttempt(Guid.NewGuid().ToString(), word,
            "VocabularyQuiz", "Text", true, 1f, null, null, "t", "t", 1200, null, null, Monday));

    private sealed class StubFileSystemService : IFileSystemService
    {
        public string AppDataDirectory => AppContext.BaseDirectory;

        public Task<Stream> OpenAppPackageFileAsync(string filename) => Task.FromResult<Stream>(new MemoryStream());
    }
}
