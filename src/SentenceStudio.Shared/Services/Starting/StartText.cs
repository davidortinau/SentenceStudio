using System.Globalization;

namespace SentenceStudio.Services.Starting;

/// <summary>
/// What a screen of the start says, the same on every client. <paramref name="Second"/> is the quiet button under
/// the main one; null where there is none.
/// </summary>
public sealed record StartScreenText(string Title, string? Body, string? Main, string? Second, string? Note = null);

/// <summary>The start's texts. The words to tap have their lines in <see cref="StartWordGroup.TitleKey"/>.</summary>
public static class StartText
{
    /// <summary>The coloured half of the first screen.</summary>
    public static (string Headline, string Tagline) Welcome(Func<string, string> text) => (text("Start_Headline"), text("Start_Tagline"));

    /// <summary>The names of the two choices on the first screen.</summary>
    public static (string Learning, string ExplainIn) Languages(Func<string, string> text) => (text("Start_Learning"), text("Start_ExplainIn"));

    public static StartScreenText Screen(StartState state, Func<string, string> text) => state.Step switch
    {
        StartStep.Open => new(text("Start_FirstQuestions"), null, text("Start_StartMountain"),
            state.SignedIn ? null : text("Start_SignInOrCreate")),
        StartStep.Words => new(text("Start_TapTitle"), text("Start_TapHint"), text("Start_Enough"), text("Start_Skip")),
        StartStep.Account => new(Counted(state.WordCount, text, "Start_KeepTitleNone", "Start_KeepTitleOne", "Start_KeepTitle"),
            text("Start_KeepBody"), text("Start_UseEmail"), null, state.WordCount == 0 ? null : text("Start_WordsWait")),
        StartStep.Question => new(Counted(state.WordCount, text, "Start_AddQuestion", "Start_AddQuestionOne", "Start_AddQuestion"), null,
            text(state.WordCount == 1 ? "Start_AddYesOne" : "Start_AddYes"), text("Start_AddNo")),
        StartStep.Saving => Waiting(text("Start_Saving"), state, text),
        _ => Waiting(text("Start_Checking"), state, text),
    };

    /// <summary>"12 words" beside the small mountain.</summary>
    public static string Count(int words, Func<string, string> text) =>
        Counted(words, text, "Start_WordCount", "Start_WordCountOne", "Start_WordCount");

    /// <summary>A word's button for a screen reader: the word and what it means. That it is tapped is the button's state.</summary>
    public static string Spoken(StartWord word, Func<string, string> text) =>
        string.Format(CultureInfo.CurrentCulture, text("Start_WordSpoken"), word.Term, word.Meaning);

    private static StartScreenText Waiting(string title, StartState state, Func<string, string> text) => state.Problem switch
    {
        StartProblem.None => new(title, null, null, null),
        StartProblem.Offline => new(title, text("Start_Offline"), text("Start_Retry"), null),
        StartProblem.NoStarterWords => new(title, text("Start_NoStarterWords"), text("Start_Retry"), text("Start_Continue")),
        _ => new(title, text("Start_NotSaved"), text("Start_Retry"), null),
    };

    private static string Counted(int count, Func<string, string> text, string none, string one, string many) => count switch
    {
        0 when none != many => text(none),
        1 => text(one),
        _ => string.Format(CultureInfo.CurrentCulture, text(many), count.ToString("N0", CultureInfo.CurrentCulture)),
    };
}
