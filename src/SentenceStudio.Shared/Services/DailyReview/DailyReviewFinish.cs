using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SentenceStudio.Services.DailyReview;

/// <summary>What comes after the first thing to do, on the start screen.</summary>
public sealed record DailyReviewStartPart(string Label, string Title, string? Body = null);

/// <summary>
/// The start screen: the first thing to do, large, and quietly what comes after it. It names no word,
/// because naming one here would answer a question that is about to be asked.
/// </summary>
public sealed record DailyReviewStart(string Title, string? Body, string Button, ImmutableArray<DailyReviewStartPart> After);

/// <summary>One answer on the finish screen: what was typed, or the right one, with the places that differ marked.</summary>
public sealed record DailyReviewFinishRow(string Label, ImmutableArray<AnswerCell> Cells, bool IsRight, string Spoken);

/// <summary>A word on the finish screen: its answers, when it comes back, and its speed when that is worth saying.</summary>
public sealed record DailyReviewFinishWord(string Word, string Meaning, string When, ImmutableArray<DailyReviewFinishRow> Rows, string? Speed = null);

/// <summary>
/// The finish screen of one session, made only from what the learner did in it.
/// <see cref="Next"/>, what to do next, is always the rules' own: grammar is never left to AI.
/// <see cref="Feedback"/> is what they say of the answers when AI writes nothing usable from
/// <see cref="Facts"/>. <see cref="PutRight"/>: something missed was then answered right.
/// </summary>
public sealed record DailyReviewFinish(string Headline, string? Feedback, string? Next, ImmutableArray<DailyReviewFinishWord> Words, int More,
    string? SameWord, string? SameForm, string Facts, bool PutRight = false);

/// <summary>
/// Makes the finish screen (docs/daily-review-plan.md, "The design revision"). Everything it says is
/// true of this session's answers. It never says a word is learned, because only a later day shows
/// that, and never praises finishing quickly.
/// </summary>
public static class DailyReviewFinishing
{
    public const int MostWords = 3;

    /// <summary>A recall this much faster than the last one is worth saying.</summary>
    private const double Faster = 0.8;

    private static readonly DailyReviewStepKind[] Typed = [DailyReviewStepKind.Recall, DailyReviewStepKind.TypeForm];

    /// <param name="known">The learner's Known verbs, for one that changes the same way.</param>
    public static DailyReviewFinish Make(DailyReviewText text, DailyReviewSession session, IReadOnlyList<DailyReviewWordFacts> known)
    {
        var state = session.State;
        var today = DailyReviewRules.ParseDay(state.Day) ?? default;
        var words = session.Words.Select(word => new Told(word, [.. state.Given.Where(given => given.WordId == word.WordId)],
            state.Outcomes.FirstOrDefault(outcome => outcome.WordId == word.WordId))).Where(word => word.Given.Length > 0).ToList();
        var (lead, headline, detail) = Lead(text, state, words, today);
        var next = Next(text, state, words, lead);
        var same = Same(state, words, lead, known);
        // The word the headline is about comes first, then the new ones, then the rest.
        var shown = words.OrderBy(word => word == lead ? 0 : word.IsNew ? 1 : 2).ToList();
        return new(headline, detail, next,
            [.. shown.Take(MostWords).Select(word => Word(text, state, word, today))], Math.Max(0, shown.Count - MostWords),
            same?.Word, same?.Form, Facts(text, state, shown, headline, today), words.Any(word => word.Fixed is not null));
    }

    private sealed record Told(DailyReviewWordInfo Info, ImmutableArray<DailyReviewGiven> Given, DailyReviewOutcome? Outcome)
    {
        public string Name => Info.Target;
        public bool IsNew => Given.Any(given => given.Stage == DailyReviewStage.New);
        public DailyReviewGiven? Missed => Given.FirstOrDefault(given => Typed.Contains(given.Kind) && given.Verdict == DailyReviewVerdict.Wrong)
            ?? Given.FirstOrDefault(given => given.Verdict == DailyReviewVerdict.Wrong);

