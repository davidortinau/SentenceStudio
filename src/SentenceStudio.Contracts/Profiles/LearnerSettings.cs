using System.Collections.ObjectModel;
using System.Globalization;

namespace SentenceStudio.Contracts.Profiles;

/// <summary>
/// The settings a learner can hold for one study language (docs/settings-by-language.md): the
/// one list of their names and allowed values, for every client and the API. A setting either
/// belongs to one language only (level, voice), or has a value for all languages that a
/// language can replace with its own (session length, app language, the quiz settings).
/// </summary>
public static class LearnerSettings
{
    /// <summary>The <c>Language</c> of a row that holds a value for all languages.</summary>
    public const string AllLanguages = "";

    /// <summary>The level the learner says they are at, a <see cref="LanguageLevel"/>.</summary>
    public const string CurrentLevel = "level.current";

    /// <summary>The level the learner is working towards, a <see cref="LanguageLevel"/>.</summary>
    public const string GoalLevel = "level.goal";

    /// <summary>Session length in minutes, one of <see cref="LearnerProfileOptions.SessionMinutes"/>.</summary>
    public const string SessionMinutes = "session.minutes";

    /// <summary>The app's language while studying: <see cref="DisplayNative"/> or <see cref="DisplayTarget"/>.</summary>
    public const string DisplayLanguage = "display.language";

    /// <summary>The app is shown in the learner's native language.</summary>
    public const string DisplayNative = "native";

    /// <summary>The app is shown in the language being studied.</summary>
    public const string DisplayTarget = "target";

    /// <summary>Which side of a word the quiz shows: one of <see cref="QuizDirections"/>.</summary>
    public const string QuizDirection = "quiz.direction";

    /// <summary>Whether the quiz plays the word's audio when a question opens.</summary>
    public const string QuizAutoplayWord = "quiz.autoplay.word";

    /// <summary>Whether a correct answer shows the word's mnemonic image.</summary>
    public const string QuizMnemonic = "quiz.mnemonic";

    /// <summary>How long an answer stays before the next question, in milliseconds (<see cref="IsQuizAdvanceMs"/>).</summary>
    public const string QuizAdvanceMs = "quiz.advance.ms";

    /// <summary>Whether a question may show the word as text.</summary>
    public const string QuizPromptText = "quiz.prompt.text";

    /// <summary>Whether a question may play the word.</summary>
    public const string QuizPromptAudio = "quiz.prompt.audio";

    /// <summary>Whether a question may show the word's photo.</summary>
    public const string QuizPromptPhoto = "quiz.prompt.photo";

    /// <summary>Whether the choices stay hidden until the learner asks for them.</summary>
    public const string QuizChoicesHidden = "quiz.choices.hidden";

    /// <summary>After how long hidden choices show by themselves: one of <see cref="QuizChoicesRevealDelaysMs"/>, 0 for never.</summary>
    public const string QuizChoicesRevealMs = "quiz.choices.reveal.ms";

    /// <summary>Whether a reference sentence's translation stays hidden until tapped.</summary>
    public const string ReferenceTranslationsHidden = "reference.translations.hidden";

    /// <summary>The speech voice for one language: the provider's voice ID (<see cref="IsVoiceId"/>).</summary>
    public const string Voice = "voice";

    /// <summary>Whether the introduction of a tab was answered with "Got it", for all languages (docs/moeum.md, "Milestone 7").</summary>
    public const string IntroStudy = "intro.study";

    public const string IntroLibrary = "intro.library";
    public const string IntroSettings = "intro.settings";
    public const string IntroSam = "intro.sam";

    /// <summary>Whether the learner finished the start, for all languages.</summary>
    public const string StartFinished = "start.finished";

    /// <summary>A yes, written exactly so.</summary>
    public const string Yes = "true";

    /// <summary>A no, written exactly so.</summary>
    public const string No = "false";

    public const string QuizTargetToNative = "TargetToNative";
    public const string QuizNativeToTarget = "NativeToTarget";
    public const string QuizMixed = "Mixed";

