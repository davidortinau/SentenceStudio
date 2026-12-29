using SentenceStudio.Services.Plans;
using System.Reflection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Models.DailyPlanGeneration;

namespace SentenceStudio.Services.PlanGeneration;

public interface ILlmPlanGenerationService
{
    Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default);

    /// <summary>The same on <paramref name="resourceId"/>, the resource today's plan is built on already.</summary>
    Task<DailyPlanResponse?> GeneratePlanAsync(string? resourceId, CancellationToken ct) => GeneratePlanAsync(ct);
}

public class LlmPlanGenerationService : ILlmPlanGenerationService
{
    private readonly IChatClient _chatClient;
    private readonly DeterministicPlanBuilder _deterministicBuilder;
    private readonly ILogger<LlmPlanGenerationService> _logger;

    private static readonly string PromptTemplate;

    static LlmPlanGenerationService()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = "SentenceStudio.Shared.Resources.Prompts.DailyPlanGeneration.scriban";

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
            throw new InvalidOperationException($"Could not find embedded resource: {resourceName}");

        using var reader = new StreamReader(stream);
        PromptTemplate = reader.ReadToEnd();
    }

    public LlmPlanGenerationService(
        IChatClient chatClient,
        DeterministicPlanBuilder deterministicBuilder,
        ILogger<LlmPlanGenerationService> logger)
    {
        _chatClient = chatClient;
        _deterministicBuilder = deterministicBuilder;
        _logger = logger;
    }

    public Task<DailyPlanResponse?> GeneratePlanAsync(CancellationToken ct = default) => GeneratePlanAsync(null, ct);

    public async Task<DailyPlanResponse?> GeneratePlanAsync(string? resourceId, CancellationToken ct)
    {
        try
        {
            _logger.LogInformation("Starting plan generation with deterministic builder");

            // Step 1: Generate deterministic plan (90% of work - fast, reliable, pedagogically sound)
            // Phase B: userProfileId left null so the builder falls back to the
            // legacy IPreferences active-profile lookup. This service is wired
            // only on the MAUI mobile head (single-user); the API uses
            // IDeterministicPlanGenerator + IPlanService instead.
            var planSkeleton = await _deterministicBuilder.BuildPlanAsync(new PlanBuildRequest { PinnedResourceId = resourceId }, ct);

            if (planSkeleton == null)
            {
                _logger.LogWarning("Deterministic plan builder returned null");
                return null;
            }

            _logger.LogInformation("Deterministic plan built: {ActivityCount} activities, {Minutes}min total",
                planSkeleton.Activities.Count, planSkeleton.TotalMinutes);
            _logger.LogInformation("Primary resource: {ResourceTitle} (ID: {ResourceId})",
                planSkeleton.PrimaryResource.Title, planSkeleton.PrimaryResource.Id);

            if (planSkeleton.VocabularyReview != null)
            {
                _logger.LogInformation("Vocab review: {WordCount} words (~{Minutes}min)",
                    planSkeleton.VocabularyReview.WordCount, planSkeleton.VocabularyReview.EstimatedMinutes);
            }

            // Step 2: Convert to DailyPlanResponse format
            var response = new DailyPlanResponse
            {
                Activities = planSkeleton.Activities.Select(a => new PlanActivity
                {
                    ActivityType = a.ActivityType,
                    EstimatedMinutes = a.EstimatedMinutes,
                    Priority = a.Priority,
                    ResourceId = a.ResourceId,
                    SkillId = a.SkillId,
                    VocabWordCount = a.ActivityType == "VocabularyReview" ? planSkeleton.VocabularyReview?.WordCount : null,
                    FocusVocabularyIds = a.FocusVocabularyIds
                }).ToList(),
                FocusVocabularyIds = planSkeleton.FocusVocabularyIds,
                Rationale = BuildRationale(planSkeleton),
                Narrative = planSkeleton.Narrative
            };

            _logger.LogInformation("Plan ready with {ActivityCount} activities", response.Activities.Count);
            _logger.LogInformation("Rationale: {Rationale}", response.Rationale);

            return response;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Plan generation failed");
            return null;
        }
    }

    private string BuildRationale(PlanSkeleton plan)
    {
        var parts = new List<string>();

        // Resource selection rationale
        parts.Add($"Selected \"{plan.PrimaryResource.Title}\" ({plan.PrimaryResource.SelectionReason})");

        // Vocabulary rationale if applicable
        if (plan.VocabularyReview != null)
        {
            parts.Add($"Reviewing {plan.VocabularyReview.WordCount} vocabulary words for spaced repetition practice");
        }

        // Activity sequence rationale
        var activityTypes = string.Join(" → ", plan.Activities.Select(a => a.ActivityType));
        parts.Add($"Following pedagogical sequence: {activityTypes}");

        return string.Join(". ", parts) + ".";
    }
}
