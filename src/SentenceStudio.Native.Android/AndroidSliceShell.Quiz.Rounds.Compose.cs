using System.Collections.Immutable;
using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>The screens around the questions: picking up a saved quiz, the end of a round, and no words left.</summary>
internal sealed partial class AndroidSliceShell
{
    private List<ComposableNode> QuizLabel(string label, AndroidVisualPalette palette) =>
        [ActivitySized("native.quiz.title.label", label, ActivityLabelSize, palette.OnPrimary, FontWeight.SemiBold)];

    private ActivityPage QuizPickUpPage(NativeQuizState state, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizResume;
        var canGoOn = state.ErrorKey is null;
        List<ComposableNode> message = [ActivityMessage(id, canGoOn ? QuizWords["VocabQuiz_PickUpTitle"] : Localize(state.ErrorKey!), two, palette)];
        if (canGoOn && state.PickUp is { } next)
            message.Add(ActivityUnder(id + ".next", next.Questions > 0 ? QuizWords.Answers.Format("VocabQuiz_PickUpNext", next.Question, next.Questions)
                : QuizWords.Answers.Format("VocabQuiz_PickUpRound", next.Round), two, palette));
        List<ComposableNode> foot = canGoOn
            ? [ActivityChapterButton(id + ".continue", QuizWords["DailyReview_Continue"], () => { if (!Busy.Value) ResumeQuiz(); }, palette)] : [];
        List<ComposableNode> fresh = canGoOn ? [ActivitySmall(id + ".or", QuizWords["VocabQuiz_Or"], palette)] : [];
        fresh.AddRange(
        [
            ActivitySized(id + ".fresh.title", QuizWords["VocabQuiz_NewRound"], two ? 26 : 22, palette.Text, FontWeight.SemiBold),
            ActivitySmall(id + ".fresh.note", QuizWords["VocabQuiz_NewRoundNote"], palette),
        ]);
        return new(_ => new(QuizLabel(Localize("Activity_VocabQuiz"), palette), message, foot), _ => new([], fresh, []),
            [QuizButton(Localize(NativeText.StartFresh), id + ".fresh", StartFreshQuiz, primary: !canGoOn)], Chapter: true);
    }

    private ActivityPage QuizSummaryPage(NativeQuizState state, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizSummary;
        var said = QuizWords.Summary(state.Words, state.RoundsCompleted, state.MissesComeBack);
        List<ComposableNode> message = [ActivityMessage(id, said.Title, two, palette)];
        if (said.Body is { } body)
            message.Add(ActivityUnder(id + ".again", body, two, palette));
        List<ComposableNode> foot = said.Foot is { } tomorrow ? [ActivitySized(id + ".tomorrow", tomorrow, ActivityLabelSize, palette.OnPrimary)] : [];
        var rows = new List<ComposableNode>();
        if (!said.Missed.IsEmpty)
        {
            rows.Add(ActivitySmall(id + ".missed.title", QuizWords["VocabQuiz_TryAgain"], palette));
            rows.AddRange(said.Missed.Select((word, index) => QuizMissedRow($"{NativeAccess.QuizSummaryResult}.missed.{index}", word, two, palette)));
        }
        rows.AddRange(QuizRoundWords("right", two ? QuizWords["VocabQuiz_RightGroup"] : QuizWords.Answers.Format("VocabQuiz_RightCount", said.Right.Length),
            said.Right, rows.Count > 0, two, palette));
        rows.AddRange(QuizRoundWords("known", Localize("Vocabulary_Known"), said.Known, rows.Count > 0, two, palette));
        List<ComposableNode> done = said.Done is { } leaves ? [ActivitySized(id + ".done-words", leaves, ActivityLabelSize, palette.Success)] : [];
        return new(_ => new(QuizLabel(said.Label, palette), message, foot), _ => new(QuizNotices(state, palette), rows, done),
            QuizEnding(state, QuizButton(QuizWords["VocabQuiz_NextRound"], id + ".continue", ContinueRound)), Chapter: true);
    }

    /// <summary>Finish and what else there is to do, or Retry when finishing was not saved.</summary>
    private List<ComposableNode> QuizEnding(NativeQuizState state, ComposableNode? more)
    {
        if (state.Phase == NativePhase.Error)
            return QuizRetryButtons();
        var finish = QuizButton(QuizWords["VocabQuiz_FinishQuiz"], NativeAccess.QuizSummary + ".done", DoneQuiz, primary: more is null);
        return more is null ? [finish] : ActivityPair(QuizScreen, finish, more);
    }

