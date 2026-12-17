using System.Globalization;

namespace SentenceStudio.Contracts.Profiles;

/// <summary>
/// The quiz settings in effect for one study language, or for all languages
/// (docs/settings-by-language.md): each is the language's own value, else the value for all
/// languages, else the default.
/// </summary>
public sealed record LearnerQuizSettings(
    string Direction, bool AutoplayWord, bool ShowMnemonic, int AdvanceMs,
    bool PromptText, bool PromptAudio, bool PromptPhoto,
    bool ChoicesHidden, int ChoicesRevealMs, bool ReferenceTranslationsHidden)
{
    /// <summary>The settings of a learner who has chosen nothing.</summary>
    public static LearnerQuizSettings Defaults { get; } = Resolve(LearnerSettingValues.Empty, null);

    /// <param name="language">The study language, or null for the values for all languages.</param>
    public static LearnerQuizSettings Resolve(LearnerSettingValues values, string? language)
    {
        ArgumentNullException.ThrowIfNull(values);
        bool Is(string name) => values.InEffect(language, name).Value == LearnerSettings.Yes;
        int Number(string name) => int.Parse(values.InEffect(language, name).Value, CultureInfo.InvariantCulture);
        var text = Is(LearnerSettings.QuizPromptText);
        var audio = Is(LearnerSettings.QuizPromptAudio);
        var photo = Is(LearnerSettings.QuizPromptPhoto);
        return new LearnerQuizSettings(
            values.InEffect(language, LearnerSettings.QuizDirection).Value,
            Is(LearnerSettings.QuizAutoplayWord), Is(LearnerSettings.QuizMnemonic),
            Number(LearnerSettings.QuizAdvanceMs),
            // A question needs something to show: rows from two devices can leave all three off.
            text || (!audio && !photo), audio, photo,
            Is(LearnerSettings.QuizChoicesHidden), Number(LearnerSettings.QuizChoicesRevealMs),
            Is(LearnerSettings.ReferenceTranslationsHidden));
    }

    /// <summary>A setting's value as a row stores it.</summary>
    public string Stored(string name) => name switch
    {
        LearnerSettings.QuizDirection => Direction,
        LearnerSettings.QuizAutoplayWord => YesNo(AutoplayWord),
        LearnerSettings.QuizMnemonic => YesNo(ShowMnemonic),
        LearnerSettings.QuizAdvanceMs => AdvanceMs.ToString(CultureInfo.InvariantCulture),
        LearnerSettings.QuizPromptText => YesNo(PromptText),
        LearnerSettings.QuizPromptAudio => YesNo(PromptAudio),
        LearnerSettings.QuizPromptPhoto => YesNo(PromptPhoto),
        LearnerSettings.QuizChoicesHidden => YesNo(ChoicesHidden),
        LearnerSettings.QuizChoicesRevealMs => ChoicesRevealMs.ToString(CultureInfo.InvariantCulture),
        LearnerSettings.ReferenceTranslationsHidden => YesNo(ReferenceTranslationsHidden),
        _ => throw new ArgumentException("Not a quiz setting.", nameof(name)),
    };

    public static string YesNo(bool value) => value ? LearnerSettings.Yes : LearnerSettings.No;
}
