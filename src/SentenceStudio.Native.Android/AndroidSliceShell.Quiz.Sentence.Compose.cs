using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>"Use it in a sentence": one line to write on, then the sentence put right. Several sentences are told apart by how they end.</summary>
internal sealed partial class AndroidSliceShell
{
    private static bool IsSentenceGraded(NativeQuizState state) =>
        !state.SentenceResults.IsDefaultOrEmpty && !state.SentenceResults.All(result => result.GradeUnavailable);

    private ActivityPage QuizSentencePage(NativeQuizState state, NativeQuizSentencePrompt sentence, bool two, AndroidVisualPalette palette)
    {
        // The word is drawn without the white space it was stored with.
        var word = NativeShownTerm.Of(sentence.TargetLanguageTerm);
        return IsSentenceGraded(state) ? QuizSentenceResultPage(state, word, two, palette) : QuizSentenceWritePage(state, word, two, palette);
    }

    private ComposableNode QuizSentenceWord(string word, double side, ActivityRoom room, AndroidVisualPalette palette) =>
        SquaresOrText("native.quiz.sentence.target-term", word, side, room.Width, SquareTone.Plain, word, palette);

    private ActivityPage QuizSentenceWritePage(NativeQuizState state, string word, bool two, AndroidVisualPalette palette)
    {
        const string id = "native.quiz.sentence";
        var label = QuizWords.Answers.Format("DailyReview_YourSentence", LanguageName(state.TargetLanguage));
        var submitting = state.IsSentenceSubmitting || state.Phase == NativePhase.Loading;
        List<ComposableNode> About(ActivityRoom room, bool tight)
        {
            List<ComposableNode> about = [QuizSentenceWord(word, tight ? 48 : two ? 64 : 54, room, palette)];
            if (!tight)
                about.Add(ActivitySmall(id + ".any-form", QuizWords["VocabQuiz_AnyForm"], palette));
            return about;
        }
        List<ComposableNode> Top(bool tight)
        {
            List<ComposableNode> top = [.. QuizNotices(state, palette), QuizProgress(state, tight, palette)];
            if (!tight)
                top.Add(QuizTitle(id + ".title", QuizWords["VocabQuiz_UseTitle"], two ? 26 : 21, palette.Text));
            return top;
        }
        ComposableNode Line(double dp) => TypingLine(id + ".input", label, state.TurnId, SentenceDraft, wraps: true, again: false,
            enabled: !submitting, dp, () => { }, SubmitQuizSentence, palette);
        // When none could be graded, that is said and Check reads Retry; Cancel still goes back to the question.
        List<ComposableNode> explained = state.SentenceResults.IsDefaultOrEmpty ? []
            : VerdictLines(id + ".ungraded", null, QuizWords["DailyReview_NotGraded"], Localize(NativeText.SentenceGradeUnavailable), two ? 20 : 18, palette);
        var retry = QuizRetryButtons();
        var buttons = retry.Count > 0 ? retry : ActivityPair(QuizScreen,
            QuizButton(Localize("Common_Cancel"), id + ".cancel", CancelQuizSentence, primary: false, enabled: !submitting),
            submitting ? Action(QuizWords["DailyReview_Grading"], id + ".grade", () => { }, false)
                : new Composed(_ => QuizButton(Localize(state.SentenceGradeButtonIsRetry ? NativeText.Retry : "DailyReview_Check"), id + ".grade", SubmitQuizSentence,
                    enabled: !string.IsNullOrWhiteSpace(SentenceDraft.Value.Text))));
        var size = ActivityDp(two ? 38 : 28);
        if (two)
        {
            var flat = NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(room => new(Top(flat), About(room, flat), explained),
                room => new([], flat ? FlatAnswer(id, null, room, buttons, oneButton: false, Line, palette)
                    : [ActivitySmall(id + ".label", label, palette), Line(size)], []), flat ? [] : buttons, Flat: flat);
        }
        return new(room =>
        {
            var isShort = room.Height < ShortActivity * WindowFontScale;
            List<ComposableNode> Asked(bool tight) => [.. Top(tight), .. About(room, tight)];
            // A sentence needs the lines once it is begun; only this part follows the text.
            return new(isShort ? [new Composed(_ => ActivityGroup(Asked(!string.IsNullOrWhiteSpace(SentenceDraft.Value.Text))))] : Asked(false),
                [ActivitySmall(id + ".label", label, palette), Line(size)], explained);
        }, null, buttons);
    }

