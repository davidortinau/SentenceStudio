using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using ComposeButton = AndroidX.Compose.Button;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The screens between the steps: the start, a new word finished, and the finish. One large message on
/// the theme's own colour, and quietly beside or under it what comes with it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>
    /// In one column the coloured part takes the upper half and grows with what it says; the rest is
    /// under it. Both scroll together.
    /// </summary>
    private static ComposableNode DailyReviewChapterColumn(DailyReviewPage page, Modifier place, ComposeScrollState scroll, AndroidVisualPalette palette)
    {
        const int widest = (int)NativeAdaptiveLayout.DailyReviewColumnWidth;
        ComposableNode Part(string key, DailyReviewGroups groups, double height, int top, int bottom, Color fill) =>
            new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxWidth().Background(fill),
                new Column(Arrangement.SpaceBetween)
                {
                    DailyReviewWidth(widest).HeightIn(min: (float)height)
                        .Padding(start: AndroidVisualTheme.PagePadding, top: top, end: AndroidVisualTheme.PagePadding, bottom: bottom).TestTag(key),
                    DailyReviewGroup(groups.Top),
                    DailyReviewGroup(groups.Middle, 12),
                    DailyReviewGroup(groups.Bottom),
                },
            };
        var pane = new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
        {
            place,
            new BoxWithConstraints(room =>
            {
                var inside = DailyReviewRoomOf(room, widest);
                return new Column
                {
                    Modifier.FillMaxSize().VerticalScroll(scroll),
                    Part(NativeDailyReviewAccess.Subject, page.Subject(inside), inside.Height * 0.55, 12, 20, palette.Primary),
                    Part(NativeDailyReviewAccess.Action, page.Action!(inside), inside.Height * 0.45, 8, 12, palette.Background),
                };
            })
            {
                Modifier = Modifier.FillMaxWidth().Weight(1f),
            },
        };
        if (page.Buttons.Count > 0)
            pane.Add(DailyReviewButtonBar(NativeDailyReviewAccess.Subject, page.Buttons, widest));
        return pane;
    }

    /// <summary>The one thing to do on the coloured pane: a button in the page's colours, so it stands out from it in every theme.</summary>
    private ComposableNode DailyReviewChapterButton(string key, string title, AndroidVisualPalette palette,
        Func<NativeDailyReviewPresenter, CancellationToken, Task<NativeDailyReviewState>> command) => new Composed(composer =>
        {
            var button = new ComposeButton(() => DailyReviewCommand(command), enabled: true)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: 54).TestTag(key).Semantics(semantics => semantics.ContentDescription(title)),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
                Colors = composer.ButtonColors(containerColor: palette.Background, contentColor: palette.Text,
                    disabledContainerColor: palette.Background, disabledContentColor: palette.Text),
            };
            var label = DailyReviewSized(key + ".title", title, 18, palette.Text, FontWeight.SemiBold);
            label.Align = TextAlign.Center;
            button.Add(label);
            return button;
        });

    /// <summary>The message: large, and smaller for a longer one, so it does not push the button out.</summary>
    private ComposableNode DailyReviewMessage(string key, string value, bool two, AndroidVisualPalette palette)
    {
        // Android breaks a line inside a Korean word; at this size its words stay whole.
        var whole = string.Concat(value.Select((letter, i) => i > 0 && !char.IsWhiteSpace(letter) && !char.IsWhiteSpace(value[i - 1])
            ? "\u2060" + letter : letter.ToString()));
        var text = DailyReviewSized(key, whole, two ? value.Length > 34 ? 42 : 52 : value.Length > 34 ? 30 : 36, palette.OnPrimary, FontWeight.Bold);
        text.Modifier = Modifier.TestTag(key).ClearAndSetSemantics(semantics => semantics.Heading().ContentDescription(value));
        return text;
    }

    private Text DailyReviewUnder(string key, string value, bool two, AndroidVisualPalette palette) =>
        DailyReviewSized(key, value, two ? 20 : 18, palette.OnPrimary);

    /// <summary>What the coloured pane is about. The app bar over it already says which activity this is.</summary>
    private List<ComposableNode> DailyReviewChapterTop(NativeDailyReviewState state, string? label, AndroidVisualPalette palette)
    {
        var top = DailyReviewNotices(state, palette);
        if (label is not null)
            top.Add(DailyReviewSized(NativeDailyReviewAccess.Title + ".label", label, DailyReviewLabelSize, palette.OnPrimary, FontWeight.SemiBold));
        return top;
    }

    // ---- Start --------------------------------------------------------------------------------

    private DailyReviewPage DailyReviewStartPage(NativeDailyReviewState state, DailyReviewStart start, bool two, AndroidVisualPalette palette)
    {
        List<ComposableNode> message = [DailyReviewMessage(NativeDailyReviewAccess.Start + ".title", start.Title, two, palette)];
        if (start.Body is { Length: > 0 } body)
            message.Add(DailyReviewUnder(NativeDailyReviewAccess.Start + ".body", body, two, palette));
        var go = DailyReviewChapterButton(NativeDailyReviewAccess.Start, start.Button, palette, state.IsResuming
            ? (presenter, token) => presenter.ContinueAsync(token) : (presenter, token) => presenter.BeginAsync(token));
        return new(_ => new(DailyReviewChapterTop(state, null, palette), message, [go]),
            _ => new([], [.. start.After.Select((part, index) => DailyReviewAfter(index, part, two, palette))],
                [DailyReviewSmall(NativeDailyReviewAccess.Start + ".score", DailyReviewWords["DailyReview_NoScore"], palette)]), [], Chapter: true);
    }

    private ComposableNode DailyReviewAfter(int index, DailyReviewStartPart part, bool two, AndroidVisualPalette palette)
    {
        var id = $"{NativeDailyReviewAccess.After}.{index}";
        var lines = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().Padding(bottom: two ? 28 : 8).TestTag(id).Semantics(mergeDescendants: true, _ => { }),
            DailyReviewSmall(id + ".label", part.Label, palette),
            DailyReviewSized(id + ".title", part.Title, two ? 28 : 21, palette.Text, FontWeight.SemiBold),
        };
        if (part.Body is { Length: > 0 } body)
            lines.Add(DailyReviewSmall(id + ".body", body, palette));
        return lines;
    }

    // ---- A new word finished ------------------------------------------------------------------

    private DailyReviewPage DailyReviewOfferPage(NativeDailyReviewState state, DailyReviewStep step, bool two, AndroidVisualPalette palette)
    {
        var word = step.Word;
        List<ComposableNode> Message(DailyReviewRoom room)
        {
            if (word.Length == 0)
                return [DailyReviewMessage(NativeDailyReviewAccess.Instruction, DailyReviewWords["DailyReview_OfferTitleReturning"], two, palette)];
            var wordId = state.Review!.Outcomes.LastOrDefault(outcome => outcome.Target == word)?.WordId ?? string.Empty;
            // As large as the pane holds on one line.
            var size = Math.Min(two ? 108 : 72, room.Width / Math.Max(2, word.Length) * (word.Any(char.IsAsciiLetter) ? 1.6 : 1.05));
            return
            [
                DailyReviewFixed(NativeDailyReviewAccess.Prompt, word, size, palette.OnPrimary, FontWeight.Bold),
                DailyReviewSized(NativeDailyReviewAccess.Instruction, DailyReviewWords["DailyReview_IsDone"], two ? 28 : 22, palette.OnPrimary, FontWeight.Bold),
                DailyReviewUnder(NativeDailyReviewAccess.Hint, DailyReviewWords.NewWordReturns(state.Review, wordId), two, palette),
            ];
        }
        var minutes = DailyReviewSized(NativeDailyReviewAccess.Next + ".minutes",
            DailyReviewWords.Format("DailyReview_MixMinutes", DailyReviewRules.MinutesForMix), DailyReviewLabelSize, palette.OnPrimary);
        minutes.Modifier = Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Next + ".minutes");
        minutes.Align = TextAlign.Center;
        return new(room => new(DailyReviewChapterTop(state, word.Length > 0 ? DailyReviewWords["DailyReview_NewWordFinished"] : null, palette), Message(room),
            [
                DailyReviewChapterButton(NativeDailyReviewAccess.Next, DailyReviewWords["DailyReview_FinishWithMix"], palette, (presenter, token) => presenter.NextAsync(token)),
                minutes,
            ]),
            room => new([],
            [
                DailyReviewSized(NativeDailyReviewAccess.Word + ".title", DailyReviewWords["DailyReview_HaveMoreTime"], two ? 26 : 22, palette.Text, FontWeight.SemiBold),
                DailyReviewSmall(NativeDailyReviewAccess.Word + ".body", DailyReviewWords.Format("DailyReview_AddMore", DailyReviewRules.MinutesPerPick), palette),
                .. (state.CanAdd.IsDefault ? [] : state.CanAdd).Select((candidate, index) => DailyReviewWordRow(candidate, index, DailyReviewWords["DailyReview_Add"],
                    () => DailyReviewCommand((presenter, token) => presenter.AddAsync(candidate.WordId, token)), room, two, palette)),
            ], []), [], Chapter: true);
    }

    /// <summary>A word to add or to work on instead: in squares, with its meaning and how often it was missed. The whole row is the button.</summary>
    private ComposableNode DailyReviewWordRow(DailyReviewCandidate word, int index, string? trailing, Action action, DailyReviewRoom room, bool two,
        AndroidVisualPalette palette)
    {
        var id = $"{NativeDailyReviewAccess.Word}.{index}";
        var missed = DailyReviewWords.Count("DailyReview_Missed", word.Misses);
        List<ComposableNode> row =
        [
            DailyReviewBeside(Modifier.Weight(1f), 12,
                SquaresOrText(id + ".word", word.Target, two ? 56 : 44, (DailyReviewStacks ? 0.75 : two ? 0.5 : 0.45) * room.Width, SquareTone.Plain, word.Target, palette),
                new Column(Arrangement.SpacedBy(2))
                {
                    DailyReviewSized(id + ".meaning", word.Meaning, 19, palette.Text, FontWeight.SemiBold),
                    DailyReviewSmall(id + ".missed", missed, palette),
                }),
        ];
        if (trailing is not null)
            row.Add(DailyReviewSized(id + ".add", trailing, DailyReviewLabelSize, palette.Primary, FontWeight.SemiBold));
        return DailyReviewChoice(id, row, DailyReviewJoin(", ",
            trailing is null ? word.Target : DailyReviewWords.Format("DailyReview_AddWord", word.Target), word.Meaning, missed), action, palette);
    }

    // ---- Finish -------------------------------------------------------------------------------

    private DailyReviewPage DailyReviewFinishPage(NativeDailyReviewState state, bool two, AndroidVisualPalette palette)
    {
        var conjugation = state.Mode == DailyReviewMode.Conjugation;
        var label = DailyReviewWords[conjugation ? "DailyReview_ConjugationFinishLabel" : "DailyReview_FinishLabel"];
        List<ComposableNode> buttons = conjugation
            ? [Action(DailyReviewWords["Conjugation_More"], NativeDailyReviewAccess.More,
                () => DailyReviewCommand((presenter, token) => presenter.MoreAsync(token)), true), DailyReviewBackToStudy(primary: false)]
            : state.Mode == DailyReviewMode.Session && NextPlanStep() is { } following
                ? [Action(DailyReviewWords.Format("DailyReview_NextStep", following.TitleKey is { } key ? Localize(key) : following.Title),
                    NativeDailyReviewAccess.NextStep, () => OpenNextPlanStep(following), !Busy.Value), DailyReviewBackToStudy(primary: false)]
                : [DailyReviewBackToStudy()];
        // Being written: a moment, and nothing here changes once it can be read.
        ComposableNode Waiting() => new CircularProgressIndicator
        {
            Modifier = Modifier.Size(24).TestTag(NativeDailyReviewAccess.Note + ".loading")
                .Semantics(semantics => semantics.ContentDescription(Localize("Common_Loading"))),
            Color = palette.OnPrimary,
        };
        if (state.Finish is not { } finish)
            return new(_ => new(DailyReviewChapterTop(state, label, palette), [Waiting()], []), _ => new([], [], []), buttons, Chapter: true);

        List<ComposableNode> message = [DailyReviewMessage(NativeDailyReviewAccess.Finish, finish.Headline, two, palette)];
        if (state.IsWritingNote)
            message.Add(Waiting());
        else if (state.Note is { Length: > 0 } note)
            message.Add(DailyReviewUnder(NativeDailyReviewAccess.Note, note, two, palette));
        if (finish.Next is { } next)
            message.Add(DailyReviewUnder(NativeDailyReviewAccess.NoteNext, next, two, palette));
        var foot = new List<ComposableNode>();
        if (finish is { SameWord: { } same, SameForm: { } form })
        {
            var change = DailyReviewWords["DailyReview_SameChange"];
            foot.Add(new Column(Arrangement.SpacedBy(4))
            {
                Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.SameChange).ClearAndSetSemantics($"{change} {same}, {form}"),
                DailyReviewSized(NativeDailyReviewAccess.SameChange + ".label", change, DailyReviewLabelSize, palette.OnPrimary),
                DailyReviewSized(NativeDailyReviewAccess.SameChange + ".words", $"{same} → {form}", two ? 30 : 24, palette.OnPrimary, FontWeight.Bold),
            });
        }
        return new(_ => new(DailyReviewChapterTop(state, label, palette), message, foot), room =>
        {
            var words = new List<ComposableNode>();
            for (var i = 0; i < finish.Words.Length; i++)
            {
                if (i > 0)
                    words.Add(new HorizontalDivider { Color = palette.Border });
                words.Add(DailyReviewFinishWord(i, finish.Words[i], room, two, palette));
            }
            if (finish.More > 0)
                words.Add(DailyReviewSmall(NativeDailyReviewAccess.FinishWord + ".more", DailyReviewWords.Format("DailyReview_AndMore", finish.More), palette));
            return new([], words, []);
        }, buttons, Chapter: true);
    }

    private ComposableNode DailyReviewFinishWord(int index, DailyReviewFinishWord word, DailyReviewRoom room, bool two, AndroidVisualPalette palette)
    {
        var id = $"{NativeDailyReviewAccess.FinishWord}.{index}";
        var scale = WindowFontScale;
        var name = DailyReviewSized(id + ".word", $"{word.Word}, {word.Meaning}", two ? 20 : 18, palette.Text, FontWeight.SemiBold);
        name.Modifier = Modifier.Weight(1f).TestTag(id + ".word");
        var rows = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().TestTag(id),
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth(),
                name,
                DailyReviewSmall(id + ".when", word.When, palette),
            },
        };
        for (var i = 0; i < word.Rows.Length; i++)
        {
            var (row, key) = (word.Rows[i], $"{id}.row.{i}");
            var labelWidth = DailyReviewStacks ? 0 : (int)(88 * Math.Max(1, scale));
            var squares = SquaresOrLine(key, row.Cells, row.Cells.Length <= AnswerComparison.MostSquares
                    && row.Cells.All(cell => cell.Text.Length == 0 || AnswerComparison.InSquares(cell.Text)),
                (two ? 58 : 44) * Math.Min(scale, 1.3), room.Width - labelWidth - 12, row.IsRight ? SquareTone.Right : SquareTone.Wrong, row.Spoken, palette);
            var label = DailyReviewSmall(key + ".label", row.Label, palette);
            rows.Add(labelWidth == 0 ? new Column(Arrangement.SpacedBy(2)) { Modifier.FillMaxWidth(), label, squares }
                : new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
                {
                    Modifier.FillMaxWidth(),
                    new Box { Modifier.Width(labelWidth), label },
                    squares,
                });
        }
        if (word.Speed is { } speed)
            rows.Add(DailyReviewSmall(id + ".speed", speed, palette));
        return rows;
    }
}
