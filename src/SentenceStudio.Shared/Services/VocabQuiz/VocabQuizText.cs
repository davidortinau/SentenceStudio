using System.Collections.Immutable;
using System.Globalization;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Shared.Services;

/// <summary>How the question is given: a word to read, a sound, or a picture.</summary>
public enum VocabQuizCue { Read, Listen, Look }

/// <summary>What the learner is told about an answer. <see cref="Detail"/> stands under its <see cref="Caption"/>.</summary>
public sealed record VocabQuizVerdict(bool IsRight, string Title, string? Caption, string? Detail);

/// <summary>A word the round missed, and what was answered; null when that is not known.</summary>
public sealed record VocabQuizMissedLine(string Word, string Meaning, string? Answered);

/// <summary>What the end of a round says.</summary>
/// <param name="Foot">On the coloured pane, under the message.</param>
/// <param name="Known">The words the learner marked Known in it.</param>
/// <param name="Done">Which words leave this quiz.</param>
public sealed record VocabQuizSummaryText(
    string Label, string Title, string? Body, string? Foot,
    ImmutableArray<VocabQuizMissedLine> Missed, ImmutableArray<VocabQuizRoundWord> Right,
    ImmutableArray<VocabQuizRoundWord> Known, string? Done);

/// <summary>One fact about the word: what it is, a line about it, and its value.</summary>
public sealed record VocabQuizFact(string Id, string Label, string? Note, string Value);

/// <summary>
/// What the Vocabulary Quiz says, the same on every client. Built with a client's own lookup of a text key.
/// </summary>
public sealed class VocabQuizText(Func<string, string> text)
{
    private const int MostNames = 3;

    /// <summary>The wording shared with Daily Review.</summary>
    public DailyReviewText Answers { get; } = new(text);

    public string this[string key] => text(key);

    private string Format(string key, params object[] args) => Answers.Format(key, args);

    // ---- The question ---------------------------------------------------------------------------

    public string Progress(int question, int questions) => Format("VocabQuiz_QuestionOf", question, questions);

    /// <param name="language">The language of the answer.</param>
    public string Question(VocabQuizCue cue, bool asksWord, bool typed, string language) => (cue, asksWord, typed) switch
    {
        (VocabQuizCue.Listen, false, false) => this["VocabQuiz_ListenChooseMeaning"],
        (VocabQuizCue.Listen, false, true) => Format("VocabQuiz_ListenWriteMeaning", language),
        (VocabQuizCue.Listen, true, false) => this["VocabQuiz_ListenChooseWord"],
        (VocabQuizCue.Listen, true, true) => Format("VocabQuiz_ListenWriteWord", language),
        (VocabQuizCue.Look, false, false) => this["VocabQuiz_LookChooseMeaning"],
        (VocabQuizCue.Look, false, true) => Format("VocabQuiz_LookWriteMeaning", language),
        (VocabQuizCue.Look, true, false) => this["VocabQuiz_LookChooseWord"],
        (VocabQuizCue.Look, true, true) => Format("VocabQuiz_LookWriteWord", language),
        (_, false, false) => this["DailyReview_AskMeaning"],
        (_, false, true) => Format("VocabQuiz_AskWriteMeaning", language),
        (_, true, false) => this["VocabQuiz_AskChooseWord"],
        (_, true, true) => Format("DailyReview_AskRecall", language),
    };

    // ---- The answer -----------------------------------------------------------------------------

    /// <summary>
    /// The typed answer beside the right one. A word is compared place by place; a meaning is marked whole,
    /// because its letters say nothing about what was mixed up.
    /// </summary>
    public static AnswerComparison Compare(string answered, string correct, bool asksWord) => asksWord
        ? AnswerComparison.Of(answered, correct)
        : new([new(answered.Trim(), true)], [new(correct.Trim(), true)]);

    /// <param name="chosen">The other side of the choice that was taken.</param>
    /// <param name="fullForm">The whole answer, when what was typed is only as good as right.</param>
    public VocabQuizVerdict Verdict(string word, string meaning, bool asksWord, bool isRight, bool overridden,
        string? chosen = null, string? fullForm = null, string? example = null)
    {
        if (!isRight)
            return new(false, Means(word, meaning), chosen is null ? null : this[asksWord ? "VocabQuiz_YouChoseWordFor" : "VocabQuiz_YouChoseMeaningOf"], chosen?.Trim());
        var title = overridden ? this["VocabQuiz_MarkedCorrect"]
            : fullForm is { Length: > 0 } ? Format("NativeVocabQuiz_FuzzyFeedback", fullForm) : this["DailyReview_Correct"];
        return new(true, title, example is null ? null : this["VocabQuiz_InASentence"], example);
    }

