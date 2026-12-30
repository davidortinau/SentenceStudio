using SentenceStudio.Services.Plans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Services.PlanGeneration;

/// <summary>
/// <see cref="IPlanBuildQueries"/> through EF: the queries <see cref="DeterministicPlanBuilder"/>
/// ran itself before the port, unchanged. Each one resolves the context from a scope of its own
/// because the builder is registered Singleton on some hosts.
/// </summary>
public sealed class EfPlanBuildQueries(IServiceProvider services) : IPlanBuildQueries
{
    public async Task<List<PlanResourceUse>> GetResourceUsesAsync(string userId, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.DailyPlanCompletions
            .Where(c => c.UserProfileId == userId
                && !string.IsNullOrEmpty(c.ResourceId))
            .OrderByDescending(c => c.Date)
            .ToListAsync(ct);
        return rows.Select(c => new PlanResourceUse(c.ResourceId!, c.Date)).ToList();
    }

    public async Task<Dictionary<string, int>> GetResourceVocabularyCountsAsync(
        string userId, string? language, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Only the learner's own words in the target language count (the one ownership rule).
        var words = db.VocabularyWords.InLanguage(language);
        return await db.ResourceVocabularyMappings
            .Where(rvm => words.Any(word => word.Id == rvm.VocabularyWordId
                && word.UserProfileId == userId))
            .GroupBy(rvm => rvm.ResourceId)
            .Select(g => new { ResourceId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ResourceId, x => x.Count, ct);
    }

    public async Task<string?> GetLatestSkillIdAsync(string userId, string? resourceId, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = db.DailyPlanCompletions
            .Where(c => c.UserProfileId == userId
                && !string.IsNullOrEmpty(c.SkillId));
        if (resourceId is not null)
            rows = rows.Where(c => c.ResourceId == resourceId);
        return await rows
            .OrderByDescending(c => c.Date)
            .Select(c => c.SkillId!)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<string>> GetActivityTypesAsync(
        string userId, DateTime from, DateTime until, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.DailyPlanCompletions
            .Where(c => c.UserProfileId == userId
                && c.Date >= from && c.Date < until)
            .Select(c => c.ActivityType)
            .ToListAsync(ct);
    }

    public async Task<List<string>> GetActivityTypesOnAsync(string userId, DateTime date, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.DailyPlanCompletions
            .Where(c => c.UserProfileId == userId
                && c.Date == date)
            .Select(c => c.ActivityType)
            .ToListAsync(ct);
    }

    public async Task<List<string>> GetLastPlanActivityTypesAsync(string userId, string? language, DateTime before, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var steps = db.DailyPlanCompletions.AsNoTracking().Where(c => c.UserProfileId == userId && c.Language == language && c.Date < before
            && !c.IsArchived && c.Priority < PlanStepTypes.FirstExtraPriority && !c.PlanItemId.StartsWith(PlanDayRules.AdHocPlanItemPrefix));
        return await steps.Where(c => c.Date == steps.Max(step => step.Date)).Select(c => c.ActivityType).ToListAsync(ct);
    }

    public async Task<List<string>> GetOwnedWordIdsAsync(
        string userId, string? language, IReadOnlyCollection<string> wordIds, CancellationToken ct)
    {
        var ids = wordIds.ToList();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // A word kept from another language's plan is not studied in this one.
        return await db.VocabularyWords
            .InLanguage(language)
            .Where(w => w.UserProfileId == userId && ids.Contains(w.Id))
            .Select(w => w.Id)
            .ToListAsync(ct);
    }

    public async Task<bool> AnyNumbersDueAsync(string userId, DateTime dueBy, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.NumberMasteryProgresses
            .AnyAsync(p =>
                p.UserProfileId == userId
                && p.DueDate <= dueBy, ct);
    }
}
