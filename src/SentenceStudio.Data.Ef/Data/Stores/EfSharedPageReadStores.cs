using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Data.Stores;

/// <summary><see cref="INumberDrillReadStore"/> on the EF database (seeded by NumberContentSeeder).</summary>
public sealed class EfNumberDrillReadStore(IServiceScopeFactory scopes) : INumberDrillReadStore
{
    public async Task<List<NumberContext>> ListActiveContextsAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.NumberContexts.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ToListAsync(ct);
    }

    public async Task<List<NumberSubMode>> ListActiveSubModesAsync(int maxPhase, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.NumberSubModes.AsNoTracking().Where(m => m.IsActive && m.Phase <= maxPhase).ToListAsync(ct);
    }

    public async Task<List<NumberMasteryProgress>> GetMasteryAsync(string userProfileId, string languageCode,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
            return [];
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.NumberMasteryProgresses.AsNoTracking()
            .Where(p => p.UserProfileId == userProfileId && p.LanguageCode == languageCode)
            .ToListAsync(ct);
    }
}

/// <summary><see cref="IDataHealthProbe"/> on the EF database. Each part that fails is reported as unknown (-1).</summary>
public sealed class EfDataHealthProbe(IServiceScopeFactory scopes, Microsoft.Extensions.Logging.ILogger<EfDataHealthProbe> logger)
    : IDataHealthProbe
{
    public async Task<DataHealthReport> CheckAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var canConnect = await db.Database.CanConnectAsync(ct);
        var provider = db.Database.ProviderName ?? "Unknown";
        if (!canConnect)
            return new(false, provider, -1, [], -1, -1, -1, -1);
        IReadOnlyList<string> applied = [];
        var pending = -1;
        try
        {
            applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
            pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
        }
        catch (Exception ex)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(logger, ex, "Migration check failed");
        }
        return new(true, provider, db.Model.GetEntityTypes().Count(), applied, pending,
            await db.VocabularyWords.CountAsync(ct),
            await db.VocabularyProgresses.Select(p => p.VocabularyWordId).Distinct().CountAsync(ct),
            await db.LearningResources.CountAsync(ct));
    }
}