        /// <summary>A form missed earlier and then written without help in the mix.</summary>
        public (DailyReviewGiven First, DailyReviewGiven Then)? Fixed =>
            Given.FirstOrDefault(given => given is { Kind: DailyReviewStepKind.TypeForm, Stage: DailyReviewStage.Mix, Verdict: DailyReviewVerdict.Right }) is { } then
            && Given.FirstOrDefault(given => given is { Kind: DailyReviewStepKind.TypeForm, Verdict: DailyReviewVerdict.Wrong } && given.Stage != DailyReviewStage.Mix
                && FormOf(given) == FormOf(then)) is { } first ? (first, then) : null;

        // A form can be right in two spellings (봤어요, 보았어요), so it is told by the step's own form.
        private static string FormOf(DailyReviewGiven given) => given.StepId[(given.StepId.LastIndexOf(':') + 1)..];

        public DailyReviewGiven? Recalled => Given.FirstOrDefault(given =>
            given is { Kind: DailyReviewStepKind.Recall, Stage: DailyReviewStage.Returning, Verdict: DailyReviewVerdict.Right, Overridden: false });

        public DateOnly? LastWorked => Info.Earlier?.Day ?? DailyReviewRules.ParseDay(Info.Row?.PickedOn);
        public bool AllRight(DailyReviewStage stage) => Given.Any(given => given.Stage == stage && given.Verdict == DailyReviewVerdict.Right)
            && Given.All(given => given.Stage != stage || given.Verdict != DailyReviewVerdict.Wrong && !given.Overridden);
    }

    private static (Told? Word, string Headline, string? Detail) Lead(DailyReviewText text, DailyReviewState state, List<Told> words, DateOnly today)
    {
        var missed = words.Where(word => word.Missed is not null).ToList();
        if (state.IsConjugation || state.IsQuickPass)
            return missed.FirstOrDefault(word => Telling(text, state, word) is { Kind: DailyReviewStepKind.TypeForm }) is { } form && Telling(text, state, form) is { } told
                ? (form, text.Format("DailyReview_LookAgain", told.Answer), Wrote(text, told))
                : missed.FirstOrDefault() is { } again ? (again, text.Format("DailyReview_LookAgain", again.Name), Wrote(text, again.Missed!))
                : (words.FirstOrDefault(), state.IsConjugation ? text["DailyReview_EveryForm"] : text.Count("DailyReview_AllThisTime", words.Count), null);
        if (words.FirstOrDefault(word => word.Fixed is not null) is { Fixed: { } fix } better)
            return (better, text.Format("DailyReview_Fixed", fix.Then.Answer), fix.First.Input.Length > 0
                ? text.Format("DailyReview_FixedBody", fix.First.Input, fix.Then.Answer) : text.Format("DailyReview_FixedUnknown", fix.Then.Answer));
        if (words.FirstOrDefault(word => word.Recalled is not null && word.LastWorked < today) is { } remembered)
            return (remembered, today.DayNumber - remembered.LastWorked!.Value.DayNumber is > 1 and var days
                ? text.Format("DailyReview_Remembered", remembered.Name, days) : text.Format("DailyReview_RememberedOne", remembered.Name),
                missed.FirstOrDefault(word => word != remembered) is { } other ? text.Format("DailyReview_RememberedBut", other.Name) : text["DailyReview_RememberedBody"]);
        if (words.FirstOrDefault(word => word is { Outcome.MissedBefore: true, Missed: null } && word.AllRight(DailyReviewStage.Returning)) is { } righted)
            return (righted, text.Format("DailyReview_ThisTime", righted.Name), text["DailyReview_ThisTimeBody"]);
        if (words.FirstOrDefault(word => word is { IsNew: true, Missed: null } && word.AllRight(DailyReviewStage.New)) is { } well)
            return (well, text.Format("DailyReview_WentWell", well.Name), text["DailyReview_WentWellBody"]);
        if (missed.Count == 0)
            return (words.FirstOrDefault(), text.Count("DailyReview_Practiced", words.Count), null);
        return (missed[0], missed.Count switch
        {
            1 => text.Format("DailyReview_AnotherDayOne", missed[0].Name),
            2 when words.Count == 2 => text["DailyReview_AnotherDayBoth"],
            var count => text.Format("DailyReview_AnotherDay", count),
        }, Wrote(text, Telling(text, state, missed[0])!));
    }

