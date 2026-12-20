using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Native;

/// <summary>The EF build's quiz reads: the queries the presenter ran on its plan lease.</summary>
public sealed class EfNativeQuizQueries(IServiceScopeFactory scopes) : INativeQuizQueries
{
    private const string ActivityType = "VocabularyReview";

    public async Task<string?> FindActivePlanRowIdAsync(
        string userId, DateOnly planDate, string planItemId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.DailyPlanCompletions.AsNoTracking()
            .Where(row => row.UserProfileId == userId
                && row.Date == planDate.ToDateTime(
                    TimeOnly.MinValue, DateTimeKind.Utc)
                && row.PlanItemId == planItemId && !row.IsArchived)
            .Select(row => row.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<(string Id, string PlanItemId)?> FindAdHocRowAsync(
        string userId, DateOnly planDate, string rowId, string adHocPlanItemId,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.DailyPlanCompletions.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == rowId
                && item.UserProfileId == userId
                && item.Date == planDate.ToDateTime(
                    TimeOnly.MinValue, DateTimeKind.Utc)
                && item.PlanItemId == adHocPlanItemId
                && item.PlanItemId.StartsWith("adhoc-")
                && item.ActivityType == ActivityType && !item.IsArchived,
                cancellationToken);
        return row is null ? null : (row.Id, row.PlanItemId);
    }

    public async Task<string?> FindAdHocRowIdAsync(
        string userId, DateOnly planDate, string adHocPlanItemId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.DailyPlanCompletions.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserProfileId == userId
                && item.Date == planDate.ToDateTime(
                    TimeOnly.MinValue, DateTimeKind.Utc)
                && item.PlanItemId == adHocPlanItemId && item.ActivityType == ActivityType
                && !item.IsArchived, cancellationToken);
        return row?.Id;
    }

    public async Task<IReadOnlyList<VocabQuizSentenceHint>> GetQuizHintsForWordsAsync(
        string userId, IEnumerable<string> vocabularyWordIds, string? targetCefrLevel,
        int maxHintsPerWord, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ExampleSentenceRepository>()
            .GetQuizHintsForWordsAsync(
                userId, vocabularyWordIds, targetCefrLevel, maxHintsPerWord, cancellationToken);
    }
}
