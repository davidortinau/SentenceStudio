namespace SentenceStudio.Shared.Models;

/// <summary>
/// A Self study combination the learner has studied with: its resources and skill, in one
/// language, and when it was last used (Study dashboard redesign, 2026-12-15, "Recent list").
/// Owner-scoped and synced to the owner's devices. Its ID comes from owner, language, resources
/// and skill (<see cref="Services.SyncIds.SelfStudyRecent"/>), so studying the same combination
/// on two devices updates one row.
/// </summary>
public class SelfStudyRecent
{
    public string Id { get; set; } = string.Empty;

    public string UserProfileId { get; set; } = string.Empty;

    /// <summary>The target language the learner was studying (the Recent list shows only the current one).</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>The resource IDs, ordinal-sorted and joined with ","; empty for a skill alone.</summary>
    public string ResourceIds { get; set; } = string.Empty;

    /// <summary>The skill profile, or null for resources alone.</summary>
    public string? SkillId { get; set; }

    /// <summary>UTC instant an activity last started with this combination.</summary>
    public DateTime LastStudiedAt { get; set; }

    /// <summary>UTC instant the combination was first studied.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The resource IDs.</summary>
    public IReadOnlyList<string> ResourceIdList =>
        ResourceIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
