using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services.Numbers;
namespace SentenceStudio.Native;

/// <summary>The EF build's Number Drill data: the profile and the seeded reference tables.</summary>
public sealed class EfNativeNumberDrillData(IServiceScopeFactory scopes) : INativeNumberDrillData
{
    public async Task<bool> IsKoreanLearnerAsync(string userId, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var target = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == userId)
            .Select(profile => profile.TargetLanguage)
            .SingleOrDefaultAsync(cancellationToken);
        return string.Equals(target, "Korean", StringComparison.OrdinalIgnoreCase);
    }

    public async Task SeedAsync(string languageCode, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NumberContentSeeder>()
            .SeedAsync(languageCode, cancellationToken);
    }

    public async Task<IReadOnlyList<NativeNumberChoice>> ListContextsAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.NumberContexts.AsNoTracking()
            .Where(context => context.IsActive)
            .OrderBy(context => context.SortOrder)
            .Select(context => new NativeNumberChoice(context.Code, context.DisplayName))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<(string Code, string DisplayName, int Phase)>> ListSubModesAsync(
        CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.NumberSubModes.AsNoTracking()
                .Where(mode => mode.IsActive && mode.Phase <= 2)
                .Select(mode => new { mode.Code, mode.DisplayName, mode.Phase })
                .ToListAsync(cancellationToken))
            .Select(mode => (mode.Code, mode.DisplayName, mode.Phase))
            .ToList();
    }
}