    /// <summary>The miss that teaches the most: a form with a rule behind it, else the first.</summary>
    private static DailyReviewGiven? Telling(DailyReviewText text, DailyReviewState state, Told word) =>
        word.Given.FirstOrDefault(given => given is { Kind: DailyReviewStepKind.TypeForm, Verdict: DailyReviewVerdict.Wrong } && given.Stage != DailyReviewStage.Mix
            && Rule(text, state, given) is not null) ?? word.Missed;

    /// <summary>The rule behind a missed form; null when the stem was typed right and the mistake is elsewhere.</summary>
    private static string? Rule(DailyReviewText text, DailyReviewState state, DailyReviewGiven given) =>
        state.Steps.FirstOrDefault(step => step.Id == given.StepId) is { } step
            ? text.Reason(step, given.Input.Length > 0 ? AnswerComparison.Of(given.Input, given.Answer) : null) : null;

    private static string? Wrote(DailyReviewText text, DailyReviewGiven missed) =>
        Typed.Contains(missed.Kind) && missed.Input.Length > 0 ? text.Format("DailyReview_WroteFor", missed.Input, missed.Answer) : null;

    /// <summary>What to do next: the rule behind the miss, or one small thing for the word itself.</summary>
    private static string? Next(DailyReviewText text, DailyReviewState state, List<Told> words, Told? lead)
    {
        // A form missed for a rule teaches the most; said of another word than the large text, it is named.
        foreach (var other in words.OrderBy(word => word == lead ? 0 : 1))
            if (other.Given.Where(given => given is { Kind: DailyReviewStepKind.TypeForm, Verdict: DailyReviewVerdict.Wrong })
                    .Select(given => Rule(text, state, given)).FirstOrDefault(rule => rule is not null) is { } rule)
                return other == lead ? rule : text.Format("DailyReview_RuleFor", other.Name, rule);
        var word = lead?.Missed is not null ? lead : words.FirstOrDefault(word => word.Missed is not null) ?? lead;
        if (word is null)
            return null;
        var use = state.IsConjugation || state.IsQuickPass || word.Outcome is not { NextVisitOn: not null } ? "DailyReview_TryUsingNow" : "DailyReview_TryUsing";
        if (word.Missed is not { } missed)
            return text.Format(use, word.Name);
        return missed.Kind == DailyReviewStepKind.Sentence ? text.Format(use, word.Name) : text.Format("DailyReview_SayAloud", missed.Kind == DailyReviewStepKind.TypeForm ? missed.Answer : word.Name);
    }

    private static DailyReviewFinishWord Word(DailyReviewText text, DailyReviewState state, Told word, DateOnly today)
    {
        var rows = ImmutableArray.CreateBuilder<DailyReviewFinishRow>();
        var missed = word.Fixed is { } righted ? righted.First : Telling(text, state, word) is { } told && Typed.Contains(told.Kind) ? told : null;
        if (missed is not null)
        {
            var compared = AnswerComparison.Of(missed.Input, missed.Answer);
            if (missed.Input.Length > 0)
                rows.Add(new(text["DailyReview_FirstTry"], compared.Wrote, false, text.Format("DailyReview_YouWroteSpoken", missed.Input)));
            // Put right in the mix, it is what was written there: a form can be right in two spellings.
            var then = word.Fixed?.Then.Answer;
            rows.Add(new(text[then is null ? "DailyReview_CorrectAnswer" : "DailyReview_InTheMix"],
                missed.Input.Length > 0 && (then ?? missed.Answer) == missed.Answer ? compared.Correct : Marked(then ?? missed.Answer), true,
                text.Format(then is null ? "DailyReview_CorrectAnswerSpoken" : "DailyReview_YouWroteSpoken", then ?? missed.Answer)));
        }
        else if (word.Given.FirstOrDefault(given => Typed.Contains(given.Kind) && given is { Verdict: DailyReviewVerdict.Right, Input.Length: > 0 }) is { } right)
            rows.Add(new(text["DailyReview_Today"], Marked(right.Input), true, text.Format("DailyReview_YouWroteSpoken", right.Input)));
        return new(word.Name, word.Info.Meaning, state.IsConjugation ? string.Empty
            : state.IsQuickPass ? text[word.Missed is null ? "DailyReview_RightThisTime" : "DailyReview_StillToLearn"] : When(text, word.Outcome, today),
            rows.ToImmutable(), Speed(text, word, today));
    }