    private ComposableNode QuizMissedRow(string id, VocabQuizMissedLine word, bool two, AndroidVisualPalette palette)
    {
        var place = Modifier.FillMaxWidth().TestTag(id).Semantics(mergeDescendants: true, _ => { });
        var named = QuizNamed(id, NativeShownTerm.Of(word.Word), NativeShownTerm.Of(word.Meaning), two ? 26 : 22, palette);
        if (word.Answered is not { } answered)
            return new Box { place, named };
        var wrong = ActivitySized(id + ".answered", answered, ActivityLabelSize, palette.Danger);
        if (ActivityStacks)
            return ActivityBeside(place, 12, named, wrong);
        wrong.Align = TextAlign.End;
        return ActivityBeside(place, 12, new Box { Modifier.Weight(1f), named }, new Box { Modifier.Weight(1f), new Column(Arrangement.Top, Alignment.Horizontal.End) { Modifier.FillMaxWidth(), wrong } });
    }

    private Column QuizNamed(string id, string word, string meaning, double sp, AndroidVisualPalette palette) => new(Arrangement.SpacedBy(2))
    {
        ActivitySized(id + ".word", word, sp, palette.Text, FontWeight.Bold),
        ActivitySmall(id + ".meaning", meaning, palette),
    };

    /// <summary>Words with nothing to say about them: in two columns with their meanings, or in one column named in a line.</summary>
    private List<ComposableNode> QuizRoundWords(string name, string title, ImmutableArray<VocabQuizRoundWord> words, bool divided, bool two, AndroidVisualPalette palette)
    {
        if (words.IsEmpty)
            return [];
        var id = $"{NativeAccess.QuizSummaryResult}.{name}";
        List<ComposableNode> rows = divided ? [new HorizontalDivider { Color = palette.Border }] : [];
        if (!two)
        {
            rows.Add(ActivitySized(id + ".title", title, ActivityLabelSize, palette.Text, FontWeight.SemiBold));
            rows.Add(ActivitySized(id + ".words", string.Join(", ", words.Select(word => NativeShownTerm.Of(word.Word))), ActivityLabelSize, palette.Text));
            return rows;
        }
        rows.Add(ActivitySmall(id + ".title", title, palette));
        for (var at = 0; at < words.Length; at += 2)
        {
            var row = new Row(Arrangement.SpacedBy(12)) { Modifier.FillMaxWidth() };
            for (var index = at; index < at + 2; index++)
                row.Add(new Box
                {
                    Modifier.Weight(1f).Semantics(mergeDescendants: true, _ => { }),
                    index < words.Length ? QuizNamed($"{id}.{index}", NativeShownTerm.Of(words[index].Word), NativeShownTerm.Of(words[index].Meaning), 21, palette) : new Box(),
                });
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>No word is left to ask, so another round would only end the quiz: fresh words are offered instead.</summary>
    private ActivityPage QuizDonePage(NativeQuizState state, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeAccess.QuizSummary;
        List<ComposableNode> message = [ActivityMessage(id + ".no-words-left", QuizWords["VocabQuiz_EveryWordDone"], two, palette)];
        if (QuizWords.Totals(state.TotalTurns, state.RoundsCompleted, state.CorrectCount) is { } totals)
            message.Add(ActivityUnder(id + ".totals", totals, two, palette));
        List<ComposableNode> more =
        [
            ActivitySmall(id + ".fresh-words.label", QuizWords["VocabQuiz_WantMore"], palette),
            ActivitySized(id + ".fresh-words.title", Localize(NativeText.QuizFreshWords), two ? 26 : 22, palette.Text, FontWeight.SemiBold),
            ActivitySmall(id + ".fresh-words.note", QuizWords["VocabQuiz_FreshNote"], palette),
        ];
        return new(_ => new(QuizLabel(QuizWords["VocabQuiz_FinishedLabel"], palette), message, []), _ => new(QuizNotices(state, palette), more, []),
            QuizEnding(state, QuizButton(Localize(NativeText.QuizFreshWords), id + ".fresh-words", FreshWordsQuiz)), Chapter: true);
    }

    private ActivityPage QuizAllKnownPage(NativeQuizState state, bool two, AndroidVisualPalette palette) =>
        new(_ => new(QuizLabel(Localize("Activity_VocabQuiz"), palette),
                [ActivityMessage(NativeAccess.QuizSummary + ".all-known", Localize(NativeText.QuizAllKnown), two, palette)], []),
            _ => new(QuizNotices(state, palette), [], []), QuizEnding(state, null), Chapter: true);
}
