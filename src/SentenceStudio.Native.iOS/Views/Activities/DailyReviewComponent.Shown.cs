using System.Collections.Immutable;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The steps that are answered without typing: choosing a meaning or a word, why a stem changes, the
/// real forms, and saying a phrase. The question and what it is about on one side; the choices, which
/// share the height, on the other.
/// </summary>
internal sealed partial class DailyReviewComponent
{
    private Element ShownLayout(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var two = TwoPanes(style);
        var feedback = _text.Feedback(step, state.Answer);
        List<Element> top =
        [
            .. Notices(state, style),
            Progress(state, style, bare: false),
            style.Sized(NativeDailyReviewAccess.Instruction, _swapping ? _text["DailyReview_PickAnother"] : Question(step), (two ? 26 : 21) * style.TextScale, 600),
        ];
        var pane = two ? NativeDailyReviewAccess.Action : NativeDailyReviewAccess.Subject;
        var width = ContentWidth(pane, style);
        var about = _swapping ? [] : About(state, step, two, style);
        var explained = _swapping ? [] : ExplainedShown(state, step, feedback, two, style);
        List<Element> action = _swapping
            ? [.. state.Review!.Candidates.Where(word => word.WordId != state.Review.PickWordId).Select((word, index) => WordRow(word, index, null, () =>
                {
                    _swapping = false;
                    Fire(token => _presenter.SwapAsync(word.WordId, token));
                }, two, style))]
            : step.Kind switch
            {
                DailyReviewStepKind.WhatChanged => Changes(step, width, two, style),
                DailyReviewStepKind.SpotForms => Forms(state, step, width, two, style),
                DailyReviewStepKind.Say => Recorder(state, two, style),
                _ => [.. step.Options.Select((_, index) => Option(state, step, index, width, two, style))],
            };
        Element[] buttons = _swapping
            ? [style.Button(NativeDailyReviewAccess.KeepWord, _text["DailyReview_KeepThisWord"], () => Swapping(false), AppButtonRole.Secondary, fullWidth: true)]
            : Buttons(state, step, feedback, style);
        return two
            ? Panes(Spread(NativeDailyReviewAccess.Subject, top, about, explained, [], style),
                Spread(NativeDailyReviewAccess.Action, [], action, [], buttons, style), SubjectShare)
            : Spread(NativeDailyReviewAccess.Subject, [.. top, .. about], action, explained, buttons, style, OneColumnMaxWidth);
    }

    private void Swapping(bool on)
    {
        _swapping = on;
        _host.Publish();
    }

    /// <summary>The question, short: the word it is about stands under it.</summary>
    private string Question(DailyReviewStep step) => step.Kind == DailyReviewStepKind.SpotForms ? _text["DailyReview_AskSpotShort"] : _text.Instruction(step, LanguageName);

    /// <summary>A word in squares, or as text when it has spaces, is long or is not Korean.</summary>
    private Element Shown(string id, string word, double side, double width, SquareTone tone, string spoken, AppStyle style) =>
        AnswerComparison.InSquares(word) && WordSquares.Side(AnswerComparison.Cells(word).Length, side * Math.Min(style.TextScale, 1.5), width) is { } fits
            ? WordSquares.Word(id, word, fits, tone, spoken, style)
            : style.Sized(id, word, (word.Length > 14 ? side * 0.4 : side * 0.6) * Math.Min(style.TextScale, 1.5), 700, speechLanguage: word.Any(c => c > 0x2E80) ? Speech : string.Empty);

    private static Element Beside(string id, double spacing, AppStyle style, params Element[] parts) => Stacks(style)
        ? new VStack(id) { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = parts } : new HStack(id) { Spacing = spacing, Children = parts };

    // ---- What it is about ---------------------------------------------------------------------