    private static ImmutableArray<AnswerCell> Marked(string answer) => [.. AnswerComparison.Cells(answer).Select(cell => new AnswerCell(cell, true))];

    /// <summary>When a word comes back: tomorrow, a weekday within the week, or a date.</summary>
    public static string When(DailyReviewText text, DailyReviewOutcome? outcome, DateOnly today)
    {
        if (outcome is null)
            return string.Empty;
        if (DailyReviewRules.ParseDay(outcome.NextVisitOn) is not { } day)
            return text["DailyReview_QuizTakesOver"];
        var days = day.DayNumber - today.DayNumber;
        return days <= 1 ? text["DailyReview_BackTomorrow"]
            : text.Format("DailyReview_BackOn", day.ToString(days < 7 ? "dddd" : "M", CultureInfo.CurrentCulture));
    }

    /// <summary>Only for one word against its own last time, both recalled right, and clearly faster.</summary>
    private static string? Speed(DailyReviewText text, Told word, DateOnly today)
    {
        if (word is not { Recalled: { ResponseTimeMs: > 0 } now, Info.Earlier: { RecalledOn: { } on, RecallMs: > 0 and var before } } || now.ResponseTimeMs > before * Faster)
            return null;
        var (seconds, then) = (Seconds(now.ResponseTimeMs), Seconds(before));
        return seconds >= then ? null : text.Format("DailyReview_Speed", seconds,
            on.ToString(today.DayNumber - on.DayNumber < 7 ? "dddd" : "M", CultureInfo.CurrentCulture), then);
    }

    private static int Seconds(int ms) => Math.Max(1, (int)Math.Round(ms / 1000.0, MidpointRounding.AwayFromZero));

    /// <summary>A Known word whose stem changes by the same rule, in the form this session was about.</summary>
    private static (string Word, string Form)? Same(DailyReviewState state, List<Told> words, Told? lead, IReadOnlyList<DailyReviewWordFacts> known)
    {
        var mine = words.Select(word => KoreanFormRules.Read(word.Info.Target, word.Info.Lemma, word.Info.PartOfSpeech, word.Info.Meaning)?.Dictionary)
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var word in words.OrderBy(word => word == lead ? 0 : word.IsNew ? 1 : 2))
        {
            if (KoreanFormRules.Read(word.Info.Target, word.Info.Lemma, word.Info.PartOfSpeech, word.Info.Meaning) is not { } read
                || read.Class is KoreanStemClass.Regular or KoreanStemClass.Ha)
                continue;
            var form = state.Steps.FirstOrDefault(step => step.Id == word.Missed?.StepId)?.Form ?? KoreanForm.PolitePresent;
            var like = known.Select(other => KoreanFormRules.Read(other.Target, other.Lemma, other.PartOfSpeech, other.Meaning)).OfType<KoreanPredicate>()
                .Where(other => other.Class == read.Class && !mine.Contains(other.Dictionary))
                .Select(other => (other.Dictionary, Form: KoreanFormRules.Make(other, form) is { } made && !KoreanFormRules.KeepsStem(other, made)
                    ? made : KoreanFormRules.Make(other, KoreanForm.PolitePresent) is { } polite && !KoreanFormRules.KeepsStem(other, polite) ? polite : null))
                .Where(other => other.Form is not null).OrderBy(other => other.Dictionary.Length).ThenBy(other => other.Dictionary, StringComparer.Ordinal).FirstOrDefault();
            if (like.Form is { } found)
                return (like.Dictionary, found);
        }
        return null;
    }

    private static string Facts(DailyReviewText text, DailyReviewState state, List<Told> words, string headline, DateOnly today)
    {
        var facts = new StringBuilder();
        facts.AppendLine(CultureInfo.InvariantCulture, $"The screen already says, in large letters: {headline}");
        if (words.Where(word => word.Missed is not null).MaxBy(word => word.Given.Count(given => given.Verdict == DailyReviewVerdict.Wrong)) is { } hardest)
            facts.AppendLine(CultureInfo.InvariantCulture, $"Hardest today, so the thing to watch: {hardest.Name}");
        foreach (var word in words)
        {
            facts.AppendLine(CultureInfo.InvariantCulture, $"Word: {word.Name} ({word.Info.Meaning}), {(word.IsNew ? "worked on for the first time today" : "practiced on an earlier day")}.");
            foreach (var given in word.Given)
                facts.AppendLine(CultureInfo.InvariantCulture, $"- {Asked(given.Kind)}{(given.Stage == DailyReviewStage.Mix ? ", again at the end" : string.Empty)}: {given.Verdict switch
                {
                    DailyReviewVerdict.Right => given.Input.Length > 0 ? $"right, answered \"{given.Input}\"" : "right",
                    DailyReviewVerdict.Wrong => given.Input.Length > 0 ? $"wrong, answered \"{given.Input}\", the right answer is \"{given.Answer}\"" : $"did not know it, the right answer is \"{given.Answer}\"",
                    _ => "not graded",
                }}");
            if (!state.IsConjugation && !state.IsQuickPass && word.Outcome is not null)
                facts.AppendLine(CultureInfo.InvariantCulture, $"- {When(text, word.Outcome, today)}");
        }
        return facts.ToString();
    }

    private static string Asked(DailyReviewStepKind kind) => kind switch
    {
        DailyReviewStepKind.Meaning or DailyReviewStepKind.MixMeaning => "Chose what it means",
        DailyReviewStepKind.MeaningForm => "Chose which word a conjugated form comes from",
        DailyReviewStepKind.Recall => "Typed the word from its meaning",
        DailyReviewStepKind.SpotForms => "Picked its real forms among wrong ones",
        DailyReviewStepKind.TypeForm => "Typed a conjugated form",
        DailyReviewStepKind.MixWord => "Chose the word for its meaning",
        _ => "Wrote a sentence of their own with it",
    };
}

