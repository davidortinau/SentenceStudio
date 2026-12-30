using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The screens between the steps: the start, a new word finished, and the finish. One large message on
/// the theme's own colour, and quietly beside or under it what comes with it.
/// </summary>
internal sealed partial class DailyReviewComponent
{
    private const double LabelSize = ActivityScreen.LabelSize;

    private static ColorPair Ink => ActivityScreen.Ink;

    // ---- Start --------------------------------------------------------------------------------

    private Element StartLayout(NativeDailyReviewState state, DailyReviewStart start, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        List<Element> message = [ActivityScreen.Message(NativeDailyReviewAccess.Start + ".title", start.Title, two, style)];
        if (start.Body is { Length: > 0 } body)
            message.Add(ActivityScreen.Under(NativeDailyReviewAccess.Start + ".body", body, two, style));
        var go = ActivityScreen.ChapterButton(NativeDailyReviewAccess.Start, start.Button, () => Fire(state.IsResuming ? _presenter.ContinueAsync : _presenter.BeginAsync), style);
        var after = start.After.Select((part, index) => After(index, part, two, style)).ToList();
        return _screen.Chapter(new(AppController.Text(TitleKey), message, [go]), Notices(state, style), after,
            [style.Sized(NativeDailyReviewAccess.Start + ".score", _text["DailyReview_NoScore"], LabelSize * style.TextScale, color: AppColors.Secondary)], [], style);
    }

