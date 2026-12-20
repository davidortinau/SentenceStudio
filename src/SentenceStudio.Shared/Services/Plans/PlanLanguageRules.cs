namespace SentenceStudio.Services.Plans;

public static class PlanLanguageRules
{
    /// <summary>
    /// The language a plan is stored under: the target language, trimmed and in the app's own
    /// spelling when it is one of the app's languages ("korean" is "Korean"), so a difference in
    /// letter case never splits a day's plan; null when blank.
    /// </summary>
    public static string? Normalize(string? targetLanguage) =>
        SentenceStudio.Contracts.Profiles.LearnerProfileOptions.NormalizeLanguage(targetLanguage);
}