    private ActivityPage QuizSentenceResultPage(NativeQuizState state, string word, bool two, AndroidVisualPalette palette)
    {
        const string id = "native.quiz.sentence";
        var said = state.SentenceResults.Select(result => QuizWords.Sentence(result, word)).ToArray();
        var one = said.Length == 1 ? said[0] : null;
        double size = two ? 20 : 18;
        var points = ActivityDp(two ? 38 : 28);
        List<ComposableNode> top =
        [
            .. QuizNotices(state, palette), QuizProgress(state, bare: false, palette),
            .. VerdictLines(id + ".summary", one is null ? state.SentenceSuccessCount > 0 : one.IsRight,
                one?.Title ?? QuizWords.Answers.Format("NativeVocabQuiz_SentenceResults", state.SentenceSuccessCount, said.Length, word),
                one?.Counts, two ? 24 : 21, palette),
        ];
        var rows = new List<ComposableNode>();
        for (var i = 0; i < said.Length; i++)
        {
            var row = $"{id}.result.{i}";
            if (i > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            if (one is null)
                rows.AddRange(VerdictLines(row + ".status", said[i].IsRight, said[i].Title, said[i].Why, ActivityLabelSize, palette));
            rows.AddRange(QuizSentenceWritten(row, state.SentenceResults[i].Sentence, said[i], points, palette));
        }
        List<ComposableNode> why = [];
        if (one?.Why is { Length: > 0 } reason)
            why.Add(ActivitySized(id + ".result.usage", reason, size, palette.Text));
        if (one?.Scores is { } scores)
            why.Add(ActivitySmall(id + ".result.scores", scores, palette));
        var retry = QuizRetryButtons();
        List<ComposableNode> buttons = retry.Count > 0 ? retry
            : [QuizButton(QuizWords["VocabQuiz_BackToQuiz"], id + ".continue", ContinueAfterQuizSentence, enabled: state.Phase == NativePhase.Ready)];
        return two ? new(room => new(top, [], [.. why, QuizSentenceWord(word, 64, room, palette)]), _ => new([], rows, []), buttons)
            : new(_ => new(top, rows, why), null, buttons);
    }

    /// <summary>The sentence over the corrected one; without a correction, over a sentence to learn from.</summary>
    private List<ComposableNode> QuizSentenceWritten(string id, string wrote, VocabQuizSentenceText said, double dp, AndroidVisualPalette palette)
    {
        var correction = said.Correction;
        if (correction is { NeedsChange: true, Compared: { } compared, Corrected: { } corrected })
            return CorrectedSentence(id, wrote, corrected, compared, dp, palette);
        List<ComposableNode> lines =
        [
            ActivitySmall(id + ".wrote", QuizWords["DailyReview_YouWrote"], palette),
            ActivityFixed(id + ".sentence", wrote, dp, palette.Text, FontWeight.SemiBold),
        ];
        var (caption, other) = correction.Suggested is { } suggested ? (Localize("Common_Suggested").TrimEnd(':'), suggested)
            : (QuizWords["VocabQuiz_AnotherWay"], correction.AnotherWay);
        if (other is not null)
            lines.AddRange([new HorizontalDivider { Color = palette.Border }, ActivitySmall(id + ".other", caption, palette),
                ActivityFixed(id + ".suggested", other, dp * 0.8, palette.Text, FontWeight.SemiBold)]);
        return lines;
    }
}