    private static Element After(int index, DailyReviewStartPart part, bool two, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.After}.{index}";
        List<Element> lines =
        [
            style.Sized(id + ".label", part.Label, LabelSize * style.TextScale, color: AppColors.Secondary),
            style.Sized(id + ".title", part.Title, (two ? 28 : 21) * style.TextScale, 600),
        ];
        if (part.Body is { Length: > 0 } body)
            lines.Add(style.Sized(id + ".body", body, LabelSize * style.TextScale, color: AppColors.Secondary));
        return new VStack(id) { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [.. lines] }.Padding(new EdgeInsets(0, 0, two ? 40 : 14, 0))
            .AccessibilityElement(AccessibilityChildBehavior.Combine);
    }

    // ---- A new word finished ------------------------------------------------------------------

    private Element OfferLayout(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var word = step.Word;
        List<Element> message;
        if (word.Length > 0)
        {
            var wordId = state.Review!.Outcomes.LastOrDefault(outcome => outcome.Target == word)?.WordId ?? string.Empty;
            // As large as the pane holds on one line.
            var size = Math.Min(two ? 108 : 72, _screen.SubjectWidth(style) / Math.Max(2, word.Length) * (word.Any(char.IsAsciiLetter) ? 1.6 : 1.05));
            message =
            [
                style.Sized(NativeDailyReviewAccess.Prompt, word, size, 700, Ink, Speech),
                style.Sized(NativeDailyReviewAccess.Instruction, _text["DailyReview_IsDone"], (two ? 28 : 22) * style.TextScale, 700, Ink),
                ActivityScreen.Under(NativeDailyReviewAccess.Hint, _text.NewWordReturns(state.Review, wordId), two, style),
            ];
        }
        else
            message = [ActivityScreen.Message(NativeDailyReviewAccess.Instruction, _text["DailyReview_OfferTitleReturning"], two, style)];
        List<Element> foot =
        [
            ActivityScreen.ChapterButton(NativeDailyReviewAccess.Next, _text["DailyReview_FinishWithMix"], () => Fire(_presenter.NextAsync), style),
            style.Sized(NativeDailyReviewAccess.Next + ".minutes", _text.Format("DailyReview_MixMinutes", DailyReviewRules.MinutesForMix), LabelSize * style.TextScale, color: Ink)
                .Frame(maxWidth: double.PositiveInfinity),
        ];
        List<Element> more =
        [
            style.Sized(NativeDailyReviewAccess.Word + ".title", _text["DailyReview_HaveMoreTime"], (two ? 26 : 22) * style.TextScale, 600),
            style.Sized(NativeDailyReviewAccess.Word + ".body", _text.Format("DailyReview_AddMore", DailyReviewRules.MinutesPerPick), LabelSize * style.TextScale, color: AppColors.Secondary),
            .. (state.CanAdd.IsDefault ? [] : state.CanAdd).Select((candidate, index) => WordRow(candidate, index, _text["DailyReview_Add"],
                () => Fire(token => _presenter.AddAsync(candidate.WordId, token)), two, style)),
        ];
        return _screen.Chapter(new(_text[word.Length > 0 ? "DailyReview_NewWordFinished" : "Activity_DailyReview"], message, foot), Notices(state, style), more, [], [], style);
    }

    /// <summary>A word to add or to work on instead: in squares, with its meaning and how often it was missed. The whole row is the button.</summary>
    private Element WordRow(DailyReviewCandidate word, int index, string? trailing, Action action, bool two, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.Word}.{index}";
        var missed = _text.Count("DailyReview_Missed", word.Misses);
        List<Element> row =
        [
            AnswerParts.Beside(id + ".said", 12, style, Parts(style).Word(id + ".word", word.Target, two ? 56 : 44, (two ? 0.5 : 0.45) * _screen.AnswerWidth(style), SquareTone.Plain, word.Target),
            new VStack(id + ".lines")
            {
                Spacing = 2,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    style.Sized(id + ".meaning", word.Meaning, 19 * style.TextScale, 600),
                    style.Sized(id + ".missed", missed, LabelSize * style.TextScale, color: AppColors.Secondary),
                ],
            }), new Spacer(id + ".space") { MinLength = 0 },
        ];
        if (trailing is not null)
            row.Add(style.Sized(id + ".add", trailing, LabelSize * style.TextScale, 600, AppColors.PrimaryText));
        return AnswerParts.Choice(id, row, trailing is null ? $"{word.Target}, {word.Meaning}, {missed}" : $"{_text.Format("DailyReview_AddWord", word.Target)}, {word.Meaning}, {missed}",
            action, enabled: true, selected: false, fills: false);
    }

    // ---- Finish -------------------------------------------------------------------------------

    private Element FinishLayout(NativeDailyReviewState state, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var conjugation = state.Mode == DailyReviewMode.Conjugation;
        var label = _text[conjugation ? "DailyReview_ConjugationFinishLabel" : "DailyReview_FinishLabel"];
        Element[] buttons = conjugation
            ? [Primary(NativeDailyReviewAccess.More, _text["Conjugation_More"], () => Fire(_presenter.MoreAsync), style), BackToStudy(style, AppButtonRole.Secondary)]
            : state.Mode == DailyReviewMode.Session && _host.NextStep() is { } following
                ? [Primary(NativeDailyReviewAccess.NextStep, _text.Format("DailyReview_NextStep", following.TitleKey is { } key ? AppController.Text(key) : following.Title),
                    () => _host.OpenNextStep(following), style), BackToStudy(style, AppButtonRole.Secondary)]
                : [BackToStudy(style)];
        if (state.Finish is not { } finish)
            return _screen.Chapter(new(label, [ActivityScreen.Waiting(NativeDailyReviewAccess.Note + ".loading")], []), Notices(state, style), [], [], buttons, style);

        List<Element> message = [ActivityScreen.Message(NativeDailyReviewAccess.Finish, finish.Headline, two, style)];
        // Being written: a moment, and nothing here changes once it can be read.
        if (state.IsWritingNote)
            message.Add(ActivityScreen.Waiting(NativeDailyReviewAccess.Note + ".loading"));
        else if (state.Note is { Length: > 0 } note)
            message.Add(ActivityScreen.Under(NativeDailyReviewAccess.Note, note, two, style));
        if (finish.Next is { } next)
            message.Add(ActivityScreen.Under(NativeDailyReviewAccess.NoteNext, next, two, style));
        var foot = new List<Element>();
        if (finish is { SameWord: { } same, SameForm: { } form })
            foot.Add(new VStack(NativeDailyReviewAccess.SameChange)
            {
                Spacing = 4,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    style.Sized(NativeDailyReviewAccess.SameChange + ".label", _text["DailyReview_SameChange"], LabelSize * style.TextScale, color: Ink),
                    style.Sized(NativeDailyReviewAccess.SameChange + ".words", $"{same} → {form}", (two ? 30 : 24) * style.TextScale, 700, Ink, Speech),
                ],
            }.AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel($"{_text["DailyReview_SameChange"]} {same}, {form}"));
        var words = new List<Element>();
        for (var i = 0; i < finish.Words.Length; i++)
        {
            if (i > 0)
                words.Add(new Divider($"{NativeDailyReviewAccess.FinishWord}.{i}.divider"));
            words.Add(FinishWord(i, finish.Words[i], two, style));
        }
        if (finish.More > 0)
            words.Add(style.Sized(NativeDailyReviewAccess.FinishWord + ".more", _text.Format("DailyReview_AndMore", finish.More), LabelSize * style.TextScale, color: AppColors.Secondary));
        return _screen.Chapter(new(label, message, foot), Notices(state, style), words, [], buttons, style);
    }

    private Element FinishWord(int index, DailyReviewFinishWord word, bool two, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.FinishWord}.{index}";
        var width = _screen.AnswerWidth(style);
        List<Element> rows =
        [
            new HStack(id + ".head")
            {
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    style.Sized(id + ".word", $"{word.Word}, {word.Meaning}", (two ? 20 : 18) * style.TextScale, 600).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                    style.Sized(id + ".when", word.When, LabelSize * style.TextScale, color: AppColors.Secondary),
                ],
            },
        ];
        for (var i = 0; i < word.Rows.Length; i++)
        {
            var row = word.Rows[i];
            var labelWidth = ActivityScreen.Stacks(style) ? 0 : 88;
            var squares = Parts(style).Row($"{id}.row.{i}", row.Cells, row.Cells.All(cell => cell.Text.Length == 0 || AnswerComparison.InSquares(cell.Text)) && row.Cells.Length <= AnswerComparison.MostSquares,
                (two ? 58 : 44) * Math.Min(style.TextScale, 1.3), width - labelWidth - LayoutMetrics.ItemGap, row.IsRight ? SquareTone.Right : SquareTone.Wrong, row.Spoken);
            var name = style.Sized($"{id}.row.{i}.label", row.Label, LabelSize * style.TextScale, color: AppColors.Secondary);
            rows.Add(labelWidth == 0 ? new VStack($"{id}.row.{i}.line") { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [name, squares] }
                : new HStack($"{id}.row.{i}.line") { Spacing = LayoutMetrics.ItemGap, Children = [name.Frame(width: labelWidth, alignment: Alignment.Leading), squares] });
        }
        if (word.Speed is { } speed)
            rows.Add(style.Sized(id + ".speed", speed, LabelSize * style.TextScale, color: AppColors.Secondary));
        return new VStack(id) { Spacing = LayoutMetrics.ItemGap, Alignment = HorizontalAlignment.Leading, Children = [.. rows] };
    }
}