    private List<Element> About(NativeDailyReviewState state, DailyReviewStep step, bool two, AppStyle style)
    {
        var width = ContentWidth(NativeDailyReviewAccess.Subject, style);
        var side = two ? 76 : 54;
        var lines = new List<Element>();
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                lines.Add(style.Sized(NativeDailyReviewAccess.Prompt, _text.WhatChanged(step), (two ? 24 : 18) * style.TextScale));
                break;
            // In one column the list needs the height: the word and its meaning are one line.
            case DailyReviewStepKind.SpotForms when !two:
                lines.Add(Beside(NativeDailyReviewAccess.Prompt + ".line", 10, style,
                    style.Sized(NativeDailyReviewAccess.Prompt, step.Word, 30 * style.TextScale, 700, speechLanguage: Speech),
                    style.Sized(NativeDailyReviewAccess.Prompt + ".meaning", step.Meaning, LabelSize * style.TextScale, color: AppColors.Secondary)));
                if (!state.IsAnswered && _text.Hint(step) is { } other)
                    lines.Add(style.Sized(NativeDailyReviewAccess.Hint, other, LabelSize * style.TextScale, color: AppColors.Secondary));
                break;
            case DailyReviewStepKind.SpotForms:
                lines.Add(Shown(NativeDailyReviewAccess.Prompt, step.Word, side, width, SquareTone.Plain, step.Word, style));
                lines.Add(style.Sized(NativeDailyReviewAccess.Prompt + ".meaning", step.Meaning, (two ? 22 : 18) * style.TextScale));
                if (!state.IsAnswered && _text.Hint(step) is { } hint)
                    lines.Add(style.Sized(NativeDailyReviewAccess.Hint, hint, LabelSize * style.TextScale, color: AppColors.Secondary));
                break;
            case DailyReviewStepKind.Say when state.PhraseLoading:
                lines.Add(new Progress(NativeDailyReviewAccess.Prompt + ".loading") { Title = string.Empty, AccessibilityText = AppController.Text("Common_Loading") });
                break;
            case DailyReviewStepKind.Say:
                lines.Add(style.Sized(NativeDailyReviewAccess.Prompt, step.Prompt, (two ? step.Prompt.Length > 16 ? 34 : 46 : step.Prompt.Length > 16 ? 26 : 34) * style.TextScale, 700, speechLanguage: Speech));
                if (step.PromptMeaning is { Length: > 0 } meaning)
                    lines.Add(style.Sized(NativeDailyReviewAccess.Hint, meaning, (two ? 20 : 18) * style.TextScale, color: AppColors.Secondary));
                break;
            default:
                lines.Add(step.PromptIsTarget ? Shown(NativeDailyReviewAccess.Prompt, step.Prompt, side, width - (two ? 0 : 52), SquareTone.Plain, step.Prompt, style)
                    : style.Sized(NativeDailyReviewAccess.Prompt, step.Prompt, (two ? step.Prompt.Length > 24 ? 34 : 48 : 32) * style.TextScale, 700));
                // The form stands over the word it comes from, so what became of the stem can be seen.
                if (step.Kind == DailyReviewStepKind.MeaningForm && state.IsAnswered)
                {
                    lines.Add(style.Sized(NativeDailyReviewAccess.Prompt + ".from", $"↓ {_text["DailyReview_ComesFromShort"]}", LabelSize * style.TextScale, color: AppColors.Secondary));
                    lines.Add(Shown(NativeDailyReviewAccess.Prompt + ".word", step.Word, side, width, SquareTone.Plain, $"{_text["DailyReview_ComesFromShort"]} {step.Word}", style));
                }
                break;
        }
        if (state.Audible is not { } audible)
            return lines;
        var hear = Circle(NativeDailyReviewAccess.Hear, state.Sound switch
        {
            NativeDailyReviewSound.Example => "stop.fill", NativeDailyReviewSound.Loading => "ellipsis", _ => "speaker.wave.2.fill",
        }, _text.Format("DailyReview_Hear", audible), () => Fire(_presenter.HearAsync), style, !state.IsRecording);
        if (two)
            return [.. lines, hear];
        return [new HStack(NativeDailyReviewAccess.Prompt + ".row")
        {
            Spacing = LayoutMetrics.ItemGap,
            Children =
            [
                new VStack(NativeDailyReviewAccess.Prompt + ".lines") { Spacing = 6, Alignment = HorizontalAlignment.Leading, Children = [.. lines] }
                    .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
                hear,
            ],
        }];
    }

    private List<Element> ExplainedShown(NativeDailyReviewState state, DailyReviewStep step, DailyReviewFeedback? feedback, bool two, AppStyle style)
    {
        Element Small(string text) => style.Sized(NativeDailyReviewAccess.Hint, text, LabelSize * style.TextScale, color: AppColors.Secondary);
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged: return [Small(_text["DailyReview_FilledChanges"])];
            case DailyReviewStepKind.Say: return [Small(_text["DailyReview_SpeakingNotGraded"])];
        }
        if (feedback is null)
            return step.Kind == DailyReviewStepKind.Meaning && state is { CanSwap: true, PickMisses: > 0 } ? [Small(_text.Count("DailyReview_MissedTimes", state.PickMisses))] : [];
        var size = (two ? 20 : 18) * style.TextScale;
        if (step.Kind == DailyReviewStepKind.SpotForms)
        {
            var real = step.Options.Count(option => option.IsRight);
            var found = state.Answer.Chosen.Count(index => step.Options[index].IsRight);
            List<Element> said = [style.Sized(NativeDailyReviewAccess.Feedback + ".title", found == real && feedback.IsRight ? _text["DailyReview_FoundAll"] : _text.Format("DailyReview_FoundSome", found, real), size, 600)];
            if (step.LookAlike is null)
                said.Add(Small(_text["DailyReview_DashedWrong"]));
            return said;
        }
        List<Element> lines =
        [
            new HStack(NativeDailyReviewAccess.Feedback + ".row")
            {
                Spacing = 6,
                Children =
                [
                    AppStyle.Glyph(NativeDailyReviewAccess.Feedback + ".mark", feedback.IsRight ? "checkmark.circle.fill" : "xmark.circle.fill", feedback.IsRight ? AppColors.Success : AppColors.Danger, size: size),
                    style.Sized(NativeDailyReviewAccess.Feedback + ".title", feedback.Title, size, 600),
                ],
            },
        ];
        if (feedback.Body is { Length: > 0 } body)
            lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".body", body, size * 0.9));
        return lines;
    }

    // ---- The choices --------------------------------------------------------------------------

    /// <summary>A row that is a button until it is answered; then it only says what it was. Its line marks a choice, and rows share the height.</summary>
    private static Element Choice(string id, List<Element> row, string spoken, Action action, bool enabled, bool selected, bool fills, AppStyle style)
    {
        var line = (selected ? AppColors.Primary : AppColors.Border).ToColor();
        var shape = Shape.RoundedRectangle(8);
        Element label = new HStack(id + ".row") { Spacing = 12, Children = [.. row] }
            .Padding(new EdgeInsets(4, 12, 4, 12))
            .Frame(maxWidth: double.PositiveInfinity, minHeight: LayoutMetrics.MinimumTouchHeight, maxHeight: fills ? double.PositiveInfinity : null, alignment: Alignment.Leading)
            .Background(shape.Fill(AppColors.Elevated.ToColor())).Overlay(shape.StrokeBorder(line, selected ? 3 : 1)).ContentShape(shape);
        return enabled
            ? new ActionButton(id) { Style = "plain", FlexibleWidth = true, AccessibilityText = spoken, AccessibilitySelected = selected, Action = action, Children = [label] }
            : label.AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel(spoken).AccessibilityIdentifier(id);
    }

    private Element Option(NativeDailyReviewState state, DailyReviewStep step, int index, double width, bool two, AppStyle style)
    {
        var option = step.Options[index];
        var id = $"{NativeDailyReviewAccess.Option}.{index}";
        var chosen = state.Answer.Chosen.Contains(index);
        var asksWord = !step.PromptIsTarget;
        var (word, meaning) = asksWord ? (option.Text, option.Note) : (option.Note, option.Text);
        var tone = !state.IsAnswered ? SquareTone.Plain : option.IsRight ? SquareTone.Right : chosen ? SquareTone.Wrong : SquareTone.Plain;
        var said = new List<Element>();
        // The choices show one language until one is taken; then each says what it was, which is where a mix-up shows.
        if (word is { Length: > 0 } && (asksWord || state.IsAnswered))
            said.Add(Shown(id + ".word", word, two ? 56 : 44, width * 0.5, tone, word, style));
        if (!asksWord || state.IsAnswered)
            said.Add(style.Sized(id + ".text", meaning ?? string.Empty, (state.IsAnswered ? two ? 20 : 18 : two ? 28 : 22) * style.TextScale, 600));
        List<Element> row = [Beside(id + ".said", 12, style, [.. said]), new Spacer(id + ".space") { MinLength = 0 }];
        var mark = !state.IsAnswered ? null : option.IsRight ? _text["DailyReview_Correct"] : chosen ? _text["DailyReview_YourChoice"] : null;
        if (mark is not null)
        {
            var color = option.IsRight ? AppColors.Success : AppColors.Danger;
            if (two)
                row.Add(style.Sized(id + ".mark.text", mark, LabelSize * style.TextScale, 600));
            row.Add(AppStyle.Glyph(id + ".mark", option.IsRight ? "checkmark.circle.fill" : "xmark.circle.fill", color, size: 20));
        }
        var spoken = string.Join(", ", new[] { option.Text, state.IsAnswered ? option.Note : null, mark }.Where(part => !string.IsNullOrEmpty(part)));
        return Choice(id, row, spoken, () => Fire(token => _presenter.ChooseAsync(index, token)), !state.IsAnswered, chosen && !state.IsAnswered, fills: two, style);
    }

    // ---- Why it changes -----------------------------------------------------------------------

    private List<Element> Changes(DailyReviewStep step, double width, bool two, AppStyle style)
    {
        var most = Math.Max(1, step.Rows.Max(row => row.Text.Length));
        var side = WordSquares.Side(most, (two ? 62 : 44) * Math.Min(style.TextScale, 1.4), width - (style.TextScale > 1.3 ? 0 : 100) - 12) ?? 40;
        var rows = new List<Element>();
        if (two)
            rows.Add(new HStack(NativeDailyReviewAccess.Row + ".head")
            {
                Spacing = 12,
                Children =
                [
                    style.Sized(NativeDailyReviewAccess.Row + ".head.word", _text["DailyReview_WordPart"], LabelSize * style.TextScale, color: AppColors.Secondary)
                        .Frame(width: step.Rows.Max(row => Math.Max(1, row.Word.Length)) * (side + WordSquares.Gap) - WordSquares.Gap, alignment: Alignment.Leading),
                    style.Sized(NativeDailyReviewAccess.Row + ".head.ending", _text["DailyReview_EndingPart"], LabelSize * style.TextScale, color: AppColors.Secondary),
                ],
            });
        for (var i = 0; i < step.Rows.Length; i++)
        {
            var (row, id) = (step.Rows[i], $"{NativeDailyReviewAccess.Row}.{i}");
            var word = row.Word.Length > 0 ? row.Word : row.Text;
            var said = _text[row.Changes ? "DailyReview_Changes" : "DailyReview_Stays"];
            List<Element> parts = [WordSquares.Word(id + ".word", word, side, row.Changes ? SquareTone.Filled : SquareTone.Plain, word, style)];
            if (row.Text.Length > word.Length)
                parts.Add(WordSquares.Word(id + ".ending", row.Text[word.Length..], side, SquareTone.Plain, row.Text[word.Length..], style));
            parts.Add(new Spacer(id + ".space") { MinLength = 0 });
            parts.Add(style.Sized(id + ".note", said, LabelSize * style.TextScale, row.Changes ? 600 : 400, row.Changes ? AppColors.PrimaryText : AppColors.Secondary));
            rows.Add(new HStack(id) { Spacing = 12, Children = [.. parts] }
                .AccessibilityElement(AccessibilityChildBehavior.Ignore).AccessibilityLabel($"{row.Text}, {said}").AccessibilityIdentifier(id));
        }
        return rows;
    }

    // ---- The real forms -----------------------------------------------------------------------

    private List<Element> Forms(NativeDailyReviewState state, DailyReviewStep step, double width, bool two, AppStyle style)
    {
        // Every row has the same columns, so the forms can be compared down the list.
        var most = step.Options.Max(option => option.Text.Length);
        var side = WordSquares.Side(most, (two ? 58 : 38) * Math.Min(style.TextScale, 1.4), width - (state.IsAnswered ? two ? 170 : 120 : 60) - 24) ?? 36;
        return [.. step.Options.Select((option, index) =>
        {
            var id = $"{NativeDailyReviewAccess.Option}.{index}";
            var chosen = state.Answer.Chosen.Contains(index);
            var meant = !option.IsRight && step.LookAlike is null ? option.Note : null;
            var cells = state.IsAnswered && meant is not null ? AnswerComparison.Of(option.Text, meant).Wrote
                : [.. AnswerComparison.Cells(option.Text).Select(cell => new AnswerCell(cell, state.IsAnswered && (option.IsRight || chosen)))];
            var tone = !state.IsAnswered ? SquareTone.Plain : option.IsRight ? SquareTone.Right : SquareTone.Wrong;
            var said = !state.IsAnswered ? chosen ? _text["DailyReview_Selected"] : null
                : option.IsRight ? _text["DailyReview_RealForm"]
                : meant is not null ? _text.Format("DailyReview_ShouldBe", meant) : option.Note is { } other ? _text.Format("DailyReview_FormOfOther", other) : null;
            List<Element> row =
            [
                WordSquares.Row(id + ".text", cells, side, tone, option.Text, style),
                new Spacer(id + ".space") { MinLength = 0 },
            ];
            // A chosen row keeps its mark after checking: which ones were the learner's is half of what it says.
            if (chosen || state.IsAnswered && option.IsRight)
                row.Add(AppStyle.Glyph(id + ".mark", state.IsAnswered && !option.IsRight ? "xmark.circle.fill" : chosen ? "checkmark.circle.fill" : "circle",
                    !state.IsAnswered ? AppColors.PrimaryText : option.IsRight ? AppColors.Success : AppColors.Danger, size: 20));
            if (state.IsAnswered && said is not null)
                row.Add(style.Sized(id + ".note", !two && meant is not null ? $"→ {meant}" : said, LabelSize * style.TextScale, option.IsRight ? 400 : 600));
            var spoken = string.Join(", ", new[] { option.Text, state.IsAnswered && chosen ? _text["DailyReview_YourChoice"] : null, said }.Where(part => !string.IsNullOrEmpty(part)));
            return Choice(id, row, spoken, () => Fire(token => _presenter.ToggleAsync(index, token)), !state.IsAnswered, chosen, fills: false, style);
        })];
    }

    // ---- Saying it ----------------------------------------------------------------------------

    private List<Element> Recorder(NativeDailyReviewState state, bool two, AppStyle style)
    {
        var label = _text[state.IsRecording ? "DailyReview_Recording" : state.HasRecording ? "DailyReview_TapToRecordAgain" : "DailyReview_TapToRecord"];
        List<Element> rows =
        [
            Circle(NativeDailyReviewAccess.Record, state.IsRecording ? "stop.fill" : "mic.fill", label, () => Fire(_presenter.RecordAsync), style, prominent: two ? 116 : 96),
            style.Sized(NativeDailyReviewAccess.Record + ".label", label, 20 * style.TextScale, 600),
        ];
        if (state.HasRecording && !state.IsRecording)
        {
            rows.Add(style.Sized(NativeDailyReviewAccess.Record + ".compare", _text["DailyReview_CompareBoth"], LabelSize * style.TextScale, color: AppColors.Secondary));
            rows.Add(style.Button(NativeDailyReviewAccess.PlayBoth, _text["DailyReview_PlayBoth"], () => Fire(_presenter.PlayBothAsync), AppButtonRole.Secondary,
                selected: state.Sound != NativeDailyReviewSound.None));
        }
        return [new VStack(NativeDailyReviewAccess.Record + ".rows") { Spacing = 14, Alignment = HorizontalAlignment.Center, Children = [.. rows] }
            .Frame(maxWidth: double.PositiveInfinity)];
    }
}
