using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Study;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;
using SentenceStudio.Services.PlanGeneration;

namespace SentenceStudio.Native.Tests.Device.Study;

/// <summary>
/// A device database file per owner (made by the device layer, so it has the device schema) that
/// the EF implementations read and write through an <see cref="ApplicationDbContext"/> and the
/// device implementations through <see cref="DeviceDatabases"/>: one set of rows for both.
/// </summary>
internal sealed class StudyDeviceHarness : IDisposable
{
    public const string OwnerA = "11111111-1111-4111-8111-111111111111";
    public const string OwnerB = "22222222-2222-4222-8222-222222222222";
    public static readonly DateTime DayStart = new(2026, 9, 28, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "sentencestudio-study-device-tests", Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, ServiceProvider> _efProviders = [];

    public StudyDeviceHarness()
    {
        Directory.CreateDirectory(_root);
        Databases = new DeviceDatabases(_root, NullLoggerFactory.Instance);
        Queries = new DeviceNativeStudyQueries(Databases, NullLogger<DeviceNativeStudyQueries>.Instance);
        Sessions = new DeviceActivitySessionService(Databases, NullLogger<DeviceActivitySessionService>.Instance);
    }

    public DeviceDatabases Databases { get; }
    public DeviceNativeStudyQueries Queries { get; }
    public DeviceActivitySessionService Sessions { get; }

    /// <summary>The EF twin of the queries and its lease, over the owner's file.</summary>
    public (EfNativeStudyQueries Queries, NativeStudyScope Scope, IDisposable Lease) Ef(string owner)
    {
        var provider = Provider(owner);
        var lease = provider.GetRequiredService<NativePlanLeaseFactory>().ForOwner(owner);
        return (new EfNativeStudyQueries(null!), new NativeStudyScope(lease), lease);
    }

    public ActivitySessionService EfSessions(string owner) =>
        new(Provider(owner), NullLogger<ActivitySessionService>.Instance);

    /// <summary>Daily Review's EF store over the owner's file.</summary>
    public SentenceStudio.Data.Stores.EfDailyReviewStore EfDailyReviews(string owner) =>
        new(Provider(owner).GetRequiredService<IServiceScopeFactory>(), NullLogger<SentenceStudio.Data.Stores.EfDailyReviewStore>.Instance);

    public NativeStudyScope DeviceScope() => new(null!);

    /// <summary>Runs EF work on the owner's file, creating the device file first.</summary>
    public async Task SeedAsync(string owner, Func<ApplicationDbContext, Task> seed)
    {
        await Databases.ForOwnerAsync(owner, default);
        using var scope = Provider(owner).CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await seed(db);
        await db.SaveChangesAsync();
    }

    public async Task<List<T>> QueryAsync<T>(string owner, string sql, Func<SqliteDataReader, T> map,
        params (string Name, object? Value)[] args)
    {
        var database = await Databases.ForOwnerAsync(owner, default);
        await using var connection = await database.OpenAsync(default);
        return await connection.QueryAsync(sql, map, default, args);
    }

    private ServiceProvider Provider(string owner)
    {
        if (_efProviders.TryGetValue(owner, out var existing))
            return existing;
        Databases.ForOwnerAsync(owner, default).GetAwaiter().GetResult();
        var path = Path.Combine(_root, Guid.Parse(owner).ToString("N"), DeviceDatabases.FileName);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlite($"Data Source={path};Pooling=False")
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)));
        services.AddSingleton<IPlanDateContext>(_ =>
            new PlanDateContext(TimeZoneInfo.Utc, () => new DateTime(2026, 9, 28, 10, 0, 0, DateTimeKind.Utc)));
        services.AddSingleton<IDeterministicPlanGenerator, NoPlanGenerator>();
        services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();
        services.AddSingleton<NativePlanLeaseFactory>();
        services.AddSingleton<INativePlanLeaseSource, EfPlanLeaseSource>();
        var provider = services.BuildServiceProvider();
        _efProviders[owner] = provider;
        return provider;
    }

    public void Dispose()
    {
        foreach (var provider in _efProviders.Values)
            provider.Dispose();
        Databases.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class NoPlanGenerator : IDeterministicPlanGenerator
    {
        public Task<PlanSkeleton?> GenerateAsync(string? userProfileId = null, CancellationToken ct = default) =>
            Task.FromResult<PlanSkeleton?>(null);
    }
}
