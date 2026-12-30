using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The steps whose answer is typed, a word or a sentence: what is asked on one side, the answer large
/// on the other. A missed word stands over the right one, and the right one is typed under them. Each
/// group is spread over the room it has above the keyboard.
/// </summary>
internal sealed partial class DailyReviewComponent
{
    private const double SubjectShare = 0.39;
    private const double PaneInset = 16;
    /// <summary>From this text size a word and what is said of it go over each other, not beside.</summary>
    private static bool Stacks(AppStyle style) => style.TextScale > 1.3;

    private const double LabelSize = 17;
    private const double ShortPane = 400;
    private const double SyllablesOnALine = 6.5;
    private const long RepeatedReturnMs = 600;
    private long _sentAt = -RepeatedReturnMs;

    // The room each pane has: the screen's size alone does not say what the keyboard and buttons leave.
    private readonly Dictionary<string, (double Width, double Height)> _room = [];

    private Element TypedLayout(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var two = TwoPanes(style);
        var buttons = Buttons(state, step, _text.Feedback(step, state.Answer), style);
        // One column over the keyboard: the rows, the line, the reason and Check all have to stay in view,
        // and a sentence needs the lines once it is begun.
        var tight = !two && (state.Answer.MustRetype || step.Kind == DailyReviewStepKind.Sentence && state.Types && state.Answer.Draft.Length > 0
            || Stacks(style) && state.Types) && _room.TryGetValue(NativeDailyReviewAccess.Subject, out var room) && room.Height < ShortPane * style.TextScale;
        List<Element> top = [Progress(state, style, bare: tight)];
        top.InsertRange(0, Notices(state, style));
        var asked = Asked(state, step, two, tight, style);
        var explained = Explained(state, step, two, tight, style);
        if (two)
            return Panes(
                Spread(NativeDailyReviewAccess.Subject, top, asked, explained, [], style),
                Spread(NativeDailyReviewAccess.Action, [], Answered(state, step, NativeDailyReviewAccess.Action, 84, style), [], buttons, style),
                SubjectShare);
        return Spread(NativeDailyReviewAccess.Subject, [.. top, .. asked],
            Answered(state, step, NativeDailyReviewAccess.Subject, style.ViewportWidth >= ColumnMaxWidth ? 104 : 58, style),
            explained, buttons, style, OneColumnMaxWidth);
    }

    /// <summary>
    /// A pane with something at its top, in its middle and at its bottom. With more than fits, as at
    /// a large text size, it scrolls. The field stays the same element whatever is around it, so it
    /// keeps the keyboard.
    /// </summary>
    private Element Spread(string key, List<Element> top, List<Element> middle, List<Element> bottom, Element[] buttons, AppStyle style, double maxWidth = 0,
        ColorPair? fill = null)
    {
        var height = _room.TryGetValue(key, out var room) ? room.Height : 0;
        Element pane = new Scroll(key)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            ScrollDismissesKeyboard = "interactively",
            BackgroundLight = (fill ?? AppColors.Page).Light,
            BackgroundDark = (fill ?? AppColors.Page).Dark,
            Children =
            [
                new VStack(key + ".spread")
                {
                    Spacing = 0,
                    Alignment = HorizontalAlignment.Leading,
                    Children =
                    [
                        Group(".top", top), new Spacer(key + ".above") { MinLength = 8 },
                        Group(".middle", middle), new Spacer(key + ".below") { MinLength = 8 },
                        Group(".bottom", bottom),
                    ],
                }.Padding(new EdgeInsets(8, PaneInset, 8, PaneInset))
                    .Frame(maxWidth: maxWidth > 0 ? maxWidth : double.PositiveInfinity, minHeight: height)
                    .Frame(maxWidth: double.PositiveInfinity),
            ],
        }.OnGeometryChange(size => Measured(key, size.Width, size.Height));
        return buttons.Length == 0 ? pane
            : pane.SafeAreaInset(VerticalEdge.Bottom, 0, [Column(key + ".buttons", buttons, maxWidth, 8, LayoutMetrics.ItemGap, fill ?? AppColors.Page)]);