    public string Means(string word, string meaning) => Format("VocabQuiz_WordMeans", word.Trim(), meaning.Trim());

    // ---- The end of a round ---------------------------------------------------------------------

    /// <param name="comesBack">The misses can be in tomorrow's Daily Review.</param>
    public VocabQuizSummaryText Summary(IReadOnlyCollection<VocabQuizRoundWord> words, int round, bool comesBack)
    {
        var missed = words.Where(word => word.Missed).ToImmutableArray();
        var known = words.Where(word => word.Known).ToImmutableArray();
        var right = words.Where(word => !word.Missed && !word.Known).ToImmutableArray();
        var again = missed.Where(word => !word.Done).ToImmutableArray();
        var done = right.Where(word => word.Done).ToImmutableArray();
        var body = missed.IsEmpty ? null
            : NeedAnotherTry([.. missed.Select(word => word.Word)])
                + (again.IsEmpty ? string.Empty : ' ' + this[again.Length == 1 && missed.Length == 1 ? "VocabQuiz_LaterRoundOne" : "VocabQuiz_LaterRound"]);
        return new(
            Format("VocabQuiz_RoundLabel", Math.Max(1, round)),
            Format("VocabQuiz_RoundRight", right.Length, right.Length + missed.Length),
            body,
            missed.IsEmpty || !comesBack ? null : this[missed.Length == 1 ? "VocabQuiz_TomorrowOne" : "VocabQuiz_Tomorrow"],
            [.. missed.Select(word => new VocabQuizMissedLine(word.Word, word.Meaning, Answered(word.Wrong)))],
            right, known,
            done.IsEmpty ? null : Named([.. done.Select(word => word.Word)], "VocabQuiz_DoneOne", "VocabQuiz_Done", "VocabQuiz_DoneMany"));
    }

    /// <summary>"You answered 24 questions in 3 rounds. 20 were right." Null when every word was marked Known instead.</summary>
    public string? Totals(int questions, int rounds, int right) => questions == 0 ? null :
        $"{Format(questions == 1 ? "VocabQuiz_AnsweredOne" : rounds == 1 ? "VocabQuiz_AnsweredInOne" : "VocabQuiz_Answered", questions, rounds)} {Format(right == 1 ? "VocabQuiz_WereRightOne" : "VocabQuiz_WereRight", right)}";

    private string? Answered(VocabQuizWrongAnswer? wrong) => wrong is { Text.Length: > 0 }
        ? Format(wrong.Typed ? "VocabQuiz_YouWrote" : "VocabQuiz_YouChose", wrong.Text) : null;

    /// <summary>"빌리다 and 갈아타다 need another try."</summary>
    public string NeedAnotherTry(ImmutableArray<string> words) => Named(words, "VocabQuiz_NeedTryOne", "VocabQuiz_NeedTry", "VocabQuiz_NeedTryMany");

    // The words are named while there are few of them.
    private string Named(ImmutableArray<string> words, string one, string some, string many) => words.Length switch
    {
        1 => Format(one, words[0]),
        2 => Format(some, Format("VocabQuiz_Two", words[0], words[1])),
        MostNames => Format(some, Format("VocabQuiz_Three", words[0], words[1], words[2])),
        _ => Format(many, words.Length),
    };

    // ---- How well you know this word ------------------------------------------------------------

    public string Status(LearningStatus status) => this[status switch
    {
        LearningStatus.Known => "VocabWordEdit_StatusKnown",
        LearningStatus.Learning => "VocabWordEdit_StatusLearning",
        _ => "VocabWordEdit_StatusUnknown",
    }];

