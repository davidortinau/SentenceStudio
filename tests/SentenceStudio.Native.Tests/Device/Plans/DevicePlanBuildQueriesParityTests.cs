using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Tests.Device.Plans;

/// <summary>
/// <see cref="DevicePlanBuildQueries"/> answers as <see cref="EfPlanBuildQueries"/> does over the
/// same rows: one EF-created SQLite file, seeded through EF and read by EF, then given the device's
/// time format (as a pull stores times) and read by the device queries.
/// </summary>
public sealed class DevicePlanBuildQueriesParityTests : IAsyncLifetime
{
    private const string A = "7a1e9c40-0000-4000-8000-00000000000a";
    private const string B = "7a1e9c40-0000-4000-8000-00000000000b";
    private static readonly DateTime Today = new(2026, 9, 28, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ss-plan-parity-" + Guid.NewGuid().ToString("N"));
    private ServiceProvider _ef = null!;
    private DeviceDatabases _devices = null!;
    private string _file = null!;

    public async Task InitializeAsync()
    {
        // The owner's device file, as DeviceDatabases names it, made by EF.
        _file = Path.Combine(_root, Guid.Parse(A).ToString("N"), DeviceDatabases.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite($"Data Source={_file};Pooling=False")
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)));
        _ef = services.BuildServiceProvider();
        using var scope = _ef.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        Seed(db);
        await db.SaveChangesAsync();
        _devices = new DeviceDatabases(_root, NullLoggerFactory.Instance);
    }

    public Task DisposeAsync()
    {
        _devices?.Dispose();
        _ef?.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Every_query_answers_as_EF_does()
    {
        var ef = new EfPlanBuildQueries(_ef);
        var ct = CancellationToken.None;
        var wordIds = new[] { "w-ko", "w-none-ko", "w-none-smart", "w-de", "w-b", "w-missing", "w-ko-upper" };

        // Every query is for owner A, whose file also holds owner B's rows: the SQL filters by owner,
        // not only the file. (B's own queries open B's own device file.)
        async Task<List<string>> Answers(IPlanBuildQueries q) =>
        [
            Show(Sorted((await q.GetResourceUsesAsync(A, ct)).Select(u => $"{u.ResourceId}@{u.Date:yyyy-MM-dd HH:mm:ss.fffffff}"))),
            Show((await q.GetResourceUsesAsync(A, ct)).Select(u => u.Date.ToString("yyyy-MM-dd HH:mm:ss.fffffff")).Distinct()),
            Show(Sorted((await q.GetResourceVocabularyCountsAsync(A, "Korean", ct)).Select(kv => $"{kv.Key}={kv.Value}"))),
            Show(Sorted((await q.GetResourceVocabularyCountsAsync(A, " korean ", ct)).Select(kv => $"{kv.Key}={kv.Value}"))),
            Show(Sorted((await q.GetResourceVocabularyCountsAsync(A, "German", ct)).Select(kv => $"{kv.Key}={kv.Value}"))),
            Show(Sorted((await q.GetResourceVocabularyCountsAsync(A, null, ct)).Select(kv => $"{kv.Key}={kv.Value}"))),
            await q.GetLatestSkillIdAsync(A, "res-ko", ct) ?? "(none)",
            await q.GetLatestSkillIdAsync(A, "res-de", ct) ?? "(none)",
            await q.GetLatestSkillIdAsync(A, null, ct) ?? "(none)",
            await q.GetLatestSkillIdAsync(A, "res-unused", ct) ?? "(none)",
            Show(Sorted(await q.GetActivityTypesAsync(A, Today.AddDays(-3), Today, ct))),
            Show(Sorted(await q.GetActivityTypesOnAsync(A, Today.AddDays(-1), ct))),
            Show(Sorted(await q.GetActivityTypesOnAsync(A, Today, ct))),
            Show(Sorted(await q.GetLastPlanActivityTypesAsync(A, "Korean", Today, ct))),
            Show(Sorted(await q.GetOwnedWordIdsAsync(A, "Korean", wordIds, ct))),
            Show(Sorted(await q.GetOwnedWordIdsAsync(A, null, wordIds, ct))),
            Show(Sorted(await q.GetOwnedWordIdsAsync(A, "German", wordIds, ct))),
            (await q.AnyNumbersDueAsync(A, Today.AddDays(1), ct)).ToString(),
            (await q.AnyNumbersDueAsync(A, Today.AddDays(-5), ct)).ToString(),
        ];

        var expected = await Answers(ef);
        // Sanity: the rows exercise each filter.
        Assert.Equal("res-ko=3", expected[2].Split(';').First(x => x.StartsWith("res-ko=")));
        Assert.Equal("skill-today", expected[6]);
        Assert.Equal("True", expected[17]);

        await MakeDeviceFileAsync();
        var device = new DevicePlanBuildQueries(_devices, NullLogger<DevicePlanBuildQueries>.Instance);
        var actual = await Answers(device);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task No_owner_reads_nothing()
    {
        await MakeDeviceFileAsync();
        var device = new DevicePlanBuildQueries(_devices, NullLogger<DevicePlanBuildQueries>.Instance);

        Assert.Empty(await device.GetResourceUsesAsync("", CancellationToken.None));
        Assert.Empty(await device.GetResourceVocabularyCountsAsync(" ", "Korean", CancellationToken.None));
        Assert.Null(await device.GetLatestSkillIdAsync("", null, CancellationToken.None));
        Assert.False(await device.AnyNumbersDueAsync("", Today.AddDays(1), CancellationToken.None));
    }

    private static List<string> Sorted(IEnumerable<string> values) => values.Order(StringComparer.Ordinal).ToList();

    private static string Show(IEnumerable<string> values) => string.Join(";", values);

    /// <summary>
    /// Stores the file's times as the device does (pulled rows are normalized the same way) and
    /// marks it current, so the device layer opens it without applying its schema script.
    /// </summary>
    private async Task MakeDeviceFileAsync()
    {
        await using (var connection = new SqliteConnection($"Data Source={_file};Pooling=False"))
        {
            await connection.OpenAsync();
            foreach (var table in new[] { "DailyPlanCompletion", "NumberMasteryProgress" })
            {
                var columns = await connection.QueryAsync($"PRAGMA table_info(\"{table}\")",
                    reader => reader.Str("name"), CancellationToken.None);
                var rows = await connection.QueryAsync($"SELECT rowid AS r, * FROM \"{table}\"",
                    reader => (Row: reader.Long("r"), Values: columns.Select(column =>
                        reader.IsDBNull(reader.GetOrdinal(column)) ? null : reader.GetValue(reader.GetOrdinal(column)) as string).ToList()),
                    CancellationToken.None);
                foreach (var (row, values) in rows)
                    for (var i = 0; i < columns.Count; i++)
                        if (values[i] is { } text && DeviceValues.NormalizeTime(text) is { } normalized && normalized != text)
                            await connection.ExecuteAsync($"UPDATE \"{table}\" SET \"{columns[i]}\" = @v WHERE rowid = @r",
                                CancellationToken.None, ("@v", normalized), ("@r", row));
            }
            await connection.ExecuteAsync($"PRAGMA user_version = {DeviceDatabase.SchemaVersion}", CancellationToken.None);
        }
        SqliteConnection.ClearAllPools();
    }

    private static void Seed(ApplicationDbContext db)
    {
        db.UserProfiles.AddRange(
            new UserProfile { Id = A, TargetLanguage = "Korean", CreatedAt = Today },
            new UserProfile { Id = B, TargetLanguage = "Korean", CreatedAt = Today });

        db.LearningResources.AddRange(
            Resource("res-ko", A, "Korean"),
            Resource("res-ko2", A, " korean"),
            Resource("res-de", A, "German"),
            Resource("res-smart", A, "Korean", smart: true),
            Resource("res-b", B, "Korean"));

        db.VocabularyWords.AddRange(
            Word("w-ko", A, "Korean"),
            Word("w-ko-upper", A, "KOREAN "),
            Word("w-none-ko", A, null),
            Word("w-none-smart", A, ""),
            Word("w-de", A, "German"),
            Word("w-b", B, "Korean"),
            Word("w-b-none", B, null));

        db.ResourceVocabularyMappings.AddRange(
            Map("res-ko", "w-ko"), Map("res-ko", "w-none-ko"), Map("res-ko", "w-ko-upper"),
            Map("res-ko2", "w-ko"),
            Map("res-de", "w-de"), Map("res-de", "w-ko"),
            Map("res-smart", "w-none-smart"),
            // Another owner's word on A's resource, and A's word on B's resource.
            Map("res-ko", "w-b"), Map("res-b", "w-none-smart"), Map("res-b", "w-b-none"));

        var n = 0;
        DailyPlanCompletion Done(string owner, int daysAgo, string activity, string? resource, string? skill, int hour = 0) => new()
        {
            Id = $"c{n++}",
            UserProfileId = owner,
            Date = Today.AddDays(-daysAgo).AddHours(hour),
            PlanItemId = $"item-{n}",
            ActivityType = activity,
            ResourceId = resource,
            SkillId = skill,
            Language = "Korean",
            CreatedAt = Today,
            UpdatedAt = Today,
        };
        db.DailyPlanCompletions.AddRange(
            Done(A, 0, "Reading", "res-ko", "skill-today"),
            Done(A, 1, "Listening", "res-ko", "skill-recent-ko"),
            Done(A, 1, "Writing", null, null),
            Done(A, 2, "Translation", "res-de", "skill-de"),
            Done(A, 3, "Cloze", "", "skill-old"),
            Done(A, 4, "Reading", "res-ko2", null),
            Done(A, 40, "VideoWatching", "res-ko", "skill-oldest"),
            Done(B, 1, "Shadowing", "res-b", "skill-b"),
            Done(B, 2, "Reading", "res-b", null));

        db.NumberMasteryProgresses.AddRange(
            new NumberMasteryProgress { UserProfileId = A, LanguageCode = "ko", ContextCode = "age", Bucket = "1", DueDate = Today.AddDays(1) },
            new NumberMasteryProgress { UserProfileId = B, LanguageCode = "ko", ContextCode = "age", Bucket = "1", DueDate = Today.AddDays(-10) });
    }

    private static LearningResource Resource(string id, string owner, string language, bool smart = false) => new()
    {
        Id = id, UserProfileId = owner, Title = id, MediaType = "Video", Language = language, IsSmartResource = smart,
        CreatedAt = Today, UpdatedAt = Today,
    };

    private static VocabularyWord Word(string id, string owner, string? language) => new()
    {
        Id = id, UserProfileId = owner, TargetLanguageTerm = id, NativeLanguageTerm = id, Language = language,
        CreatedAt = Today, UpdatedAt = Today,
    };

    private static ResourceVocabularyMapping Map(string resource, string word) => new()
    {
        Id = $"{resource}:{word}", ResourceId = resource, VocabularyWordId = word,
    };
}
