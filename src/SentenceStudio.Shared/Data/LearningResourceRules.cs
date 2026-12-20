namespace SentenceStudio.Data;

public static class LearningResourceRules
{
    /// <summary>
    /// Canonical display ordering for resource lists across the app: smart (system-generated)
    /// resources first, alphabetical by Title within that group; user resources after,
    /// most-recently-updated first. Done in memory so the conditional grouping is provider-agnostic
    /// (Postgres + SQLite) — resource lists are small (tens of rows).
    /// </summary>
    public static List<LearningResource> OrderResourcesSmartFirst(IEnumerable<LearningResource> resources) =>
        resources
            .OrderByDescending(r => r.IsSmartResource)
            .ThenBy(r => r.IsSmartResource ? (r.Title ?? string.Empty) : string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenByDescending(r => r.IsSmartResource ? DateTime.MinValue : r.UpdatedAt)
            .ThenByDescending(r => r.CreatedAt)
            .ToList();
}
