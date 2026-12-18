using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>
/// The automation IDs the Quiz page adds for settings by language, the same on every native
/// head. The page has its own Language row (same choice as the Languages page's),
/// and each quiz control takes the marks of <see cref="NativeLanguageSettingsAccess"/>:
/// <c>Own(Control(name))</c>, <c>Reset(...)</c> and <c>Note(...)</c>.
/// </summary>
public static class NativeQuizSettingsAccess
{
    public const string Scope = "native.settings.quiz.scope";
    public const string ScopeHint = "native.settings.quiz.scope.hint";
    public const string Status = "native.settings.quiz.status";
    public const string Retry = "native.settings.quiz.retry";

    /// <summary>The control of a quiz setting, by the setting's name in <see cref="LearnerSettings"/>.</summary>
    public static string Control(string name) => name switch
    {
        LearnerSettings.QuizDirection => "native.settings.quiz.direction",
        LearnerSettings.QuizAutoplayWord => "native.settings.quiz.autoplay",
        LearnerSettings.QuizMnemonic => "native.settings.quiz.mnemonics",
        LearnerSettings.QuizAdvanceMs => "native.settings.quiz.duration",
        LearnerSettings.QuizPromptText => "native.settings.quiz.text",
        LearnerSettings.QuizPromptAudio => "native.settings.quiz.audio",
        LearnerSettings.QuizPromptPhoto => "native.settings.quiz.photo",
        LearnerSettings.QuizChoicesHidden => "native.settings.quiz.hide-choices",
        LearnerSettings.QuizChoicesRevealMs => "native.settings.quiz.hide-choices-delay",
        LearnerSettings.ReferenceTranslationsHidden => "native.settings.quiz.hide-reference-translations",
        _ => throw new ArgumentException("Not a quiz setting.", nameof(name)),
    };
}

/// <summary>
/// The Quiz page by language, as text, the same on every native head: the Language row the
/// page shares with the Languages page, and what each quiz setting says about languages. A head
/// draws <see cref="SettingsState.Quiz"/> with its own controls and these beside them.
/// </summary>
/// <param name="Scopes">The picker's choices; empty when the learner studies one language or none.</param>
/// <param name="ScopeSelection">The chosen scope: a language, or <see cref="LanguageSettingsView.AllLanguages"/>.</param>
internal sealed record QuizSettingsView(
    IReadOnlyList<LanguageSettingsOption> Scopes, string ScopeSelection, string? ScopeHint,
    IReadOnlyDictionary<string, LanguageSettingsMark> Marks)
{
    /// <summary>The Quiz page's title and its row in the Settings menu.</summary>
    internal const string PageTitleKey = "Settings_QuizSection";

    /// <summary>The mark of a quiz setting; null when it has nothing to say about languages.</summary>
    internal LanguageSettingsMark? Mark(string name) => Marks.GetValueOrDefault(name);

    /// <summary>The resource key of a quiz setting's title, which names it in its reset.</summary>
    internal static string TitleKey(string name) => name switch
    {
        LearnerSettings.QuizDirection => "Settings_PromptLanguageLabel",
        LearnerSettings.QuizAutoplayWord => "Settings_AutoplayAudio",
        LearnerSettings.QuizMnemonic => "Settings_ShowMnemonics",
        LearnerSettings.QuizAdvanceMs => "Settings_AutoAdvanceDurationTitle",
        LearnerSettings.QuizPromptText => "Settings_TextModality",
        LearnerSettings.QuizPromptAudio => "Settings_AudioModality",
        LearnerSettings.QuizPromptPhoto => "Settings_PhotoModality",
        LearnerSettings.QuizChoicesHidden => "Settings_HideQuizChoices",
        LearnerSettings.QuizChoicesRevealMs => "Settings_HideQuizChoicesDelayLabel",
        LearnerSettings.ReferenceTranslationsHidden => "Settings_HideReferenceTranslations",
        _ => throw new ArgumentException("Not a quiz setting.", nameof(name)),
    };

    /// <summary>
    /// The view of <paramref name="overview"/> for <paramref name="scope"/> (null: All
    /// languages), with every text in the current UI language through <paramref name="text"/>.
    /// </summary>
    internal static QuizSettingsView From(
        LearnerSettingsOverview overview, string? scope, Func<string, string> text)
    {
        var (scopes, hint) = LanguageSettingsView.ScopePicker(overview, scope, text);
        var marks = new Dictionary<string, LanguageSettingsMark>(StringComparer.Ordinal);
        foreach (var name in LearnerSettings.QuizNames)
        {
            if (LanguageSettingsMark.For(overview, scope, name, text(TitleKey(name)), text) is { } mark)
                marks[name] = mark;
        }
        return new(scopes, scope ?? LanguageSettingsView.AllLanguages, hint, marks);
    }
}