    public ImmutableArray<VocabQuizFact> Facts(VocabQuizWordFacts facts, DateTime nowUtc)
    {
        var culture = CultureInfo.CurrentCulture;
        var typing = facts.Mode == "Text" ? this["VocabQuiz_FactTypingNow"]
            : facts.WhyModeKey == "NativeVocabQuiz_ModeFocusRecognition" ? Format("VocabQuiz_FactTypingAfter", facts.RecognitionDemonstrations)
            : facts.WhyModeKey == "NativeVocabQuiz_ModeRecognitionCheck" ? null : this["VocabQuiz_FactTypingAtThree"];
        return
        [
            new("right", this["VocabQuiz_FactRight"], this["VocabQuiz_FactRightNote"],
                facts.TotalAttempts == 0 ? this["VocabQuiz_FactNone"] : Format("VocabQuiz_FactOf", facts.CorrectAttempts, facts.TotalAttempts)),
            new("streak", this["VocabQuiz_FactStreak"], typing, facts.CurrentStreak.ToString("0.#", culture)),
            new("typed", this["VocabQuiz_FactTyped"], Format("VocabQuiz_FactTypedNote", SentenceStudio.Services.VocabularyKnownRule.MinProductionForKnown),
                facts.ProductionInStreak.ToString(culture)),
            new("next", this["VocabQuiz_FactNext"], null, facts.NextReviewDate is not { } next ? this["NotScheduled"]
                : facts.IsDueForReview || next <= nowUtc ? this["VocabQuiz_FactDueNow"] : next.ToLocalTime().ToString("M", culture)),
            new("why", this["VocabQuiz_FactWhy"], this[facts.WhyModeKey switch
            {
                "NativeVocabQuiz_ModeRecognitionCheck" => "VocabQuiz_WhyAfterMistake",
                "NativeVocabQuiz_ModeKnownConfirmation" => "VocabQuiz_WhyConfirm",
                "NativeVocabQuiz_ModeLifetimeStreak" => "VocabQuiz_WhyStreak",
                "NativeVocabQuiz_ModeMastery" => "VocabQuiz_WhyMastery",
                "NativeVocabQuiz_ModeFocusRecognition" => "VocabQuiz_WhyFocus",
                _ => "VocabQuiz_WhyNew",
            }], string.Empty),
        ];
    }

    /// <summary>The numbers behind the schedule, in one quiet line.</summary>
    public string Schedule(VocabQuizWordFacts facts)
    {
        var culture = CultureInfo.CurrentCulture;
        return string.Join(" · ",
            $"{this["NativeVocabQuiz_Details_MasteryScore"]} {facts.MasteryScore.ToString("P0", culture)}",
            $"{this["NativeVocabQuiz_Details_EffectiveStreak"]} {facts.EffectiveStreak.ToString("0.#", culture)}",
            $"{this["NativeVocabQuiz_Details_ReviewInterval"]} {string.Format(culture, this["NativeVocabQuiz_Details_Days"], facts.ReviewInterval)}",
            $"{this["NativeVocabQuiz_Details_EaseFactor"]} {facts.EaseFactor.ToString("0.0#", culture)}");
    }

    // ---- A sentence -----------------------------------------------------------------------------

    /// <summary>Whether the word was used well in it, and what the learner can take from it.</summary>
    public VocabQuizSentenceText Sentence(VocabQuizSentenceGrade grade, string word)
    {
        var correction = SentenceCorrection.Of(grade.Sentence, grade.CorrectedSentence, grade.RecommendedSentence);
        if (grade.GradeUnavailable)
            return new(null, this["DailyReview_NotGraded"], null, this["NativeVocabQuiz_SentenceGradeUnavailable"], null, correction);
        var used = grade.TargetUsedForm is { Length: > 0 } form ? form : word.Trim();
        // Well chosen, but the form of it is one of the things to change (시장를).
        var changed = correction is { NeedsChange: true, Corrected: { } corrected } && !corrected.Contains(used, StringComparison.Ordinal);
        return new(grade.UsageCorrect,
            !grade.HasVerifiedTargetUse ? Format("DailyReview_WordNotFound", word.Trim()) : grade.UsageCorrect && changed ? Format("DailyReview_UsedWord", word.Trim())
                    : Format(grade.UsageCorrect ? "VocabQuiz_UsedRight" : "DailyReview_NotUsedRight", used),
            this[grade.UsageCorrect ? "VocabQuiz_SentenceCounts" : "VocabQuiz_SentenceDoesNotCount"],
            grade.UsageExplanation,
            grade is { Accuracy: { } accuracy, Fluency: { } fluency } ? Format("VocabQuiz_SentenceScores", Math.Round(accuracy), Math.Round(fluency)) : null,
            correction);
    }
}

/// <param name="IsRight">Null when it could not be graded.</param>
/// <param name="Scores">Accuracy and fluency, in one small line.</param>
public sealed record VocabQuizSentenceText(bool? IsRight, string Title, string? Counts, string? Why, string? Scores, SentenceCorrection Correction);
