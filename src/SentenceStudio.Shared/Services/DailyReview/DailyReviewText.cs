using System.Collections.Immutable;
using System.Globalization;

namespace SentenceStudio.Services.DailyReview;

/// <summary>Feedback on an answer: a line, what follows it, whether it is good news, and a sentence to learn from.</summary>
public sealed record DailyReviewFeedback(string Title, string? Body, bool IsRight, string? Example = null);

/// <summary>
/// What Daily Review and Conjugation say, the same on every client. Built with a client's own
/// lookup of a text key. Nothing here names a returning word before it is recalled.
/// </summary>
public sealed class DailyReviewText(Func<string, string> text)
{
    public string this[string key] => text(key);

    public string Format(string key, params object[] args) => KoreanParticles.Settle(string.Format(CultureInfo.CurrentCulture, this[key], args));

    /// <summary>A counted text; its "One" form for one. More arguments follow the count.</summary>
    public string Count(string key, int count, params object[] args) =>
        args.Length == 0 ? count == 1 ? this[key + "One"] : Format(key, count) : Format(count == 1 ? key + "One" : key, [count, .. args]);

    /// <summary>The short line on the Study tile, which its accessible name also carries; null for none.</summary>
    public string? Tile(DailyReviewDay? day) => day switch
    {
        null => null,
        { InProgress: true } => this["DailyReview_TileResume"],
        { ReturningCount: > 0 } => Format("DailyReview_TileReturning", day.ReturningCount),
        { PlanFinished: true, Material.TodaysMisses.Length: > 0 } => Format("DailyReview_TileTomorrow", day.Material.TodaysMisses.Length),
        _ => null,
    };

    /// <summary>The Guided card's line; null when there is nothing to say.</summary>
    public string? Guided(DailyReviewDay? day)
    {
        if (day is null)
            return null;
        if (day.PlanFinished)
            return day.Material.TodaysMisses.Length > 0 ? Count("DailyReview_GuidedTomorrow", day.Material.TodaysMisses.Length) : null;
        return (day.ReturningCount, day.HasPick) switch
        {
            (0, false) => null,
            (0, true) => this["DailyReview_GuidedPick"],
            (var words, true) => Count("DailyReview_GuidedReturningAndPick", words),
            var (words, _) => Count("DailyReview_GuidedReturning", words),
        };
    }

    /// <summary>What the start screen says; <paramref name="resuming"/> when the session was begun before.</summary>
    public DailyReviewStart Start(DailyReviewSession session, int minutes, string language, bool resuming)
    {
        var state = session.State;
        var after = ImmutableArray.CreateBuilder<DailyReviewStartPart>();
        void Then(string title, string? body = null) => after.Add(new(this[resuming && after.Count == 0 ? "DailyReview_StillToDo" : "DailyReview_Then"], title, body));
        void Last(int words) => after.Add(new(this["DailyReview_Last"], words switch
        {
            1 => this["DailyReview_MixOfOne"], 2 => this["DailyReview_MixOfBoth"], _ => Format("DailyReview_MixOf", words),
        }));
        var pick = state.Candidates.FirstOrDefault(word => word.WordId == state.PickWordId);
        if (resuming)
        {
            var left = state.Steps.Skip(state.Index).Where(step => step.WordId.Length > 0).ToList();
            int Words(DailyReviewStage stage) => left.Where(step => step.Stage == stage).Select(step => step.WordId).Distinct(StringComparer.Ordinal).Count();
            if (Words(DailyReviewStage.Returning) is > 0 and var returning)
                Then(Count("DailyReview_LeftReturning", returning));
            if (Words(DailyReviewStage.New) > 0)
                Then(this["DailyReview_LeftNew"]);
            Last(state.Steps.Where(step => step.WordId.Length > 0).Select(step => step.WordId).Distinct(StringComparer.Ordinal).Count());
            return new(this["DailyReview_ResumeTitle"], null, this["DailyReview_Continue"], after.ToImmutable());
        }
        var start = Count("DailyReview_Start", minutes);
        if (state.ReturningCount == 0)
        {
            Last(1);
            return new(this["DailyReview_StartNew"], pick is null ? null : Count("DailyReview_MissedTimes", pick.Misses), start, after.ToImmutable());
        }
        var how = session.OnlyRepeats ? this["DailyReview_StartMissedPart"]
            : session.FirstReturning == DailyReviewStepKind.Recall ? Format("DailyReview_StartHow", language) : null;
        if (pick is null)
        {
            Last(state.ReturningCount);
            return new(Count("DailyReview_StartOnlyReturning", state.ReturningCount), how, start, after.ToImmutable());
        }
        Then(this["DailyReview_ThenNew"], Count("DailyReview_MissedTimes", pick.Misses));
        Last(state.ReturningCount + 1);
        return new(Count("DailyReview_StartReturning", state.ReturningCount), how, start, after.ToImmutable());
    }

