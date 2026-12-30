using AndroidX.Compose;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The steps that are answered without typing: choosing a meaning or a word, why a stem changes, the
/// real forms, and saying a phrase. The question and what it is about on one side; the choices, which
/// share the height, on the other.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private DailyReviewPage DailyReviewShownPage(NativeDailyReviewState state, DailyReviewStep step, bool two, AndroidVisualPalette palette)
    {
        var swapping = _dailyReviewSwapping;
        // The question, short: the word it is about stands under it.
        var question = swapping ? DailyReviewWords["DailyReview_PickAnother"]
            : step.Kind == DailyReviewStepKind.SpotForms ? DailyReviewWords["DailyReview_AskSpotShort"]
            : DailyReviewWords.Instruction(step, LanguageName(state.Language));
        List<ComposableNode> Top()
        {
            var heading = DailyReviewSized(NativeDailyReviewAccess.Instruction, question, two ? 26 : 21, palette.Text, FontWeight.SemiBold);
            heading.Modifier = Modifier.TestTag(NativeDailyReviewAccess.Instruction).Semantics(semantics => semantics.Heading());
            return [.. DailyReviewNotices(state, palette), DailyReviewProgressBars(state, bare: false, palette), heading];
        }
        List<ComposableNode> About(DailyReviewRoom room) => swapping ? [] : DailyReviewAbout(state, step, room, two, palette);
        List<ComposableNode> Explained() => swapping ? [] : DailyReviewExplainedShown(state, step, two, palette);
        List<ComposableNode> Choices(DailyReviewRoom room) => swapping
            ? [.. state.Review!.Candidates.Where(word => word.WordId != state.Review.PickWordId).Select((word, index) => DailyReviewWordRow(word, index, null, () =>
                {
                    _dailyReviewSwapping = false;
                    DailyReviewCommand((presenter, token) => presenter.SwapAsync(word.WordId, token));
                }, room, two, palette))]
            : step.Kind switch
            {
                DailyReviewStepKind.WhatChanged => DailyReviewChanges(step, room, two, palette),
                DailyReviewStepKind.SpotForms => DailyReviewForms(state, step, room, two, palette),
                DailyReviewStepKind.Say => [DailyReviewRecorder(state, two, palette)],
                _ => [.. step.Options.Select((_, index) => DailyReviewOptionRow(state, step, index, room, two, palette))],
            };
        List<ComposableNode> buttons = swapping
            ? [Action(DailyReviewWords["DailyReview_KeepThisWord"], NativeDailyReviewAccess.KeepWord,
                () => Publish(() => _dailyReviewSwapping = false), true, primary: false)]
            : DailyReviewButtons(state, step);
        return two
            ? new(room => new(Top(), About(room), Explained()), room => new([], Choices(room), []), buttons)
            : new(room => new([.. Top(), .. About(room)], Choices(room), Explained()), null, buttons);
    }

    // ---- What it is about ---------------------------------------------------------------------

    private List<ComposableNode> DailyReviewAbout(NativeDailyReviewState state, DailyReviewStep step, DailyReviewRoom room, bool two,
        AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Prompt;
        double side = two ? 76 : 54;
        // In one column the button that plays it stands beside it.
        var width = room.Width - (two || state.Audible is null ? 0 : 60);
        var lines = new List<ComposableNode>();
        void Hint()
        {
            if (!state.IsAnswered && DailyReviewWords.Hint(step) is { } hint)
                lines.Add(DailyReviewSmall(NativeDailyReviewAccess.Hint, hint, palette));
        }
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                lines.Add(DailyReviewSized(id, DailyReviewWords.WhatChanged(step), two ? 24 : 18, palette.Text));
                break;
            // In one column the list needs the height: the word and its meaning are one line.
            case DailyReviewStepKind.SpotForms when !two:
                lines.Add(DailyReviewBeside(Modifier.FillMaxWidth(), 10,
                    DailyReviewSized(id, step.Word, 30, palette.Text, FontWeight.Bold),
                    DailyReviewSmall(id + ".meaning", step.Meaning, palette)));
                Hint();
                break;
            case DailyReviewStepKind.SpotForms:
                lines.Add(SquaresOrText(id, step.Word, side, width, SquareTone.Plain, step.Word, palette));
                lines.Add(DailyReviewSized(id + ".meaning", step.Meaning, 22, palette.Text));
                Hint();
                break;
            case DailyReviewStepKind.Say when state.PhraseLoading:
                lines.Add(StudyLoading(id + ".loading", palette));
                break;
            case DailyReviewStepKind.Say:
                lines.Add(DailyReviewSized(id, step.Prompt, two ? step.Prompt.Length > 16 ? 34 : 46 : step.Prompt.Length > 16 ? 26 : 34,
                    palette.Text, FontWeight.Bold));
                if (step.PromptMeaning is { Length: > 0 } meaning)
                    lines.Add(DailyReviewSized(NativeDailyReviewAccess.Hint, meaning, two ? 20 : 18, palette.SecondaryText));
                break;
            default:
                lines.Add(step.PromptIsTarget ? SquaresOrText(id, step.Prompt, side, width, SquareTone.Plain, step.Prompt, palette)
                    : DailyReviewSized(id, step.Prompt, two ? step.Prompt.Length > 24 ? 34 : 48 : 32, palette.Text, FontWeight.Bold));
                // The form stands over the word it comes from, so what became of the stem can be seen.
                if (step.Kind == DailyReviewStepKind.MeaningForm && state.IsAnswered)
                {
                    var from = DailyReviewWords["DailyReview_ComesFromShort"];
                    lines.Add(DailyReviewSmall(id + ".from", $"↓ {from}", palette));
                    lines.Add(SquaresOrText(id + ".word", step.Word, side, width, SquareTone.Plain, $"{from} {step.Word}", palette));
                }
                break;
        }
        if (state.Audible is not { } audible)
            return lines;
        if (two)
            return [.. lines, DailyReviewHear(state, audible, palette)];
        var column = new Column(Arrangement.SpacedBy(6)) { Modifier.FillMaxWidth() };
        foreach (var line in lines)
            column.Add(line);
        return [DailyReviewWithHear(state, column, palette)];
    }

    private List<ComposableNode> DailyReviewExplainedShown(NativeDailyReviewState state, DailyReviewStep step, bool two, AndroidVisualPalette palette)
    {
        ComposableNode Small(string text) => DailyReviewSmall(NativeDailyReviewAccess.Hint, text, palette);
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged: return [Small(DailyReviewWords["DailyReview_FilledChanges"])];
            case DailyReviewStepKind.Say: return [Small(DailyReviewWords["DailyReview_SpeakingNotGraded"])];
        }
        if (DailyReviewWords.Feedback(step, state.Answer) is not { } feedback)
            return step.Kind == DailyReviewStepKind.Meaning && state is { CanSwap: true, PickMisses: > 0 }
                ? [Small(DailyReviewWords.Count("DailyReview_MissedTimes", state.PickMisses))] : [];
        double size = two ? 20 : 18;
        if (step.Kind != DailyReviewStepKind.SpotForms)
            return DailyReviewVerdictLines(state.Answer.Verdict, feedback, size, palette);
        var real = step.Options.Count(option => option.IsRight);
        var found = state.Answer.Chosen.Count(index => step.Options[index].IsRight);
        List<ComposableNode> said = [DailyReviewSized(NativeDailyReviewAccess.Feedback + ".title", found == real && feedback.IsRight
            ? DailyReviewWords["DailyReview_FoundAll"] : DailyReviewWords.Format("DailyReview_FoundSome", found, real), size, palette.Text, FontWeight.SemiBold)];
        if (step.LookAlike is null)
            said.Add(Small(DailyReviewWords["DailyReview_DashedWrong"]));
        return said;
    }

    // ---- The choices --------------------------------------------------------------------------

    private ComposableNode DailyReviewOptionRow(NativeDailyReviewState state, DailyReviewStep step, int index, DailyReviewRoom room, bool two,
        AndroidVisualPalette palette)
    {
        var option = step.Options[index];
        var id = $"{NativeDailyReviewAccess.Option}.{index}";
        var chosen = state.Answer.Chosen.Contains(index);
        var asksWord = !step.PromptIsTarget;
        var (word, meaning) = asksWord ? (option.Text, option.Note) : (option.Note, option.Text);
        var tone = !state.IsAnswered ? SquareTone.Plain : option.IsRight ? SquareTone.Right : chosen ? SquareTone.Wrong : SquareTone.Plain;
        var said = new List<ComposableNode>();
        // The choices show one language until one is taken; then each says what it was, which is where a mix-up shows.
        if (word is { Length: > 0 } && (asksWord || state.IsAnswered))
            said.Add(SquaresOrText(id + ".word", word, two ? 56 : 44, room.Width * (DailyReviewStacks ? 0.8 : 0.5), tone, word, palette));
        if (!asksWord || state.IsAnswered)
            said.Add(DailyReviewSized(id + ".text", meaning ?? string.Empty, state.IsAnswered ? two ? 20 : 18 : two ? 28 : 22,
                palette.Text, FontWeight.SemiBold));
        List<ComposableNode> row = [DailyReviewBeside(Modifier.Weight(1f), 12, [.. said])];
        // What an answered choice was, by symbol and words as well as colour.
        var mark = !state.IsAnswered ? null : option.IsRight ? DailyReviewWords["DailyReview_Correct"]
            : chosen ? DailyReviewWords["DailyReview_YourChoice"] : null;
        if (mark is not null)
        {
            if (two)
                row.Add(DailyReviewSized(id + ".mark.text", mark, DailyReviewLabelSize, palette.Text, FontWeight.SemiBold));
            row.Add(DailyReviewMarkIcon(id + ".mark", option.IsRight, option.IsRight ? palette.Success : palette.Danger, 24));
        }
        var spoken = DailyReviewJoin(", ", option.Text, state.IsAnswered ? option.Note : null, mark);
        // Beside the question the choices share the height.
        var height = two ? (room.Height - 32) / step.Options.Length - 12 : 56;
        return DailyReviewChoice(id, row, spoken, () => DailyReviewCommand((presenter, token) => presenter.ChooseAsync(index, token)), palette,
            !state.IsAnswered, chosen && !state.IsAnswered, Math.Max(56, height));
    }

    // ---- Why it changes -----------------------------------------------------------------------

    private List<ComposableNode> DailyReviewChanges(DailyReviewStep step, DailyReviewRoom room, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Row;
        var scale = WindowFontScale;
        var beside = !DailyReviewStacks;
        var side = SquareSide(Math.Max(1, step.Rows.Max(row => row.Text.Length)), (two ? 62 : 44) * Math.Min(scale, 1.4),
            room.Width - (beside ? 100 : 0) - 12) ?? 40;
        var rows = new List<ComposableNode>();
        if (two)
            rows.Add(new Row(Arrangement.SpacedBy(12))
            {
                Modifier.FillMaxWidth(),
                new Box
                {
                    Modifier.Width((float)(step.Rows.Max(row => Math.Max(1, row.Word.Length)) * (side + SquareGap) - SquareGap)),
                    DailyReviewSmall(id + ".head.word", DailyReviewWords["DailyReview_WordPart"], palette),
                },
                DailyReviewSmall(id + ".head.ending", DailyReviewWords["DailyReview_EndingPart"], palette),
            });
        for (var i = 0; i < step.Rows.Length; i++)
        {
            var (row, key) = (step.Rows[i], $"{id}.{i}");
            var word = row.Word.Length > 0 ? row.Word : row.Text;
            var said = DailyReviewWords[row.Changes ? "DailyReview_Changes" : "DailyReview_Stays"];
            var squares = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                SquareWord(key + ".word", word, side, row.Changes ? SquareTone.Filled : SquareTone.Plain, word, palette),
            };
            if (row.Text.Length > word.Length)
                squares.Add(SquareWord(key + ".ending", row.Text[word.Length..], side, SquareTone.Plain, row.Text[word.Length..], palette));
            var note = DailyReviewSized(key + ".note", said, DailyReviewLabelSize, row.Changes ? palette.Primary : palette.SecondaryText,
                row.Changes ? FontWeight.SemiBold : null);
            var spoken = Modifier.FillMaxWidth().TestTag(key).ClearAndSetSemantics($"{row.Text}, {said}");
            rows.Add(beside
                ? new Row(Arrangement.SpaceBetween, Alignment.Vertical.CenterVertically) { spoken, squares, note }
                : new Column(Arrangement.SpacedBy(2)) { spoken, squares, note });
        }
        return rows;
    }

    // ---- The real forms -----------------------------------------------------------------------

    private List<ComposableNode> DailyReviewForms(NativeDailyReviewState state, DailyReviewStep step, DailyReviewRoom room, bool two,
        AndroidVisualPalette palette)
    {
        var scale = WindowFontScale;
        var (longest, wanted) = (step.Options.Max(option => option.Text.Length), (two ? 58 : 38) * Math.Min(scale, 1.4));
        var alone = room.Width - 60 * Math.Max(1, scale) - 24;
        // With a form and a note too long for one line, what such a row says goes under its squares.
        var noted = alone - (state.IsAnswered ? step.Options.Max(option => NoteWidth(FormNote(step, option, two))) * scale + 12 : 0);
        var beside = !DailyReviewStacks && SquareSide(longest, wanted, noted, SmallestFormSquare) is not null;
        // Every row has the same columns, so the forms can be compared down the list.
        var side = SquareSide(longest, wanted, beside ? noted : alone, SmallestFormSquare) ?? SmallestFormSquare;
        List<ComposableNode> rows = [.. step.Options.Select((option, index) =>
        {
            var id = $"{NativeDailyReviewAccess.Option}.{index}";
            var chosen = state.Answer.Chosen.Contains(index);
            var meant = !option.IsRight && step.LookAlike is null ? option.Note : null;
            IReadOnlyList<AnswerCell> cells = state.IsAnswered && meant is not null ? AnswerComparison.Of(option.Text, meant).Wrote
                : [.. AnswerComparison.Cells(option.Text).Select(cell => new AnswerCell(cell, state.IsAnswered && (option.IsRight || chosen)))];
            var tone = !state.IsAnswered ? SquareTone.Plain : option.IsRight ? SquareTone.Right : SquareTone.Wrong;
            var said = state.IsAnswered ? FormNote(step, option, two: true) : chosen ? DailyReviewWords["DailyReview_Selected"] : null;
            var squares = new Row { Modifier.Weight(1f), SquareRow(id + ".text", cells, side, tone, option.Text, palette) };
            var row = new List<ComposableNode> { squares };
            // A chosen row keeps its mark after checking: which ones were the learner's is half of what it says.
            if (chosen || state.IsAnswered && option.IsRight)
            {
                var color = !state.IsAnswered ? palette.Primary : option.IsRight ? palette.Success : palette.Danger;
                row.Add(chosen ? DailyReviewMarkIcon(id + ".mark", !state.IsAnswered || option.IsRight, color, 24)
                    : new Box { Modifier.Size(20).Border(2, color, 10).TestTag(id + ".mark") });
            }
            if (state.IsAnswered && said is not null)
            {
                var note = DailyReviewSized(id + ".note", FormNote(step, option, two)!, DailyReviewLabelSize, palette.Text,
                    option.IsRight ? null : FontWeight.SemiBold);
                var taken = cells.Count * (side + SquareGap) + (row.Count > 1 ? 48 : 12) + NoteWidth(FormNote(step, option, two)) * scale;
                if (beside || !DailyReviewStacks && taken <= room.Width - 24)
                    row.Add(note);
                else
                {
                    var marks = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically) { Modifier.FillMaxWidth() };
                    foreach (var part in row)
                        marks.Add(part);
                    row = [new Column { Modifier.Weight(1f), marks, note }];
                }
            }
            var spoken = DailyReviewJoin(", ", option.Text, state.IsAnswered && chosen ? DailyReviewWords["DailyReview_YourChoice"] : null, said);
            return DailyReviewChoice(id, row, spoken, () => DailyReviewCommand((presenter, token) => presenter.ToggleAsync(index, token)),
                palette, !state.IsAnswered, chosen, AndroidVisualTheme.ControlHeight);
        })];
        if (beside || DailyReviewStacks)
            return rows;
        // Some are two lines: closer together, so what the marks mean still has room under them.
        var list = new Column(Arrangement.SpacedBy(6)) { Modifier.FillMaxWidth() };
        foreach (var row in rows)
            list.Add(row);
        return [list];
    }

    /// <summary>The smallest square of a form in the list, where the rows are compared and not studied.</summary>
    private const double SmallestFormSquare = 32;

    /// <summary>What a checked form was; on a phone the form it should have been stands behind an arrow.</summary>
    private string? FormNote(DailyReviewStep step, DailyReviewOption option, bool two) =>
        option.IsRight ? DailyReviewWords["DailyReview_RealForm"]
            : option.Note is not { } note ? null
            : step.LookAlike is not null ? DailyReviewWords.Format("DailyReview_FormOfOther", note)
            : two ? DailyReviewWords.Format("DailyReview_ShouldBe", note) : $"→ {note}";

    /// <summary>About how wide a note is at normal text size: a syllable is nearly square, a Latin letter about half that.</summary>
    private static double NoteWidth(string? note) =>
        note is null ? 0 : note.Sum(letter => letter >= '\u1100' ? 0.95 : letter == ' ' ? 0.3 : 0.52) * DailyReviewLabelSize;

    // ---- Saying it ----------------------------------------------------------------------------

    private ComposableNode DailyReviewRecorder(NativeDailyReviewState state, bool two, AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Record;
        var label = DailyReviewWords[state.IsRecording ? "DailyReview_Recording"
            : state.HasRecording ? "DailyReview_TapToRecordAgain" : "DailyReview_TapToRecord"];
        var size = two ? 116 : 96;
        var record = new FilledIconButton(() => DailyReviewCommand((presenter, token) => presenter.RecordAsync(token)), enabled: true)
        {
            Modifier = Modifier.Size(size).TestTag(id).Semantics(semantics => semantics.ContentDescription(label)),
        };
        record.Add(new Icon(state.IsRecording ? Resource.Drawable.ic_stop : Resource.Drawable.ic_mic, null)
        {
            Modifier = Modifier.Size(size * 2 / 5),
            Tint = palette.OnPrimary,
        });
        var caption = DailyReviewSized(id + ".label", label, 20, palette.Text, FontWeight.SemiBold);
        caption.Align = TextAlign.Center;
        var rows = new Column(Arrangement.SpacedBy(14), Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxWidth().TestTag(id + ".rows"),
            record,
            caption,
        };
        if (!state.HasRecording || state.IsRecording)
            return rows;
        var compare = DailyReviewSmall(id + ".compare", DailyReviewWords["DailyReview_CompareBoth"], palette);
        compare.Align = TextAlign.Center;
        rows.Add(compare);
        var both = DailyReviewWords["DailyReview_PlayBoth"];
        var playing = state.Sound != NativeDailyReviewSound.None;
        var play = new OutlinedButton(onClick: () => DailyReviewCommand((presenter, token) => presenter.PlayBothAsync(token)), enabled: true)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(NativeDailyReviewAccess.PlayBoth)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(both);
                    semantics.Selected(playing);
                }),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        var content = new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically);
        if (playing)
            content.Add(new Icon(Resource.Drawable.ic_stop, null) { Modifier = Modifier.Size(18), Tint = palette.Primary });
        content.Add(new Text(both));
        play.Add(content);
        rows.Add(play);
        return rows;
    }
}