    /// <summary>The quiz directions, in the order Settings lists them.</summary>
    public static IReadOnlyList<string> QuizDirections { get; } = [QuizTargetToNative, QuizNativeToTarget, QuizMixed];

    /// <summary>The delays after which hidden choices show by themselves, in milliseconds; 0 is "tap only".</summary>
    public static IReadOnlyList<int> QuizChoicesRevealDelaysMs { get; } = [0, 3000, 5000, 10000];

    /// <summary>The quiz settings: each has a row for all languages, and a default when no row holds a value.</summary>
    public static IReadOnlyList<string> QuizNames { get; } =
    [
        QuizDirection, QuizAutoplayWord, QuizMnemonic, QuizAdvanceMs, QuizPromptText, QuizPromptAudio,
        QuizPromptPhoto, QuizChoicesHidden, QuizChoicesRevealMs, ReferenceTranslationsHidden,
    ];

    /// <summary>Every setting, by name.</summary>
    public static IReadOnlyDictionary<string, LearnerSettingDefinition> Definitions { get; } =
        new ReadOnlyDictionary<string, LearnerSettingDefinition>(new[]
        {
            new LearnerSettingDefinition(CurrentLevel, LearnerSettingAllLanguages.None,
                value => LanguageLevel.TryParse(value, out _)),
            new LearnerSettingDefinition(GoalLevel, LearnerSettingAllLanguages.None,
                value => LanguageLevel.TryParse(value, out _)),
            new LearnerSettingDefinition(SessionMinutes, LearnerSettingAllLanguages.ProfileColumn,
                value => ParseMinutes(value) is { } minutes && LearnerProfileOptions.SessionMinutes.Contains(minutes)),
            new LearnerSettingDefinition(DisplayLanguage, LearnerSettingAllLanguages.ProfileColumn,
                value => value is DisplayNative or DisplayTarget),
            new LearnerSettingDefinition(QuizDirection, LearnerSettingAllLanguages.Row,
                value => QuizDirections.Contains(value), QuizTargetToNative),
            new LearnerSettingDefinition(QuizAutoplayWord, LearnerSettingAllLanguages.Row, IsYesOrNo, Yes),
            new LearnerSettingDefinition(QuizMnemonic, LearnerSettingAllLanguages.Row, IsYesOrNo, Yes),
            new LearnerSettingDefinition(QuizAdvanceMs, LearnerSettingAllLanguages.Row,
                value => ParseMinutes(value) is { } ms && IsQuizAdvanceMs(ms), "2000"),
            new LearnerSettingDefinition(QuizPromptText, LearnerSettingAllLanguages.Row, IsYesOrNo, Yes),
            new LearnerSettingDefinition(QuizPromptAudio, LearnerSettingAllLanguages.Row, IsYesOrNo, Yes),
            new LearnerSettingDefinition(QuizPromptPhoto, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(QuizChoicesHidden, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(QuizChoicesRevealMs, LearnerSettingAllLanguages.Row,
                value => ParseMinutes(value) is { } ms && QuizChoicesRevealDelaysMs.Contains(ms), "0"),
            new LearnerSettingDefinition(ReferenceTranslationsHidden, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(Voice, LearnerSettingAllLanguages.None, IsVoiceId),
            new LearnerSettingDefinition(IntroStudy, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(IntroLibrary, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(IntroSettings, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(IntroSam, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
            new LearnerSettingDefinition(StartFinished, LearnerSettingAllLanguages.Row, IsYesOrNo, No),
        }.ToDictionary(definition => definition.Name, StringComparer.Ordinal));

    /// <summary>
    /// Whether a row may hold <paramref name="value"/> for <paramref name="name"/> in
    /// <paramref name="language"/> (normalized, or <see cref="AllLanguages"/>). A null value is
    /// always allowed for a listed setting: it means the language has no value of its own. A
    /// row for all languages is allowed only for a setting whose all-languages value lives in
    /// the table.
    /// </summary>
    public static bool IsAcceptable(string? name, string? language, string? value)
    {
        if (name is null || language is null || !Definitions.TryGetValue(name, out var definition))
            return false;
        if (language.Length == 0 && definition.AllLanguages != LearnerSettingAllLanguages.Row)
            return false;
        return value is null || definition.IsValue(value);
    }

    private static bool IsYesOrNo(string value) => value is Yes or No;

    /// <summary>A quiz answer stays 1 to 10 seconds, in half seconds.</summary>
    public static bool IsQuizAdvanceMs(int milliseconds) =>
        milliseconds is >= 1000 and <= 10000 && milliseconds % 500 == 0;

    /// <summary>
    /// A speech provider's voice ID: 1 to 64 letters, digits, hyphens or underscores. The list
    /// of voices changes at the provider, so a client checks an ID against the voices offered
    /// when it speaks, not when it stores.
    /// </summary>
    public static bool IsVoiceId(string value) =>
        value.Length is > 0 and <= 64
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    /// <summary>
    /// A stored whole number (a session length, milliseconds), or null when it is not written
    /// plainly ("30", never "030"): every client compares the stored text.
    /// </summary>
    public static int? ParseMinutes(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
        && minutes.ToString(CultureInfo.InvariantCulture) == value ? minutes : null;
}

/// <summary>Where a setting's value for all languages is kept.</summary>
public enum LearnerSettingAllLanguages
{
    /// <summary>The setting belongs to one language; it has no value for all languages.</summary>
    None,

    /// <summary>
    /// A column of the learner's profile (session length, app language), which clients that
    /// predate per-language settings keep reading and writing.
    /// </summary>
    ProfileColumn,

    /// <summary>A row whose language is <see cref="LearnerSettings.AllLanguages"/>.</summary>
    Row,
}

/// <summary>
/// One setting: its name, where its all-languages value lives and what it may hold.
/// <paramref name="Default"/> is the value in effect when no row holds one, for a setting whose
/// all-languages value is a row.
/// </summary>
public sealed record LearnerSettingDefinition(
    string Name, LearnerSettingAllLanguages AllLanguages, Func<string, bool> IsValue, string? Default = null);

/// <summary>
/// One learner's own per-language values, as loaded from their rows. A value that is null (the
/// language was reset to the all-languages value) reads as absent.
/// </summary>
public sealed class LearnerSettingValues
{
    private readonly Dictionary<(string Language, string Name), string> _values;

    /// <summary>No values: an absent learner, or one who has set nothing.</summary>
    public static LearnerSettingValues Empty { get; } = new([]);

    /// <param name="rows">The learner's rows; a null or unlisted value is skipped.</param>
    public LearnerSettingValues(IEnumerable<(string Language, string Name, string? Value)> rows)
    {
        _values = [];
        foreach (var (language, name, value) in rows)
        {
            if (Key(language) is { } key && value is not null && LearnerSettings.IsAcceptable(name, key, value))
                _values[(key, name)] = value;
        }
    }

    /// <summary>
    /// The value <paramref name="language"/> holds for itself, or null. Pass
    /// <see cref="LearnerSettings.AllLanguages"/> for a setting whose all-languages value is a row.
    /// </summary>
    public string? Own(string? language, string name) =>
        Key(language) is { } key && _values.TryGetValue((key, name), out var value) ? value : null;

    private static string? Key(string? language) =>
        language is { Length: 0 } ? language : LearnerProfileOptions.NormalizeLanguage(language);

    /// <summary>
    /// The value in effect for <paramref name="language"/> (null: all languages) of a setting
    /// whose all-languages value is a row: the language's own value, else the row for all
    /// languages, else the setting's default. <c>IsOwn</c>: the language holds its own.
    /// </summary>
    public (string Value, bool IsOwn) InEffect(string? language, string name)
    {
        if (!LearnerSettings.Definitions.TryGetValue(name, out var definition)
            || definition.AllLanguages != LearnerSettingAllLanguages.Row || definition.Default is null)
            throw new ArgumentException("Not a setting with a row for all languages.", nameof(name));
        if (!string.IsNullOrEmpty(language) && Own(language, name) is { } own)
            return (own, true);
        return (Own(LearnerSettings.AllLanguages, name) ?? definition.Default, false);
    }

    /// <summary>The languages that hold their own value for a setting, in ordinal order.</summary>
    public IReadOnlyList<string> LanguagesWithOwn(string name) =>
        _values.Keys.Where(key => key.Name == name && key.Language.Length > 0)
            .Select(key => key.Language).Order(StringComparer.Ordinal).ToArray();
}

/// <summary>
/// The settings in effect for one study language: the language's own value where it has one,
/// otherwise the value for all languages. The <c>IsOwn</c> flags say which, so Settings can mark
/// a row "Only for Korean".
/// </summary>
public sealed record LearnerLanguageSettings(
    string Language,
    int SessionMinutes, bool SessionMinutesIsOwn,
    string DisplayLanguage, bool DisplayLanguageIsOwn,
    LanguageLevel? CurrentLevel, LanguageLevel? GoalLevel)
{
    /// <summary>
    /// Resolves <paramref name="language"/>'s settings from the learner's own values and the
    /// profile columns that hold the values for all languages.
    /// </summary>
    public static LearnerLanguageSettings Resolve(
        LearnerSettingValues own, string language,
        string? nativeLanguage, string? profileDisplayLanguage, int profileSessionMinutes)
    {
        ArgumentNullException.ThrowIfNull(own);
        var key = LearnerProfileOptions.NormalizeLanguage(language)
            ?? throw new ArgumentException("Settings are resolved for a study language.", nameof(language));
        var minutes = LearnerSettings.ParseMinutes(own.Own(key, LearnerSettings.SessionMinutes));
        var display = own.Own(key, LearnerSettings.DisplayLanguage);
        return new LearnerLanguageSettings(
            key,
            minutes ?? profileSessionMinutes, minutes is not null,
            display ?? DisplayChoiceFromProfile(profileDisplayLanguage, nativeLanguage, key), display is not null,
            LanguageLevel.TryParse(own.Own(key, LearnerSettings.CurrentLevel), out var current) ? current : null,
            LanguageLevel.TryParse(own.Own(key, LearnerSettings.GoalLevel), out var goal) ? goal : null);
    }

    /// <summary>
    /// The profile's display language as the two-way choice. "Same as target language" is the
    /// target. A named language is the target only while that language is being studied and is
    /// not the learner's native language; anything else, including none, is the native language.
    /// </summary>
    public static string DisplayChoiceFromProfile(string? profileDisplayLanguage, string? nativeLanguage, string language)
    {
        var stored = profileDisplayLanguage?.Trim();
        if (string.Equals(stored, LearnerProfileOptions.DisplayLanguageSameAsTarget, StringComparison.Ordinal))
            return LearnerSettings.DisplayTarget;
        return string.Equals(stored, language, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(stored, nativeLanguage?.Trim(), StringComparison.OrdinalIgnoreCase)
            ? LearnerSettings.DisplayTarget
            : LearnerSettings.DisplayNative;
    }

    /// <summary>
    /// The current level as a CEFR level (A1 to C2) for what is written or chosen by CEFR level;
    /// null when the language has no current level. A TOPIK level is the CEFR level in the same
    /// position.
    /// </summary>
    public string? CurrentCefr =>
        CurrentLevel is { } level ? LanguageLevelScales.OnScale(level, LanguageLevelScales.Cefr)?.Level : null;

    /// <summary>
    /// The interface culture for these settings: the chosen language's when the interface is
    /// translated into it, English otherwise.
    /// </summary>
    public string InterfaceCulture(string? nativeLanguage)
    {
        var shown = DisplayLanguage == LearnerSettings.DisplayTarget ? Language : nativeLanguage?.Trim();
        return shown is not null && LearnerProfileOptions.InterfaceCultures.TryGetValue(shown, out var culture)
            ? culture
            : LearnerProfileOptions.DefaultInterfaceCulture;
    }
}

/// <summary>
/// What Settings and every reader need of one learner: the profile's languages and its values
/// for all languages, and the learner's own per-language values.
/// </summary>
/// <param name="StudiedLanguage">The language being studied now; null when the profile has none.</param>
/// <param name="Languages">
/// Every language the learner studies (<see cref="LearnerProfileOptions.StudyLanguages"/>), the
/// one being studied included.
/// </param>
public sealed record LearnerSettingsOverview(
    string? NativeLanguage, string? StudiedLanguage, IReadOnlyList<string> Languages,
    string? ProfileDisplayLanguage, int ProfileSessionMinutes, LearnerSettingValues Own)
{
    /// <summary>The settings in effect for <paramref name="language"/>.</summary>
    public LearnerLanguageSettings For(string language) =>
        LearnerLanguageSettings.Resolve(Own, language, NativeLanguage, ProfileDisplayLanguage, ProfileSessionMinutes);

    /// <summary>The settings in effect for the language being studied; null when there is none.</summary>
    public LearnerLanguageSettings? Studied => StudiedLanguage is null ? null : For(StudiedLanguage);

    /// <summary>
    /// The interface culture now: the studied language's choice, or the profile's display
    /// language when no language is being studied.
    /// </summary>
    public string InterfaceCulture =>
        Studied?.InterfaceCulture(NativeLanguage)
        ?? LearnerProfileOptions.DisplayCultureFor(ProfileDisplayLanguage, StudiedLanguage);

    /// <summary>
    /// The app-language choice for all languages: the studied language when the profile says
    /// "Same as target language", the native language otherwise. (A profile that names one
    /// studied language shows it for that language alone; see
    /// <see cref="LearnerLanguageSettings.DisplayChoiceFromProfile"/>.)
    /// </summary>
    public string AllLanguagesDisplayChoice =>
        string.Equals(ProfileDisplayLanguage?.Trim(), LearnerProfileOptions.DisplayLanguageSameAsTarget, StringComparison.Ordinal)
            ? LearnerSettings.DisplayTarget : LearnerSettings.DisplayNative;

    /// <summary>
    /// Where a change to a setting made in Settings goes, for a setting that has a value for all
    /// languages. True: <paramref name="scope"/>'s own value. False: the value for all languages.
    /// A learner with two or more languages who is looking at one of them changes that
    /// language; a learner with one language changes the value for all languages, which every
    /// client reads, unless that language already holds its own value.
    /// </summary>
    /// <param name="scope">The language Settings is showing, or null for All languages.</param>
    public bool WritesOwn(string? scope, string name) =>
        scope is not null && (Languages.Count > 1 || Own.Own(scope, name) is not null);

    /// <summary>
    /// The culture an app-language choice shows for <paramref name="language"/>: the native or
    /// the studied language's when the app is translated into it, English otherwise.
    /// </summary>
    public string CultureFor(string choice, string? language)
    {
        var shown = choice == LearnerSettings.DisplayTarget ? language : NativeLanguage;
        return shown is not null && LearnerProfileOptions.InterfaceCultures.TryGetValue(shown.Trim(), out var culture)
            ? culture : LearnerProfileOptions.DefaultInterfaceCulture;
    }

    /// <summary>
    /// Whether the app language is a choice in <paramref name="scope"/>: always for All
    /// languages, and for a language only when the two choices show different languages (for an
    /// English speaker studying Chinese both show English).
    /// </summary>
    public bool AppLanguageIsAChoice(string? scope) =>
        scope is null
        || CultureFor(LearnerSettings.DisplayNative, scope) != CultureFor(LearnerSettings.DisplayTarget, scope);

    /// <summary>Whether the app is translated into <paramref name="language"/>.</summary>
    public static bool AppIsTranslatedInto(string? language) =>
        language is not null && LearnerProfileOptions.InterfaceCultures.ContainsKey(language.Trim());

    /// <summary>
    /// The profile's display language to store for the all-languages choice: "Same as target
    /// language", or the native language where the app is translated into it (English otherwise).
    /// </summary>
    public string ProfileDisplayLanguageFor(string choice) =>
        choice == LearnerSettings.DisplayTarget
            ? LearnerProfileOptions.DisplayLanguageSameAsTarget
            : LearnerProfileOptions.InterfaceCultures.Keys.FirstOrDefault(listed =>
                string.Equals(listed, NativeLanguage?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "English";
}