    /// <summary>What becomes of the new word that was just finished. Its first visit begins by writing the word.</summary>
    public string NewWordReturns(DailyReviewState state, string wordId) =>
        state.Given.Any(given => given.WordId == wordId && given is { Verdict: DailyReviewVerdict.Wrong, Kind: DailyReviewStepKind.TypeForm or DailyReviewStepKind.SpotForms or DailyReviewStepKind.MeaningForm })
            ? this["DailyReview_NewReturnsForms"] : this["DailyReview_NewReturns"];

    public string Stage(DailyReviewStage stage) => this["DailyReview_Stage" + stage];

    /// <summary>"Returning, 1 of 3"; the one new word has no count.</summary>
    public string Progress(DailyReviewProgress progress) => progress is { Current: DailyReviewStage.New, Words: <= 1 } ? Stage(progress.Current)
        : Format("DailyReview_StageOf", Stage(progress.Current), Math.Max(1, progress.Word), Math.Max(1, progress.Words));

    public string Instruction(DailyReviewStep step, string language) => step.Kind switch
    {
        DailyReviewStepKind.Meaning or DailyReviewStepKind.MixMeaning => this["DailyReview_AskMeaning"],
        // The choices are dictionary meanings: 골랐어요 is a form of "to choose" and means "chose".
        DailyReviewStepKind.MeaningForm => this["DailyReview_AskFormOf"],
        DailyReviewStepKind.Recall => Format("DailyReview_AskRecall", language),
        DailyReviewStepKind.MixWord => this["DailyReview_AskWord"],
        DailyReviewStepKind.WhatChanged => Format("DailyReview_AskWhatChanged", step.Word),
        DailyReviewStepKind.SpotForms => Format("DailyReview_AskSpot", step.Word, step.Meaning),
        DailyReviewStepKind.TypeForm => Format("DailyReview_AskTypeForm", step.Word, step.Ending ?? string.Empty),
        DailyReviewStepKind.Say => this["DailyReview_AskSay"],
        DailyReviewStepKind.Sentence => this["DailyReview_AskSentence"],
        _ => step.Word.Length > 0 ? Format("DailyReview_OfferTitle", step.Word) : this["DailyReview_OfferTitleReturning"],
    };

    /// <summary>A line under the prompt: what an ending means, what the other tiles are, a phrase's meaning, what comes next.</summary>
    public string? Hint(DailyReviewStep step) => step.Kind switch
    {
        DailyReviewStepKind.TypeForm when step.Form is { } form => this["DailyReview_Form" + form],
        // The look-alike list has its meanings in English; the word alone is enough elsewhere.
        DailyReviewStepKind.SpotForms => step.LookAlike is null ? this["DailyReview_SpotMisspelled"]
            : step.LookAlikeMeaning is { Length: > 0 } meaning ? Format("DailyReview_SpotLookAlike", step.LookAlike, meaning)
            : Format("DailyReview_SpotLookAlikeOnly", step.LookAlike),
        DailyReviewStepKind.Say => step.PromptMeaning,
        DailyReviewStepKind.Recall when DailyReviewRules.ParseDay(step.PickedOn) is { } day =>
            Format("DailyReview_ReturningFrom", day.ToString("M", CultureInfo.CurrentCulture), day.ToString("dddd", CultureInfo.CurrentCulture)),
        DailyReviewStepKind.Offer => this[step.Word.Length > 0 ? "DailyReview_OfferBody" : "DailyReview_OfferBodyReturning"],
        _ => null,
    };

