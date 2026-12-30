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
    /// <summary>What a pane on the theme's colour says: a small label, the message, what follows it, and at its foot more or a button.</summary>
    private sealed record Chapter(string Label, List<Element> Message, List<Element> Foot);

    private static ColorPair Ink => AppColors.OnPrimary;

    /// <summary>
    /// The coloured pane beside the rest, or over it: in one column it takes the upper half and grows
    /// with what it says.
    /// </summary>
    private Element ChapterLayout(NativeDailyReviewState state, Chapter chapter, List<Element> middle, List<Element> bottom, Element[] buttons, AppStyle style)
    {
        var label = style.Sized(NativeDailyReviewAccess.Title, chapter.Label, LabelSize * style.TextScale, 600, Ink);
        if (TwoPanes(style))
            return Panes(
                Spread(NativeDailyReviewAccess.Subject, [.. Notices(state, style), label], chapter.Message, chapter.Foot, [], style, fill: AppColors.Primary),
                Spread(NativeDailyReviewAccess.Action, [], middle, bottom, buttons, style), 0.5, double.PositiveInfinity);

        var height = _room.TryGetValue(NativeDailyReviewAccess.Subject, out var room) ? room.Height : 0;
        Element Block(string name, List<Element> items) => new VStack(NativeDailyReviewAccess.Subject + name)
        {
            Spacing = LayoutMetrics.ItemGap,
            Alignment = HorizontalAlignment.Leading,
            Children = [.. items],
        }.Frame(maxWidth: OneColumnMaxWidth, alignment: Alignment.Leading).Frame(maxWidth: double.PositiveInfinity);
        Element page = new Scroll(NativeDailyReviewAccess.Subject)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            // The colour goes on up behind the status bar; the part under it has the page's own.
            BackgroundLight = AppColors.Primary.Light,
            BackgroundDark = AppColors.Primary.Dark,
            Children =
            [
                new VStack(NativeDailyReviewAccess.Subject + ".chapter")
                {
                    Spacing = 0,
                    Children =
                    [
                        new VStack(NativeDailyReviewAccess.Subject + ".block")
                        {
                            Spacing = 0,
                            Children =
                            [
                                Block(".label", [.. Notices(state, style), label]), new Spacer(NativeDailyReviewAccess.Subject + ".over") { MinLength = 16 },
                                Block(".message", chapter.Message), new Spacer(NativeDailyReviewAccess.Subject + ".under") { MinLength = 16 },
                                Block(".foot", chapter.Foot),
                            ],
                        }.Padding(new EdgeInsets(12, PaneInset, 20, PaneInset)).Frame(maxWidth: double.PositiveInfinity, minHeight: height * 0.55)
                            .Background(AppColors.Primary.ToColor()),
                        new VStack(NativeDailyReviewAccess.Action)
                        {
                            Spacing = 0,
                            Children = [Block(".middle", middle), new Spacer(NativeDailyReviewAccess.Action + ".under") { MinLength = 12 }, Block(".bottom", bottom)],
                        }.Padding(new EdgeInsets(20, PaneInset, 12, PaneInset)).Frame(maxWidth: double.PositiveInfinity, minHeight: height * 0.45, alignment: Alignment.Top)
                            .Background(AppColors.Page.ToColor()),
                    ],
                },
            ],
        }.OnGeometryChange(size => Measured(NativeDailyReviewAccess.Subject, size.Width, size.Height));
        // Without buttons too, so the foot of the screen is the page's colour.
        return page.SafeAreaInset(VerticalEdge.Bottom, 0, [Column(NativeDailyReviewAccess.Subject + ".buttons", buttons, OneColumnMaxWidth, buttons.Length > 0 ? 8 : 1, LayoutMetrics.ItemGap, AppColors.Page)]);
    }

    /// <summary>The one thing to do on the coloured pane: a button in the page's colours, so it stands out from it in every theme.</summary>
    private static Element ChapterButton(string key, string title, Action action, AppStyle style) => new ActionButton(key)
    {
        Style = "plain",
        FullWidth = true,
        AccessibilityText = title,
        Action = action,
        Children =
        [
            style.Sized(key + ".title", title, 18 * style.TextScale, 600)
                .Frame(maxWidth: double.PositiveInfinity, minHeight: 54)
                .Background(Shape.RoundedRectangle(10).Fill(AppColors.Page.ToColor())).ContentShape(Shape.Rectangle),
        ],
    };

    private static Element Message(string key, string text, bool two, AppStyle style)
    {
        // Large, and smaller for a longer message, so it does not push the button out.
        double size = two ? text.Length > 34 ? 42 : 52 : text.Length > 34 ? 30 : 36;
        return style.Sized(key, text, size * Math.Min(style.TextScale, 1.5), 700, Ink);
    }

    private static Element Under(string key, string text, bool two, AppStyle style) => style.Sized(key, text, (two ? 20 : 18) * style.TextScale, color: Ink);

    // ---- Start --------------------------------------------------------------------------------

    private Element StartLayout(NativeDailyReviewState state, DailyReviewStart start, AppStyle style)
    {
        var two = TwoPanes(style);
        List<Element> message = [Message(NativeDailyReviewAccess.Start + ".title", start.Title, two, style)];
        if (start.Body is { Length: > 0 } body)
            message.Add(Under(NativeDailyReviewAccess.Start + ".body", body, two, style));
        var go = ChapterButton(NativeDailyReviewAccess.Start, start.Button, () => Fire(state.IsResuming ? _presenter.ContinueAsync : _presenter.BeginAsync), style);
        var after = start.After.Select((part, index) => After(index, part, two, style)).ToList();
        return ChapterLayout(state, new(AppController.Text(TitleKey), message, [go]), after,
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
        var two = TwoPanes(style);
        var word = step.Word;
        List<Element> message;
        if (word.Length > 0)
        {
            var wordId = state.Review!.Outcomes.LastOrDefault(outcome => outcome.Target == word)?.WordId ?? string.Empty;
            // As large as the pane holds on one line.
            var size = Math.Min(two ? 108 : 72, ContentWidth(NativeDailyReviewAccess.Subject, style) / Math.Max(2, word.Length) * (word.Any(char.IsAsciiLetter) ? 1.6 : 1.05));
            message =
            [
                style.Sized(NativeDailyReviewAccess.Prompt, word, size, 700, Ink, Speech),
                style.Sized(NativeDailyReviewAccess.Instruction, _text["DailyReview_IsDone"], (two ? 28 : 22) * style.TextScale, 700, Ink),
                Under(NativeDailyReviewAccess.Hint, _text.NewWordReturns(state.Review, wordId), two, style),
            ];
        }
        else
            message = [Message(NativeDailyReviewAccess.Instruction, _text["DailyReview_OfferTitleReturning"], two, style)];
        List<Element> foot =
        [
            ChapterButton(NativeDailyReviewAccess.Next, _text["DailyReview_FinishWithMix"], () => Fire(_presenter.NextAsync), style),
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
        return ChapterLayout(state, new(_text[word.Length > 0 ? "DailyReview_NewWordFinished" : "Activity_DailyReview"], message, foot), more, [], [], style);
    }

    /// <summary>A word to add or to work on instead: in squares, with its meaning and how often it was missed. The whole row is the button.</summary>
    private Element WordRow(DailyReviewCandidate word, int index, string? trailing, Action action, bool two, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.Word}.{index}";
        var missed = _text.Count("DailyReview_Missed", word.Misses);
        List<Element> row =
        [
            Shown(id + ".word", word.Target, two ? 56 : 44, (two ? 0.5 : 0.45) * ContentWidth(two ? NativeDailyReviewAccess.Action : NativeDailyReviewAccess.Subject, style), SquareTone.Plain, word.Target, style),
            new VStack(id + ".lines")
            {
                Spacing = 2,
                Alignment = HorizontalAlignment.Leading,
                Children =
                [
                    style.Sized(id + ".meaning", word.Meaning, 19 * style.TextScale, 600),
                    style.Sized(id + ".missed", missed, LabelSize * style.TextScale, color: AppColors.Secondary),
                ],
            }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading),
        ];
        if (trailing is not null)
            row.Add(style.Sized(id + ".add", trailing, LabelSize * style.TextScale, 600, AppColors.PrimaryText));
        return Choice(id, row, trailing is null ? $"{word.Target}, {word.Meaning}, {missed}" : $"{_text.Format("DailyReview_AddWord", word.Target)}, {word.Meaning}, {missed}",
            action, enabled: true, selected: false, fills: false, style);
    }

    // ---- Finish -------------------------------------------------------------------------------

    private Element FinishLayout(NativeDailyReviewState state, AppStyle style)
    {
        var two = TwoPanes(style);
        var conjugation = state.Mode == DailyReviewMode.Conjugation;
        var label = _text[conjugation ? "DailyReview_ConjugationFinishLabel" : "DailyReview_FinishLabel"];
        Element[] buttons = conjugation
            ? [Primary(NativeDailyReviewAccess.More, _text["Conjugation_More"], () => Fire(_presenter.MoreAsync), style), BackToStudy(style, AppButtonRole.Secondary)]
            : state.Mode == DailyReviewMode.Session && _host.NextStep() is { } following
                ? [Primary(NativeDailyReviewAccess.NextStep, _text.Format("DailyReview_NextStep", following.TitleKey is { } key ? AppController.Text(key) : following.Title),
                    () => _host.OpenNextStep(following), style), BackToStudy(style, AppButtonRole.Secondary)]
                : [BackToStudy(style)];
        if (state.Finish is not { } finish)
            return ChapterLayout(state, new(label, [Waiting(style)], []), [], [], buttons, style);

        List<Element> message = [Message(NativeDailyReviewAccess.Finish, finish.Headline, two, style)];
        // Being written: a moment, and nothing here changes once it can be read.
        if (state.IsWritingNote)
            message.Add(Waiting(style));
        else if (state.Note is { Length: > 0 } note)
            message.Add(Under(NativeDailyReviewAccess.Note, note, two, style));
        if (finish.Next is { } next)
            message.Add(Under(NativeDailyReviewAccess.NoteNext, next, two, style));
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
        return ChapterLayout(state, new(label, message, foot), words, [], buttons, style);
    }

    private static Element Waiting(AppStyle style) => new Progress(NativeDailyReviewAccess.Note + ".loading")
    {
        Title = string.Empty, AccessibilityText = AppController.Text("Common_Loading"), TintLight = Ink.Light, TintDark = Ink.Dark,
    };

    private Element FinishWord(int index, DailyReviewFinishWord word, bool two, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.FinishWord}.{index}";
        var width = ContentWidth(two ? NativeDailyReviewAccess.Action : NativeDailyReviewAccess.Subject, style);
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
            var labelWidth = style.TextScale > 1.3 ? 0 : 88;
            var squares = Row($"{id}.row.{i}", row.Cells, row.Cells.All(cell => cell.Text.Length == 0 || AnswerComparison.InSquares(cell.Text)) && row.Cells.Length <= AnswerComparison.MostSquares,
                (two ? 58 : 44) * Math.Min(style.TextScale, 1.3), width - labelWidth - LayoutMetrics.ItemGap, row.IsRight ? SquareTone.Right : SquareTone.Wrong, row.Spoken, style);
            var name = style.Sized($"{id}.row.{i}.label", row.Label, LabelSize * style.TextScale, color: AppColors.Secondary);
            rows.Add(labelWidth == 0 ? new VStack($"{id}.row.{i}.line") { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [name, squares] }
                : new HStack($"{id}.row.{i}.line") { Spacing = LayoutMetrics.ItemGap, Children = [name.Frame(width: labelWidth, alignment: Alignment.Leading), squares] });
        }
        if (word.Speed is { } speed)
            rows.Add(style.Sized(id + ".speed", speed, LabelSize * style.TextScale, color: AppColors.Secondary));
        return new VStack(id) { Spacing = LayoutMetrics.ItemGap, Alignment = HorizontalAlignment.Leading, Children = [.. rows] };
    }
}
