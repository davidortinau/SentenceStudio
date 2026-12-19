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
using SentenceStudio.Services.Spaced;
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

    [ApplicationOperationPostgresFact]
    public async Task The_known_schedule_repair_moves_known_words_once_and_a_pull_carries_them()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("devicesync_knownrepair");
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedProfilesAsync(harness, a, b);
        var (known, learning) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using (var db = harness.NewContext())
        {
            db.VocabularyWords.AddRange(
                new VocabularyWord { Id = known, UserProfileId = a, TargetLanguageTerm = "사과", CreatedAt = Monday, UpdatedAt = Monday },
                new VocabularyWord { Id = learning, UserProfileId = a, TargetLanguageTerm = "배", CreatedAt = Monday, UpdatedAt = Monday });
            db.VocabularyProgresses.AddRange(
                new VocabularyProgress { Id = Guid.NewGuid().ToString(), UserId = a, VocabularyWordId = known, MasteryScore = 0.9f, ProductionInStreak = 2, ReviewInterval = 3, NextReviewDate = Monday.AddDays(3), CreatedAt = Monday, UpdatedAt = Monday },
                new VocabularyProgress { Id = Guid.NewGuid().ToString(), UserId = a, VocabularyWordId = learning, MasteryScore = 0.4f, ProductionInStreak = 0, ReviewInterval = 3, NextReviewDate = Monday.AddDays(3), CreatedAt = Monday, UpdatedAt = Monday });
            await db.SaveChangesAsync();
        }
        var position = (await PullAllAsync(harness, a, 0)).Position;

        await using (var db = harness.NewContext())
        {
            (await KnownScheduleRepair.ApplyAsync(db)).Should().Be(1);
            (await KnownScheduleRepair.ApplyAsync(db)).Should().Be(0, "a repaired row no longer matches");
        }

        await using (var check = harness.NewContext())
        {
            (await check.VocabularyProgresses.AsNoTracking().SingleAsync(p => p.VocabularyWordId == known)).ReviewInterval.Should().Be(60);
            (await check.VocabularyProgresses.AsNoTracking().SingleAsync(p => p.VocabularyWordId == learning)).ReviewInterval.Should().Be(3);
        }
        var pulled = (await PullAllAsync(harness, a, position)).Rows;
        pulled.Should().ContainSingle(row => row.Table == "VocabularyProgress")
            .Which.Row!.Value.GetProperty("VocabularyWordId").GetString().Should().Be(known);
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
        return await DeviceSyncEndpoints.PushAsync(db, owner, new SyncPushRequest("device-a", changes),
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
