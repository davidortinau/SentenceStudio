using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>The screens around the questions: picking up a saved quiz, the end of a round, and no words left.</summary>
internal sealed partial class QuizComponent
{
    private Element PickUpLayout(NativeQuizState state, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var canGoOn = state.ErrorKey is null;
        List<Element> message = [ActivityScreen.Message(NativeAccess.QuizResume, canGoOn ? _text["VocabQuiz_PickUpTitle"] : Text(state.ErrorKey!), two, style)];
        if (canGoOn && state.PickUp is { } next)
            message.Add(ActivityScreen.Under("native.quiz.resume.next", next.Questions > 0 ? _text.Answers.Format("VocabQuiz_PickUpNext", next.Question, next.Questions)
                : _text.Answers.Format("VocabQuiz_PickUpRound", next.Round), two, style));
        List<Element> foot = canGoOn ? [ActivityScreen.ChapterButton("native.quiz.resume.continue", _text["DailyReview_Continue"], controller.ResumeQuiz, style)] : [];
        List<Element> fresh = canGoOn ? [Parts(style).Small("native.quiz.resume.or", _text["VocabQuiz_Or"])] : [];
        fresh.AddRange(
        [
            style.Sized("native.quiz.start-fresh.title", _text["VocabQuiz_NewRound"], (two ? 26 : 22) * style.TextScale, 600),
            Parts(style).Small("native.quiz.start-fresh.note", _text["VocabQuiz_NewRoundNote"]),
        ]);
        return _screen.Chapter(new(Text("Activity_VocabQuiz"), message, foot), [], fresh, [],
            [canGoOn ? Secondary("native.quiz.start-fresh", Text(NativeText.StartFresh), controller.StartFreshQuiz, style)
                : Primary("native.quiz.start-fresh", Text(NativeText.StartFresh), controller.StartFreshQuiz, style)], style);
    }

    private Element SummaryLayout(NativeQuizState state, AppStyle style)
    {
        const string id = NativeAccess.QuizSummary;
        var two = _screen.TwoPanes(style);
        var said = _text.Summary(state.Words, state.RoundsCompleted, state.MissesComeBack);
        List<Element> message = [ActivityScreen.Message(id, said.Title, two, style)];
        if (said.Body is { } body)
            message.Add(ActivityScreen.Under(id + ".again", body, two, style));
        List<Element> foot = said.Foot is { } tomorrow ? [style.Sized(id + ".tomorrow", tomorrow, LabelSize * style.TextScale, color: Ink)] : [];
        var rows = new List<Element>();
        if (!said.Missed.IsEmpty)
        {
            rows.Add(Parts(style).Small(id + ".missed.title", _text["VocabQuiz_TryAgain"]));
            rows.AddRange(said.Missed.Select((word, index) => MissedRow($"{NativeAccess.QuizSummaryResult}.missed.{index}", word, two, style)));
        }
        rows.AddRange(Words("right", two ? _text["VocabQuiz_RightGroup"] : _text.Answers.Format("VocabQuiz_RightCount", said.Right.Length), said.Right, rows.Count > 0, two, style));
        rows.AddRange(Words("known", Text("Vocabulary_Known"), said.Known, rows.Count > 0, two, style));
        List<Element> done = said.Done is { } leaves ? [style.Sized(id + ".done", leaves, LabelSize * style.TextScale, color: AppColors.Success)] : [];
        return _screen.Chapter(new(said.Label, message, foot), Notices(state, style), rows, done, Ending(state,
            Primary("native.quiz.continue", _text["VocabQuiz_NextRound"], controller.ContinueQuizRound, style), style), style);
    }

    private static ColorPair Ink => ActivityScreen.Ink;

    private Element[] Ending(NativeQuizState state, Element more, AppStyle style) => state.Phase == NativePhase.Error
        ? CanRetry(state) ? [Primary("native.quiz.retry", Text(NativeText.Retry), controller.RetryQuiz, style)] : []
        : [_screen.Pair(style, Secondary("native.quiz.done", _text["VocabQuiz_FinishQuiz"], controller.FinishQuiz, style), more)];