/// <summary>
/// The lines on the finish screen that speak to this learner about today, written by AI from the
/// session's facts: feedback and encouragement. <see cref="Read"/> refuses lines that claim more than
/// happened. They never explain grammar; <see cref="DailyReviewFinish.Next"/> does.
/// </summary>
public static partial class DailyReviewNotes
{
    public const int Longest = 320;

    // What only a later day can show.
    private static readonly string[] Never = ["mastered", "mastery", "learned", "learnt", "memorized", "perfect", "fastest", "마스터", "완벽", "외웠"];

    // Said of an answer put right; false when none was.
    private static readonly string[] Righted = ["fixed", "fixing", "corrected", "caught", "catching", "바로잡", "고쳤", "고쳐", "고친"];

    private const string KoreanExamples = """
        You wrote 드러요 first, then got 들어요 on your own a few minutes later.
        Catching your own slip like that is how it starts to stick.

        도와요 came out right even though 돕다 gave you trouble at first.
        That's the hard form of it, so tomorrow's review starts from a good place.
        """;

    // Without words of the language: one would be copied into the note.
    private const string OtherExamples = """
        You were one letter off the first time, then wrote it right on your own a few minutes later.
        Catching your own slip like that is how it starts to stick.

        You used it in a sentence about your own week, even though it gave you trouble at first.
        That's the hard part of it, so tomorrow's review starts from a good place.
        """;

    public static string Prompt(string facts, string targetLanguage, string noteLanguage) =>
        $"""
        You are a warm, exact {targetLanguage} tutor. A learner just finished a short review and reads your note on the last screen. Write it in {noteLanguage}{(noteLanguage == "Korean" ? ", in the polite 해요 style" : ", speaking to them as \"you\"")}.

        Write exactly two lines:
        Line 1: one sentence, 20 words at most, about the most telling thing they did, quoting their own answer. If something was missed and later answered right, that; else the best thing they got right; if nothing went right, what was close about their answer, kindly.
        Line 2: one sentence, 14 words at most, of encouragement that follows from line 1. Not general praise.

        {(DailyReviewRules.HasForms(targetLanguage) ? string.Empty : $"Put every {targetLanguage} word in double quotation marks.\n")}Never explain grammar, spelling rules or how a word changes: the screen explains that itself. Do not repeat the large text. Quote {targetLanguage} only as written in the facts. Say something was fixed or corrected only when the facts show a wrong answer and later a right one for it. Never say or suggest a word is learned, mastered or perfect. Say nothing about speed, scores or streaks. Sound like a person: plain words, no lists, no markdown, no emoji.

        Examples of the tone:
        {(DailyReviewRules.HasForms(targetLanguage) ? KoreanExamples : OtherExamples)}

        Facts:
        {facts}
        """;