    /// <summary>Why the stem looks different.</summary>
    public string WhatChanged(DailyReviewStep step) => Format("DailyReview_Change" + step.StemClass, step.Word[..^1]);

    /// <summary>
    /// The right answer to show for a typed one. Mostly the first, but 고라요 for "to choose" is one
    /// syllable away from 골라요, which is right too, and is nothing like 고르다.
    /// </summary>
    public static string Nearest(DailyReviewStep step, string input) =>
        // The spelling that was typed comes before one that is a syllable away from it.
        step.Answers.FirstOrDefault(answer => AnswerComparison.Of(input, answer).Differences == 0)
            ?? step.Answers.FirstOrDefault(answer => AnswerComparison.Of(input, answer).Differences == 1) ?? step.Answers[0];

    /// <summary>
    /// What was typed beside the right answer; null while it is not marked wrong, and with nothing
    /// typed ("I don't know").
    /// </summary>
    public static AnswerComparison? Compare(DailyReviewStep step, DailyReviewAnswerState answer) =>
        step.Kind is DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm && answer is { Verdict: DailyReviewVerdict.Wrong, Input.Length: > 0 }
            ? AnswerComparison.Of(answer.Input, Nearest(step, answer.Input)) : null;

    /// <summary>A sentence that used the word well but said something else wrong, beside what it should have been.</summary>
    public static AnswerComparison? Corrected(DailyReviewStep step, DailyReviewAnswerState answer) =>
        step.Kind == DailyReviewStepKind.Sentence && answer is { Verdict: DailyReviewVerdict.Right, Input.Length: > 0, Model.Length: > 0 }
            ? AnswerComparison.OfSentences(answer.Input, answer.Model) : null;

    /// <summary>The one syllable that differs; null when more do, or when the answer is not Korean.</summary>
    public string? Difference(AnswerComparison? compared)
    {
        if (compared is not { Differences: 1, FitsSquares: true })
            return null;
        var place = compared.Correct.IndexOf(compared.Correct.First(cell => cell.Differs));
        var (wrote, correct) = (compared.Wrote[place].Text, compared.Correct[place].Text);
        return wrote.Length == 0 ? Format("DailyReview_OneMissing", correct)
            : correct.Length == 0 ? Format("DailyReview_OneExtra", wrote) : Format("DailyReview_OneChanged", wrote, correct);
    }

    /// <summary>
    /// The rule behind a missed form. Where the stem does not change and the learner
    /// changed it, that. Null when it was kept, and when a changed stem
    /// was typed right, because the rule then explains something else than the mistake.
    /// </summary>
    public string? Reason(DailyReviewStep step, AnswerComparison? compared)
    {
        if (step is not { Kind: DailyReviewStepKind.TypeForm, StemClass: { } stemClass } || stemClass == KoreanStemClass.Regular)
            return null;
        var stem = step.Word[..^1];
        if (stemClass == KoreanStemClass.RieulDrops ? step.Form != KoreanForm.If : step.Answers[0].StartsWith(stem, StringComparison.Ordinal))
            // Changed where it does not change: 불러면 for 부르면.
            return stemClass != KoreanStemClass.RieulDrops && step.Ending is { } ending && compared?.Correct.Take(stem.Length).Any(cell => cell.Differs) == true
                ? Format("DailyReview_StemKept", stem, ending) : null;
        // ㅂ turns into a syllable of its own past the stem (추워요), and ㄹ takes no 으 there (만들면).
        var changes = stem.Length + (stemClass is KoreanStemClass.Bieup or KoreanStemClass.RieulDrops ? 1 : 0);
        return compared is null || compared.Correct.Take(changes).Any(cell => cell.Differs) ? WhatChanged(step) : null;
    }

