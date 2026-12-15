using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace SentenceStudio.Shared.Models;

[Table("DailyPlanCompletions")]
public class DailyPlanCompletion
{
    public string Id { get; set; } = string.Empty;
    public string UserProfileId { get; set; } = string.Empty;

    /// <summary>
    /// The language of the plan this item belongs to (<see cref="DailyPlan.Language"/>); null for
    /// an ad-hoc session and on rows an older client wrote.
    /// </summary>
    public string? Language { get; set; }
    public DateTime Date { get; set; }
    public string PlanItemId { get; set; } = string.Empty;
    public string ActivityType { get; set; } = string.Empty;
    public string? ResourceId { get; set; }
    public string? SkillId { get; set; }
    public bool IsCompleted { get; set; }
    public bool IsArchived { get; set; }
    public DateTime? CompletedAt { get; set; }
    
    /// <summary>
    /// Actual minutes spent on this activity. Updated incrementally as user works.
    /// Can exceed EstimatedMinutes if user takes longer.
    /// </summary>
    public int MinutesSpent { get; set; }
    
    // Fields for plan reconstruction
    public int EstimatedMinutes { get; set; }
    public int Priority { get; set; }
    public string TitleKey { get; set; } = string.Empty;
    public string DescriptionKey { get; set; } = string.Empty;

    /// <summary>
    /// The LLM-generated rationale explaining why this plan was created.
    /// Stored redundantly in all items for the same date for easy reconstruction.
    /// </summary>
    /// <remarks>
    /// Deprecated by the AddDailyPlan migration — the canonical source is the
    /// parent <see cref="DailyPlan.RationaleFacts"/> (language-neutral JSON,
    /// localized at the API edge). This column will be dropped in the
    /// follow-up DropDailyPlanCompletionLegacyColumns migration once
    /// ProgressService and the Blazor dashboard read from DailyPlan instead.
    /// Do not introduce new write sites.
    /// </remarks>
    [Obsolete("Read/write via DailyPlan.RationaleFacts. Column scheduled for removal in DropDailyPlanCompletionLegacyColumns.")]
    public string Rationale { get; set; } = string.Empty;

    /// <summary>
    /// The narrative data model serialized as JSON.
    /// Stored redundantly in all items for the same date for easy reconstruction.
    /// </summary>
    /// <remarks>
    /// Deprecated by the AddDailyPlan migration — see <see cref="Rationale"/>.
    /// </remarks>
    [Obsolete("Read/write via DailyPlan.NarrativeFacts. Column scheduled for removal in DropDailyPlanCompletionLegacyColumns.")]
    public string? NarrativeJson { get; set; }

    // NOTE: Route and RouteParameters are NOT stored - they're derived from ActivityType, 
    // ResourceId, and SkillId during reconstruction using PlanConverter logic.
    // This ensures route logic stays in one place and adapts to future changes.

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
