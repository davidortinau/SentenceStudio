namespace SentenceStudio.Services.Progress;

public static class ResourceStudyRules
{
    /// <summary>Also read by the device data layer's override, which has no EF context.</summary>
    public static PlanActivityType? ParseActivity(string? value) =>
        Enum.TryParse<PlanActivityType>(value, ignoreCase: false, out var type)
            && Enum.IsDefined(type)
            ? type : null;
}
