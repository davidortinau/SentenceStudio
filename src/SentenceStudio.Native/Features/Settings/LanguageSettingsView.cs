using System.Globalization;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>One choice of a picker: the value a change sends and the text shown.</summary>
internal sealed record LanguageSettingsOption(string Value, string Title);

/// <summary>
/// One setting drawn as a choice among <paramref name="Options"/>.
/// <paramref name="OnlyFor"/> is "Only for Korean" when the language holds the value itself,
/// and then the reset is offered; <paramref name="Note"/> is the line under it in All languages
/// ("Korean uses its own setting.").
/// </summary>
internal sealed record LanguageSettingsChoice(
    string Name, string Title, IReadOnlyList<LanguageSettingsOption> Options, string Selected,
    string? OnlyFor = null, string? ResetTitle = null, string? ResetAccessibilityText = null,
    string? Note = null);

/// <summary>A study language's row in All languages: its name and its current level.</summary>
internal sealed record LanguageSettingsLanguageRow(string Language, string Title, string Level);

/// <summary>
/// Settings by language as text and choices, the same on every native head: what the web
/// Settings card shows (LanguageStudySettings.razor), decided by
/// <see cref="LearnerSettingsOverview"/>. A head draws it with its own controls.
/// </summary>
/// <param name="Scopes">The picker's choices; empty when the learner studies one language or none.</param>
/// <param name="ScopeSelection">The chosen scope: a language, or <see cref="AllLanguages"/>.</param>
/// <param name="Language">The study language shown; null in All languages.</param>
/// <param name="EachLanguage">All languages only: every study language with its current level.</param>
/// <param name="AppLanguage">Null when the app language is not a choice for the language.</param>
/// <param name="AppLanguageFixed">The language the app is shown in when it is not a choice.</param>
internal sealed record LanguageSettingsView(
    IReadOnlyList<LanguageSettingsOption> Scopes, string ScopeSelection, string? ScopeHint,
    string? Language, string? LanguageTitle,
    IReadOnlyList<LanguageSettingsLanguageRow> EachLanguage,
    LanguageSettingsChoice? CurrentLevel, LanguageSettingsChoice? GoalLevel,
    LanguageSettingsChoice SessionLength,
    LanguageSettingsChoice? AppLanguage, string? AppLanguageFixed, string? AppLanguageNotTranslated,
    string? AppLanguageFooter)
{
    /// <summary>The picker value of All languages, and of "Not set" and "None" in a level picker.</summary>
    internal const string AllLanguages = "";

    internal const string ScopeLabelKey = "LanguageSettings_ScopeLabel";
    // The picker's segment for all languages is the short "All": three segments share a row.
    internal const string AllKey = "LanguageSettings_All";
    internal const string EachLanguageKey = "LanguageSettings_EachLanguage";
    internal const string EachLanguageFooterKey = "LanguageSettings_EachLanguageFooter";
    internal const string StudyKey = "LanguageSettings_Study";

    /// <summary>
    /// The view of <paramref name="overview"/> for <paramref name="scope"/> (null: All
    /// languages), with every text in the current UI language through <paramref name="text"/>.
    /// </summary>
    internal static LanguageSettingsView From(
        LearnerSettingsOverview overview, string? scope, Func<string, string> text)
    {
        string Format(string key, params object[] arguments) =>
            string.Format(CultureInfo.CurrentCulture, text(key), arguments);
        string LanguageName(string language) =>
            LearnerProfileOptions.LanguageNameKey(language) is { } key ? text(key) : language;
        string LevelTitle(LanguageLevel? level, string language) =>
            LanguageLevelScales.ShownFor(level, language) is { } shown
                ? shown.Scale == LanguageLevelScales.Topik ? Format("LanguageSettings_TopikLevel", shown.Level) : shown.Level
                : text("LanguageSettings_LevelNotSet");

        var scopes = overview.Languages.Count > 1
            ? overview.Languages.Select(language => new LanguageSettingsOption(language, LanguageName(language)))
                .Prepend(new(AllLanguages, text(AllKey))).ToArray()
            : [];
        var settings = scope is null ? null : overview.For(scope);

        LanguageSettingsChoice Level(string name, string titleKey, string noneKey, LanguageLevel? level) => new(
            name, text(titleKey),
            [new(AllLanguages, text(noneKey)),
                .. LanguageLevelScales.LevelsFor(scope).Select(option =>
                    new LanguageSettingsOption(option.Stored, LevelTitle(option, scope!)))],
            // On the language's own scale, whatever scale it was chosen on.
            LanguageLevelScales.ShownFor(level, scope)?.Stored ?? AllLanguages);

        // "Only for Korean" with its reset on a language's own value; in All languages, which
        // languages hold their own.
        LanguageSettingsChoice Marked(LanguageSettingsChoice choice, bool isOwn)
        {
            if (isOwn)
                return choice with
                {
                    OnlyFor = Format("LanguageSettings_OnlyFor", LanguageName(scope!)),
                    ResetTitle = text("LanguageSettings_ResetToAll"),
                    ResetAccessibilityText = Format("LanguageSettings_ResetAccessibility", choice.Title),
                };
            if (scope is not null)
                return choice;
            var own = overview.Languages.Where(language => overview.Own.Own(language, choice.Name) is not null)
                .Select(LanguageName).ToArray();
            return own.Length == 0 ? choice : choice with
            {
                Note = Format(own.Length == 1 ? "LanguageSettings_UsesOwnOne" : "LanguageSettings_UsesOwnMany",
                    string.Join(", ", own)),
            };
        }

        var minutes = settings?.SessionMinutes ?? overview.ProfileSessionMinutes;
        // The listed lengths, and the stored one when it is not among them.
        IEnumerable<int> lengths = LearnerProfileOptions.SessionMinutes.Contains(minutes)
            ? LearnerProfileOptions.SessionMinutes
            : LearnerProfileOptions.SessionMinutes.Append(minutes).Order();
        var sessionLength = Marked(new(LearnerSettings.SessionMinutes, text("LanguageSettings_SessionLength"),
            [.. lengths.Select(length => new LanguageSettingsOption(
                length.ToString(CultureInfo.InvariantCulture), Format("LanguageSettings_Minutes", length)))],
            minutes.ToString(CultureInfo.InvariantCulture)), settings?.SessionMinutesIsOwn == true);

        // A choice is named by the language it shows: the native language, or English where the
        // app has no translation for it; the studied language, or in All languages "Language I study".
        var native = overview.NativeLanguage?.Trim();
        var nativeTitle = LanguageName(LearnerSettingsOverview.AppIsTranslatedInto(native) ? native! : "English");
        var isChoice = overview.AppLanguageIsAChoice(scope);
        var appLanguage = isChoice
            ? Marked(new(LearnerSettings.DisplayLanguage, text("LanguageSettings_AppLanguage"),
                [
                    new(LearnerSettings.DisplayNative, nativeTitle),
                    new(LearnerSettings.DisplayTarget,
                        scope is null ? text("LanguageSettings_AppLanguageStudied") : LanguageName(scope)),
                ],
                settings?.DisplayLanguage ?? overview.AllLanguagesDisplayChoice), settings?.DisplayLanguageIsOwn == true)
            : null;

        return new(
            scopes, scope ?? AllLanguages,
            scopes.Length == 0 ? null : scope is null
                ? text("LanguageSettings_ScopeHintAll")
                : Format("LanguageSettings_ScopeHintLanguage", LanguageName(scope)),
            scope, scope is null ? null : LanguageName(scope),
            scope is null
                ? [.. overview.Languages.Select(language => new LanguageSettingsLanguageRow(
                    language, LanguageName(language), LevelTitle(overview.For(language).CurrentLevel, language)))]
                : [],
            settings is null ? null : Level(LearnerSettings.CurrentLevel, "LanguageSettings_CurrentLevel",
                "LanguageSettings_LevelNotSet", settings.CurrentLevel),
            settings is null ? null : Level(LearnerSettings.GoalLevel, "LanguageSettings_GoalLevel",
                "LanguageSettings_GoalNone", settings.GoalLevel),
            sessionLength,
            appLanguage,
            isChoice ? null : nativeTitle,
            scope is not null && !LearnerSettingsOverview.AppIsTranslatedInto(scope)
                ? Format("LanguageSettings_AppLanguageNotTranslated", LanguageName(scope)) : null,
            scope is null ? text("LanguageSettings_AppLanguageFooter") : null);
    }
}
