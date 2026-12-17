using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Api.Coach.Tools;

/// <summary>
/// The study settings in effect for the language the learner is studying
/// (docs/settings-by-language.md), as Sam's read tools report them and its settings card names
/// them: the language's own value where it has one, otherwise the value for all languages.
/// </summary>
/// <param name="AppLanguage">The language the app is shown in now, by name.</param>
/// <param name="AppLanguageIsOwn">True when the app language is the studied language's own choice.</param>
/// <param name="SessionMinutes">The session length the plan is made for.</param>
/// <param name="SessionMinutesIsOwn">True when the session length is the studied language's own.</param>
/// <param name="AllLanguagesSessionMinutes">The session length for all languages.</param>
/// <param name="CurrentLevel">The current level on the studied language's scale; null when none is set.</param>
/// <param name="GoalLevel">The goal level on the studied language's scale; null when none is set.</param>
public sealed record CoachStudySettings(
    string AppLanguage, bool AppLanguageIsOwn,
    int SessionMinutes, bool SessionMinutesIsOwn, int AllLanguagesSessionMinutes,
    string? CurrentLevel, string? GoalLevel)
{
    /// <summary>
    /// Reads the settings in effect from the learner's overview. A learner who studies no
    /// language has the values for all languages and no level.
    /// </summary>
    public static CoachStudySettings From(LearnerSettingsOverview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        var studied = overview.Studied;
        return new CoachStudySettings(
            AppLanguage: LanguageOfCulture(overview.InterfaceCulture),
            AppLanguageIsOwn: studied?.DisplayLanguageIsOwn ?? false,
            SessionMinutes: studied?.SessionMinutes ?? overview.ProfileSessionMinutes,
            SessionMinutesIsOwn: studied?.SessionMinutesIsOwn ?? false,
            AllLanguagesSessionMinutes: overview.ProfileSessionMinutes,
            CurrentLevel: LevelText(studied?.CurrentLevel, overview.StudiedLanguage),
            GoalLevel: LevelText(studied?.GoalLevel, overview.StudiedLanguage));
    }

    /// <summary>
    /// A level as <paramref name="language"/> shows it, on the language's own scale whatever
    /// scale it was stored on: "TOPIK 3" for Korean, "B1" otherwise. Null for no level.
    /// </summary>
    public static string? LevelText(LanguageLevel? level, string? language) =>
        LanguageLevelScales.ShownFor(level, language) is { } shown ? LevelText(shown) : null;

    /// <summary>A level on the scale it carries: "TOPIK 3" or "B1".</summary>
    public static string LevelText(LanguageLevel level) =>
        level.Scale == LanguageLevelScales.Topik ? "TOPIK " + level.Level : level.Level;

    // Every interface culture is the culture of a language the app is translated into; English
    // is the one shown when a language has no translation.
    private static string LanguageOfCulture(string culture) =>
        LearnerProfileOptions.InterfaceCultures.Where(pair => pair.Value == culture)
            .Select(pair => pair.Key).FirstOrDefault() ?? "English";
}
