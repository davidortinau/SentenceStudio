namespace SentenceStudio.Services.PlanGeneration;

/// <summary>
/// The queries <see cref="DeterministicPlanBuilder"/> runs itself, beside the stores
/// (docs/nativeaot-data-plan-2026-12.md: the plan rules stay shared, only the queries differ).
/// <see cref="EfPlanBuildQueries"/> holds the EF form; the native device build has a SQL form.
/// Every method is for one owner, named by <c>userId</c>.
/// </summary>
public interface IPlanBuildQueries
{
    /// <summary>The owner's practice rows that name a resource, newest day first.</summary>
    Task<List<PlanResourceUse>> GetResourceUsesAsync(string userId, CancellationToken ct);

    /// <summary>
    /// How many of the owner's words in <paramref name="language"/> each resource maps, by resource ID
    /// (all languages when null).
    /// </summary>
    Task<Dictionary<string, int>> GetResourceVocabularyCountsAsync(
        string userId, string? language, CancellationToken ct);

    /// <summary>
    /// The skill of the owner's most recent practice row that has one, for
    /// <paramref name="resourceId"/> when given; null when there is none.
    /// </summary>
    Task<string?> GetLatestSkillIdAsync(string userId, string? resourceId, CancellationToken ct);

    /// <summary>The activity types of the owner's practice rows dated from <paramref name="from"/> up to, not including, <paramref name="until"/>.</summary>
    Task<List<string>> GetActivityTypesAsync(string userId, DateTime from, DateTime until, CancellationToken ct);

    /// <summary>The activity types of the owner's practice rows dated exactly <paramref name="date"/>.</summary>
    Task<List<string>> GetActivityTypesOnAsync(string userId, DateTime date, CancellationToken ct);

    /// <summary>
    /// The step types of the owner's latest plan in <paramref name="language"/> before
    /// <paramref name="before"/>, without steps past its length; empty when there was none.
    /// </summary>
    Task<List<string>> GetLastPlanActivityTypesAsync(string userId, string? language, DateTime before, CancellationToken ct);

    /// <summary>Which of <paramref name="wordIds"/> are the owner's words in <paramref name="language"/> (all languages when null).</summary>
    Task<List<string>> GetOwnedWordIdsAsync(
        string userId, string? language, IReadOnlyCollection<string> wordIds, CancellationToken ct);

    /// <summary>Whether any of the owner's number drills is due on or before <paramref name="dueBy"/>.</summary>
    Task<bool> AnyNumbersDueAsync(string userId, DateTime dueBy, CancellationToken ct);
}

/// <summary>A practice row's resource and day.</summary>
public readonly record struct PlanResourceUse(string ResourceId, DateTime Date);