    private Element MissedRow(string id, VocabQuizMissedLine word, bool two, AppStyle style)
    {
        List<Element> parts = [Named(id, word.Word, word.Meaning, two ? 26 : 22, style).Frame(maxWidth: ActivityScreen.Stacks(style) ? null : double.PositiveInfinity, alignment: Alignment.Leading)];
        if (word.Answered is { } answered)
            parts.Add(style.Sized(id + ".answered", answered, LabelSize * style.TextScale, color: AppColors.Danger).MultilineTextAlignment(ActivityScreen.Stacks(style) ? TextAlignment.Leading : TextAlignment.Trailing).FixedSize(false, true));
        return AnswerParts.Beside(id, LayoutMetrics.ItemGap, style, [.. parts]).AccessibilityElement(AccessibilityChildBehavior.Combine);
    }

    private VStack Named(string id, string word, string meaning, double points, AppStyle style) => new(id + ".named")
    {
        Spacing = 2,
        Alignment = HorizontalAlignment.Leading,
        Children = [style.Sized(id + ".word", word, points * style.TextScale, 700, speechLanguage: Speech), style.Sized(id + ".meaning", meaning, LabelSize * style.TextScale, color: AppColors.Secondary)],
    };

    /// <summary>Words with nothing to say about them: in two columns with their meanings, or in one column named in a line.</summary>
    private List<Element> Words(string name, string title, ImmutableArray<VocabQuizRoundWord> words, bool divided, bool two, AppStyle style)
    {
        if (words.IsEmpty)
            return [];
        var id = $"{NativeAccess.QuizSummaryResult}.{name}";
        List<Element> rows = divided ? [new Divider(id + ".divider")] : [];
        rows.Add(two ? Parts(style).Small(id + ".title", title) : style.Sized(id + ".title", title, LabelSize * style.TextScale, 600));
        if (!two)
            rows.Add(style.Sized(id + ".words", string.Join(", ", words.Select(word => word.Word)), LabelSize * style.TextScale, speechLanguage: Speech));
        for (var at = 0; two && at < words.Length; at += 2)
            rows.Add(new HStack($"{id}.{at}")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children = [.. new[] { at, at + 1 }.Select(index => (index < words.Length ? Named($"{id}.{index}", words[index].Word, words[index].Meaning, 21, style) : (Element)new VStack($"{id}.{index}.none") { Children = [] })
                    .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading))],
            });
        return rows;
    }

    private Element DoneLayout(NativeQuizState state, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        List<Element> message = [ActivityScreen.Message(NativeAccess.QuizSummary, _text["VocabQuiz_EveryWordDone"], two, style)];
        if (_text.Totals(state.TotalTurns, state.RoundsCompleted, state.CorrectCount) is { } totals)
            message.Add(ActivityScreen.Under(NativeAccess.QuizSummary + ".totals", totals, two, style));
        List<Element> more =
        [
            Parts(style).Small("native.quiz.fresh-words.label", _text["VocabQuiz_WantMore"]),
            style.Sized("native.quiz.fresh-words.title", Text(NativeText.QuizFreshWords), (two ? 26 : 22) * style.TextScale, 600),
            Parts(style).Small("native.quiz.fresh-words.note", _text["VocabQuiz_FreshNote"]),
        ];
        return _screen.Chapter(new(_text["VocabQuiz_FinishedLabel"], message, []), Notices(state, style), more, [], Ending(state,
            Primary("native.quiz.fresh-words", Text(NativeText.QuizFreshWords), controller.StartFreshWords, style), style), style);
    }

    private Element AllKnownLayout(NativeQuizState state, AppStyle style) => _screen.Chapter(
        new(Text("Activity_VocabQuiz"), [ActivityScreen.Message(NativeAccess.QuizSummary, Text(NativeText.QuizAllKnown), _screen.TwoPanes(style), style)], []), Notices(state, style), [], [],
        state.Phase == NativePhase.Error ? Ending(state, null!, style) : [Primary("native.quiz.done", _text["VocabQuiz_FinishQuiz"], controller.FinishQuiz, style)], style);
}