    /// <summary>What the page of Conjugation or Daily Review says with nothing to ask.</summary>
    public (string Title, string Body) Empty(bool conjugation, string? language) =>
        !conjugation ? (this["DailyReview_EmptyTitle"], this["DailyReview_EmptyBody"])
        : string.IsNullOrEmpty(language) || DailyReviewRules.HasForms(language) ? (this["Conjugation_EmptyTitle"], this["Conjugation_EmptyBody"])
        : (this["Conjugation_NoRulesTitle"], this["Conjugation_NoRulesBody"]);

    /// <summary>A right answer not written as the word is ("Hund", "Fahrad"). A Korean one can be another polite form.</summary>
    private static bool ShowsFullForm(DailyReviewStep step, DailyReviewAnswerState answer) =>
        !step.Word.Any(DailyReviewSentenceGrade.IsHangul) && AnswerComparison.Of(answer.Input, step.Answers[0]).Differences > 0
        && !answer.Input.EndsWith(' ' + step.Answers[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>What to say about the answer on screen; null while there is none.</summary>
    public DailyReviewFeedback? Feedback(DailyReviewStep step, DailyReviewAnswerState answer)
    {
        var meaning = step.Kind switch
        {
            DailyReviewStepKind.MeaningForm => Format("DailyReview_ComesFrom", step.Prompt, step.Word, step.Meaning),
            DailyReviewStepKind.TypeForm or DailyReviewStepKind.SpotForms or DailyReviewStepKind.Sentence => null,
            _ => Format("DailyReview_Means", step.Word, step.Meaning),
        };
        switch (answer.Verdict)
        {
            case DailyReviewVerdict.None: return null;
            case DailyReviewVerdict.NotJudged:
                return answer.Unrecognized
                    ? new(Format("DailyReview_WordNotFound", step.Word), this["DailyReview_WordNotFoundBody"], true)
                    : new(this["DailyReview_NotGraded"], this["DailyReview_NotGradedBody"], true);
            case DailyReviewVerdict.Right:
                return step.Kind switch
                {
                    DailyReviewStepKind.Sentence => new(Format("DailyReview_UsedWord", step.Word), answer.Feedback, true, Example("DailyReview_Better")),
                    DailyReviewStepKind.SpotForms => new(this["DailyReview_SpotAll"], null, true),
                    DailyReviewStepKind.Recall when !answer.Overridden && ShowsFullForm(step, answer) => new(Format("NativeVocabQuiz_FuzzyFeedback", step.Answers[0]), meaning, true),
                    _ => new(this[answer.Overridden ? "DailyReview_MarkedCorrect" : "DailyReview_Correct"], meaning, true),
                };
        }
        return step.Kind switch
        {
            // "I don't know": there is no sentence to say anything about.
            DailyReviewStepKind.Sentence when answer.Input.Length == 0 => new(this["DailyReview_NoSentence"], Format("DailyReview_NoSentenceBody", step.Word), false),
            DailyReviewStepKind.Sentence => new(Format("DailyReview_NotUsedRight", step.Word), answer.Feedback, false, Example("DailyReview_Example")),
            DailyReviewStepKind.SpotForms => new(this["DailyReview_SpotLook"], null, false),
            DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm => new(Format("DailyReview_AnswerIs", step.Answers[0]),
                answer.MustRetype ? this["DailyReview_TypeOnce"] : meaning, false),
            _ => new(this["DailyReview_NotYet"], meaning, false),
        };

        string? Example(string key) => answer.Model is { Length: > 0 } model ? Format(key, model) : null;
    }
}