    /// <summary>
    /// The lines, or null when they are too long, claim what did not happen or nobody can know yet, or
    /// name words of the language being learned that are not in the facts.
    /// </summary>
    public static string? Read(string? answer, DailyReviewFinish finish, bool noteIsKorean, string targetLanguage = "Korean")
    {
        var note = string.Join(" ", (answer ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim('*', '`', ' ');
        if (note.Length is < 20 or > Longest || note.Contains("**", StringComparison.Ordinal) || note.Any(c => c is '#' or '{' or '<' or 'ㅡ' or 'ㄹ' or 'ㅂ' or 'ㄷ' or 'ㅅ')
            || Says(note, Never) || !finish.PutRight && Says(note, Righted))
            return null;
        // Asked for in Korean, an answer in English is none.
        if (noteIsKorean && note.Count(c => c is >= '가' and <= '힣') < note.Count(char.IsAsciiLetter))
            return null;
        if (!DailyReviewRules.HasForms(targetLanguage) && !NamesOnlyFacts(note, finish.Facts, noteIsKorean, targetLanguage))
            return null;
        // Lines in Korean are Korean throughout, so there only what they quote can be checked.
        return (noteIsKorean ? Quoted(note) : Hangul(note)).All(word => finish.Facts.Contains(word, StringComparison.Ordinal)) ? note : null;
    }

    /// <summary>
    /// For a language in letters the note itself can be written in: what is quoted, and any word that
    /// looks foreign to the note (a capital inside a sentence, a letter English lacks), is in the facts.
    /// In a Korean note every such word is.
    /// </summary>
    private static bool NamesOnlyFacts(string note, string facts, bool noteIsKorean, string targetLanguage)
    {
        var known = Spelled().Matches(facts).Select(word => word.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        known.UnionWith([targetLanguage, "I", "Sam", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"]);
        return InQuotes().Matches(note).SelectMany(quote => Spelled().Matches(quote.Value)).All(IsKnown)
            && Spelled().Matches(note).Where(word => noteIsKorean
                    || word.Value.Any(letter => letter > '\u007f') || char.IsUpper(word.Value[0]) && !StartsSentence(note, word.Index))
                .All(IsKnown);

        // Chinese and Japanese have no spaces, so there a run of letters is looked for as it is.
        bool IsKnown(Match word) => known.Contains(word.Value) || word.Value[0] > '\u2e7f' && facts.Contains(word.Value, StringComparison.Ordinal);
    }

    private static bool StartsSentence(string note, int at)
    {
        var before = note[..at].TrimEnd(' ', '"', '“', '„', '\'', '‘');
        return before.Length == 0 || before[^1] is '.' or '!' or '?' or ':';
    }

    // Not Hangul: a Korean note writes its particles onto the word (Hund라고).
    [GeneratedRegex(@"[\p{L}-[\u1100-\u11FF\u3130-\u318F\uAC00-\uD7A3]]+")]
    private static partial Regex Spelled();

    // An apostrophe inside a word (you're) opens no quotation.
    [GeneratedRegex("[\"“„«][^\"“”„«»]*[\"”“»]|(?<!\\w)['‘‚][^'’‘]+['’‘](?!\\w)")]
    private static partial Regex InQuotes();

    private static bool Says(string note, string[] words) => words.Any(word => note.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Quoted(string text)
    {
        var parts = text.Split('"', '“', '”', '\'', '‘', '’');
        for (var i = 1; i < parts.Length; i += 2)
            foreach (var word in Hangul(parts[i]))
                yield return word;
    }

    private static IEnumerable<string> Hangul(string text)
    {
        var word = new StringBuilder();
        foreach (var c in text + " ")
        {
            if (c is >= '가' and <= '힣' or >= 'ㄱ' and <= 'ㅣ')
                word.Append(c);
            else if (word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }
        }
    }
}