        Element Group(string name, List<Element> items) => new VStack(key + name)
        {
            Spacing = LayoutMetrics.ItemGap,
            Alignment = HorizontalAlignment.Leading,
            Children = [.. items],
        }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
    }

    private void Measured(string key, double width, double height)
    {
        if (_room.TryGetValue(key, out var room) && Math.Abs(room.Width - width) < 1 && Math.Abs(room.Height - height) < 1)
            return;
        _room[key] = (width, height);
        _host.Publish();
    }

    /// <summary>The width a pane's content has; before it was measured, what the screen's own size suggests.</summary>
    private double ContentWidth(string key, AppStyle style)
    {
        var width = _room.TryGetValue(key, out var room) ? room.Width
            : key == NativeDailyReviewAccess.Action ? style.ViewportWidth * (1 - SubjectShare) : style.ViewportWidth;
        return Math.Max(0, (key == NativeDailyReviewAccess.Action ? width : Math.Min(width, OneColumnMaxWidth)) - 2 * PaneInset);
    }

    // ---- What is asked ------------------------------------------------------------------------

    private List<Element> Asked(NativeDailyReviewState state, DailyReviewStep step, bool two, bool tight, AppStyle style)
    {
        var form = step.Kind is DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence;
        var asked = form ? step.Word : step.Prompt;
        // As large as its longest word allows, and smaller in one column, where the answer is under it.
        var longest = asked.Split(' ').Max(word => word.Length);
        double size = tight ? 22 : two ? form ? 48 : longest > 9 || asked.Length > 24 ? 36 : 56 : asked.Length > 24 ? 24 : 34;
        // Short of room, the question is one line: the word and its ending, or the meaning alone.
        List<Element> lines =
        [
            style.Sized(NativeDailyReviewAccess.Prompt, asked, size * style.TextScale, 700, speechLanguage: form ? Speech : string.Empty),
            style.Sized(NativeDailyReviewAccess.Instruction, step.Kind == DailyReviewStepKind.TypeForm ? _text.Format("DailyReview_WithEnding", step.Ending ?? string.Empty) : _text.Instruction(step, LanguageName),
                (two ? 22 : 18) * style.TextScale),
        ];
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        if (tight && (!form || sentence))
            lines.RemoveAt(1);
        if ((!tight || sentence) && form && (sentence ? step.Meaning : _text.Hint(step)) is { Length: > 0 } hint)
            lines.Add(style.Sized(NativeDailyReviewAccess.Hint, hint, LabelSize * style.TextScale, color: AppColors.Secondary));
        Element text = tight && !Stacks(style) ? new HStack(NativeDailyReviewAccess.Prompt + ".lines") { Spacing = 8, Children = [.. lines] }
            : new VStack(NativeDailyReviewAccess.Prompt + ".lines") { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [.. lines] };
        if (state.Audible is not { } audible)
            return [text];
        return [new HStack(NativeDailyReviewAccess.Prompt + ".row")
        {
            Spacing = LayoutMetrics.ItemGap,
            Children = [text.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), Circle(NativeDailyReviewAccess.Hear, state.Sound switch
            {
                NativeDailyReviewSound.Example => "stop.fill", NativeDailyReviewSound.Loading => "ellipsis", _ => "speaker.wave.2.fill",
            }, _text.Format("DailyReview_Hear", audible), () => Fire(_presenter.HearAsync), style)],
        }];
    }

    /// <summary>What the learner can take from the answer: where it differs, the rule when that is the reason, or that it is right.</summary>
    private List<Element> Explained(NativeDailyReviewState state, DailyReviewStep step, bool two, bool tight, AppStyle style)
    {
        var size = (two ? 20 : 18) * style.TextScale;
        if (step.Kind == DailyReviewStepKind.Sentence)
            return SentenceFeedback(state, step, size, style);
        if (!state.IsAnswered)
            return step.Kind == DailyReviewStepKind.Recall && _text.Hint(step) is { Length: > 0 } hint
                ? [style.Sized(NativeDailyReviewAccess.Hint, hint, LabelSize * style.TextScale, color: AppColors.Secondary)] : [];
        var lines = new List<Element>();
        if (state.Answer.Verdict == DailyReviewVerdict.Right)
        {
            var feedback = _text.Feedback(step, state.Answer)!;
            lines.Add(new HStack(NativeDailyReviewAccess.Feedback + ".right")
            {
                Spacing = 6,
                Children =
                [
                    AppStyle.Glyph(NativeDailyReviewAccess.Feedback + ".mark", "checkmark.circle.fill", AppColors.Success, size: size),
                    style.Sized(NativeDailyReviewAccess.Feedback + ".title", feedback.Title, size * 1.2, 600, AppColors.Success),
                ],
            });
            if (feedback.Body is { Length: > 0 } body)
                lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".body", body, size));
            return lines;
        }
        var compared = DailyReviewText.Compare(step, state.Answer);
        var why = _text.Reason(step, compared);
        // Short of room the rule goes before what the marked squares show already.
        if (_text.Difference(compared) is { } difference && (!tight || why is null))
            lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".title", difference, size, 600));
        if (why is { } reason)
            lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".body", reason, size));
        return lines;
    }

    private List<Element> SentenceFeedback(NativeDailyReviewState state, DailyReviewStep step, double size, AppStyle style)
    {
        if (state.NotInThere)
            return [Panel(_text.Format("DailyReview_NotInThere", step.Word), _text["DailyReview_NotInThereBody"], NativeMessageKind.Warning, style)];
        if (_text.Feedback(step, state.Answer) is not { } feedback)
            return [];
        var (symbol, color) = state.Answer.Verdict switch
        {
            DailyReviewVerdict.Right => ("checkmark.circle.fill", AppColors.Success),
            DailyReviewVerdict.Wrong => ("xmark.circle.fill", AppColors.Danger),
            _ => ("info.circle.fill", AppColors.Secondary),
        };
        List<Element> lines =
        [
            new HStack(NativeDailyReviewAccess.Feedback + ".row")
            {
                Spacing = 6,
                Children =
                [
                    AppStyle.Glyph(NativeDailyReviewAccess.Feedback + ".mark", symbol, color, size: size),
                    style.Sized(NativeDailyReviewAccess.Feedback + ".title", feedback.Title, size, 600),
                ],
            },
        ];
        if (feedback.Body is { Length: > 0 } body)
            lines.Add(style.Sized(NativeDailyReviewAccess.Feedback + ".body", body, size * 0.9));
        return lines;
    }

    // ---- The answer ---------------------------------------------------------------------------

    private List<Element> Answered(NativeDailyReviewState state, DailyReviewStep step, string pane, double wanted, AppStyle style)
    {
        var width = ContentWidth(pane, style);
        var answer = state.Answer;
        if (step.Kind == DailyReviewStepKind.Sentence)
        {
            var size = pane == NativeDailyReviewAccess.Action ? 40 : 30;
            var points = size * Math.Min(style.TextScale, SideBySideMaxTextScale);
            // The corrected sentence stands under the learner's, with the words that changed marked in both.
            if (DailyReviewText.Corrected(step, answer) is { } corrected)
                return
                [
                    Caption("DailyReview_YouWrote"), WordSquares.Sentence(NativeDailyReviewAccess.Input, corrected.Wrote, points, width, SquareTone.Wrong, answer.Input, Speech, style),
                    Caption("DailyReview_Corrected"), WordSquares.Sentence(NativeDailyReviewAccess.Input + ".corrected", corrected.Correct, points, width, SquareTone.Right, answer.Model!, Speech, style),
                ];
            if (!state.Types)
                return
                [
                    .. answer.Input.Length > 0 ? new[] { style.Sized(NativeDailyReviewAccess.Input, answer.Input, points, 600, speechLanguage: Speech) } : [],
                    .. answer is { Verdict: DailyReviewVerdict.Wrong, Model.Length: > 0 }
                        ? new[] { Caption("DailyReview_ExampleTitle"), style.Sized(NativeDailyReviewAccess.Input + ".example", answer.Model, points * 0.8, 600, speechLanguage: Speech) } : [],
                ];
            return [TypingLine(state, step, size, width, style)];

            Element Caption(string key) => style.Sized(NativeDailyReviewAccess.Input + key, _text[key], LabelSize * style.TextScale, color: AppColors.Secondary);
        }
        if (answer.Verdict == DailyReviewVerdict.None)
            return [TypingLine(state, step, 56, width, style)];
        if (answer.Verdict == DailyReviewVerdict.Right)
        {
            var cells = AnswerComparison.Cells(answer.Input);
            return [Row(NativeDailyReviewAccess.Input, [.. cells.Select(cell => new AnswerCell(cell, true))], AnswerComparison.InSquares(answer.Input),
                wanted * 1.4 * style.TextScale, width, SquareTone.Right, _text.Format("DailyReview_YouWroteSpoken", answer.Input), style)];
        }

        // The rows share their columns, so a wrong syllable stands over the right one.
        var compared = DailyReviewText.Compare(step, answer);
        var correct = DailyReviewText.Nearest(step, answer.Input);
        var right = compared?.Correct ?? [.. AnswerComparison.Cells(correct).Select(cell => new AnswerCell(cell, true))];
        var squares = compared?.FitsSquares ?? AnswerComparison.InSquares(correct);
        var stacked = Stacks(style);
        var labelWidth = stacked ? 0 : 84;
        var room = width - labelWidth - (stacked ? 0 : LayoutMetrics.ItemGap);
        // Two rows and the line under them stay in view over the keyboard, down to the smallest square.
        var height = _room.TryGetValue(pane, out var measured) ? measured.Height : 0;
        wanted *= style.TextScale;
        if (height > 0)
            wanted = Math.Min(wanted, Math.Max(WordSquares.Smallest * Math.Clamp(style.TextScale, 1, 1.3),
                (height - (pane == NativeDailyReviewAccess.Action ? 100 : 200) * Math.Max(1, style.TextScale)) / 2));
        var lines = new List<Element>();
        if (compared is not null)
            lines.Add(Labelled("wrote", "DailyReview_YouWrote", Row(NativeDailyReviewAccess.Input + ".wrote", compared.Wrote, squares, wanted, room,
                SquareTone.Wrong, _text.Format("DailyReview_YouWroteSpoken", answer.Input), style)));
        lines.Add(Labelled("correct", "DailyReview_CorrectAnswer", Row(NativeDailyReviewAccess.Input + ".correct", right, squares, wanted, room,
            SquareTone.Right, _text.Format("DailyReview_CorrectAnswerSpoken", correct), style)));
        lines.Add(Labelled("again", "DailyReview_WriteIt", answer.MustRetype ? TypingLine(state, step, Math.Max(32, wanted * 0.6) / Math.Clamp(style.TextScale, 1, SideBySideMaxTextScale), room, style)
            : Row(NativeDailyReviewAccess.Input, [.. right.Where(cell => cell.Text.Length > 0).Select(cell => cell with { Differs = true })], squares, wanted, room,
                SquareTone.Right, _text["DailyReview_Correct"], style)));
        return lines;

        Element Labelled(string name, string key, Element row)
        {
            var id = $"{NativeDailyReviewAccess.Input}.{name}";
            Element label = style.Sized(id + ".label", _text[key], LabelSize * style.TextScale, color: AppColors.Secondary);
            row = row.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
            return stacked ? new VStack(id + ".row") { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [label, row] }
                : new HStack(id + ".row") { Spacing = LayoutMetrics.ItemGap, Children = [label.Frame(width: labelWidth, alignment: Alignment.Leading), row] };
        }
    }

    /// <summary>A word in squares, or in one line of text with the same marks when it is longer, has spaces or is not Korean.</summary>
    private Element Row(string key, IReadOnlyList<AnswerCell> cells, bool squares, double wanted, double width, SquareTone tone, string spoken, AppStyle style)
    {
        if (squares && WordSquares.Side(cells.Count, wanted, width) is { } side)
            return WordSquares.Row(key, [.. cells], side, tone, spoken, style);
        return WordSquares.Line(key, cells, Math.Clamp(width / Math.Max(1, cells.Count), 20, 40 * style.TextScale), tone, spoken, Speech, style);
    }

    /// <summary>
    /// Where the answer is typed: one line of large text on a rule. The room decides the size, never
    /// how long the right answer is, and it stays: iOS does not resize a field that is being typed in.
    /// </summary>
    private Element TypingLine(NativeDailyReviewState state, DailyReviewStep step, double size, double width, AppStyle style)
    {
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        // A word shrinks to stay on the line; a sentence goes on to the next one.
        var points = Math.Min(size * Math.Min(style.TextScale, SideBySideMaxTextScale), sentence ? double.PositiveInfinity : width / SyllablesOnALine);
        return new VStack(NativeDailyReviewAccess.Input + ".line")
        {
            Spacing = 4,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new TextField(NativeDailyReviewAccess.Input)
                {
                    AccessibilityText = _text.Format(sentence ? "DailyReview_YourSentence" : "DailyReview_YourAnswer", LanguageName),
                    Multiline = sentence,
                    IsEnabled = !state.IsGrading,
                    Value = state.Answer.Draft,
                    SpeechLanguage = Speech,
                    Focused = _focused,
                    FocusChanged = focused =>
                    {
                        if (_focused == focused)
                            return;
                        _focused = focused;
                        _host.Publish();
                    },
                    // The keyboard stays up from a missed answer into typing the right one.
                    SubmitBehavior = "keep",
                    Submitted = _ => Check(),
                    Changed = Typed,
                }.Font(style.SizedFont(points, 600)).AutocorrectionDisabled().Frame(minHeight: points * 1.3),
                new VStack(NativeDailyReviewAccess.Input + ".rule") { Children = [] }
                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 2, maxHeight: 2).Background(AppColors.PrimaryText.ToColor()),
            ],
        };
    }

    private void Typed(string text)
    {
        var (before, sentBack) = (_state.Answer.Draft, _state.NotInThere);
        // A sentence wraps, and in a field that wraps Return types a line break: it sends the answer, as elsewhere.
        var sends = text.EndsWith('\n') && text[..^1] == before;
        if (text.Contains('\n'))
            text = text.ReplaceLineEndings(" ").TrimEnd();
        // The field reports the line break again while it is taken out, and then its text without it:
        // neither is an edit, and one press sends once.
        if (text == before && (!sends || Environment.TickCount64 - _sentAt < RepeatedReturnMs))
            return;
        if (sends)
            _sentAt = Environment.TickCount64;
        _presenter.SetDraft(text);
        _state = _presenter.State;
        // Check turns on with the first letter; the other letters need no redraw.
        if (sends || sentBack || string.IsNullOrWhiteSpace(before) != string.IsNullOrWhiteSpace(text))
            _host.Publish();
        if (sends)
            Check();
    }

    /// <summary>The comparison for VoiceOver, which reads it once when the answer is marked.</summary>
    private string? SpokenComparison(DailyReviewStep step, DailyReviewAnswerState answer)
    {
        if (DailyReviewText.Compare(step, answer) is not { } compared)
            return null;
        string?[] parts = [_text.Format("DailyReview_YouWroteSpoken", answer.Input), _text.Format("DailyReview_CorrectAnswerSpoken", DailyReviewText.Nearest(step, answer.Input)),
            _text.Difference(compared), _text.Reason(step, compared)];
        return string.Join(" ", parts.Where(part => part is not null));
    }
}
