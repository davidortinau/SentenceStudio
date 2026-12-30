using Microsoft.AspNetCore.WebUtilities;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.WebUI.Services;

/// <summary>A step of today's plan as a page opens it: its address with everything its activity starts from, and its name.</summary>
public static class PlanStepLink
{
    public static string Url(DailyPlanItem item)
    {
        var route = PlanActivityPresentation.Route(item.ActivityType);
        var query = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        if (item.ActivityType is not (PlanActivityType.VocabularyReview or PlanActivityType.VocabularyGame or PlanActivityType.Cloze or PlanActivityType.NumberDrill)
            && !string.IsNullOrEmpty(item.ResourceId))
            query["resourceId"] = item.ResourceId;
        if (!string.IsNullOrEmpty(item.SkillId))
            query["skillId"] = item.SkillId;
        query["planItemId"] = item.Id;

        if (item.FocusVocabularyIds?.Any() == true)
            query["FocusVocabularyIds"] = string.Join(",", item.FocusVocabularyIds.Where(id => !string.IsNullOrWhiteSpace(id)));

        foreach (var (key, value) in item.RouteParameters ?? [])
            if (key is not ("ResourceId" or "resourceId" or "resourceIds" or "SkillId" or "skillId"))
                query.TryAdd(key, value?.ToString() ?? string.Empty);

        return QueryHelpers.AddQueryString($"/{route}", query);
    }

    /// <summary>The activity as its Study tile names it.</summary>
    public static string Name(BlazorLocalizationService localize, PlanActivityType activity) =>
        StudyBoardRules.Tile(StudyBoardRules.TileRoute(activity)) is { } tile ? localize[tile.LabelKey] : PlanActivityPresentation.Label(localize, activity);
}
