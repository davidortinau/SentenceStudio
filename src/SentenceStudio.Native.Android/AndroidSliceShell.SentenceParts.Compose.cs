using AndroidX.Compose;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The feedback on a sentence and the finish that lists them, which Writing, Translation and Describe a
/// Scene share (iOS SentenceParts). What they say is <see cref="SentenceText"/>'s.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>A sentence is large, and stops growing with the learner's text size before a word no longer fits.</summary>
    private double SentenceDp(double sp) => Math.Min(ActivityDp(sp), sp * NativeAdaptiveLayout.ActivitySideBySideMaxTextScale);

    /// <summary>One thing after another for TalkBack, which pauses only at a full stop.</summary>
    private static string SaidInTurn(params string?[] parts) =>
        JoinSaid(" ", [.. parts.Select(part => part?.Trim() is { Length: > 0 } said ? char.IsLetterOrDigit(said[^1]) ? said + "." : said : null)]);

    /// <summary>The learner's sentence and what it is held against, with why beside it.</summary>
    /// <param name="top">Over the title: the progress and any message.</param>
    /// <param name="picture">What the sentence describes, for a width and a height; it stays with the feedback.</param>
    private ActivityPage SentenceFeedbackPage(string id, SentenceFeedbackText said, List<ComposableNode> top, Func<double, double, ComposableNode>? picture,
        List<ComposableNode> buttons, bool two, AndroidVisualPalette palette)
    {
        var title = ActivitySized(id + ".title", WholeWords(said.Title), two ? 28 : 22, said.IsRight ? palette.Success : palette.Text, FontWeight.SemiBold);
        // TalkBack meets the title first, so it says all of the feedback; the sentences can still be read one by one.
        title.Modifier = Modifier.TestTag(id + ".title").ClearAndSetSemantics(semantics => semantics.Heading().ContentDescription(said.Spoken));
        List<ComposableNode> reason = said.Reason is { } why ? [ActivitySized(id + ".reason", why, two ? 18 : ActivityLabelSize, palette.Text)] : [];
        var scores = ActivitySmall(id + ".scores", said.Scores, palette);
        var lines = SentenceLines(id, said, two, palette);
        if (picture is null)
            return two ? new(_ => new([.. top, title], reason, [scores]), _ => new([], lines, []), buttons)
                : new(_ => new([.. top, title], lines, [.. reason, scores]), null, buttons);
        List<ComposableNode> About(ActivityRoom room) => [.. top, picture(room.Width, room.Height * (two ? 0.5 : 0.3)), title, .. reason];
        return two ? new(room => new(About(room), [], [scores]), _ => new([], lines, []), buttons, Halves: true)
            : new(room => new(About(room), lines, [scores]), null, buttons);
    }

    private List<ComposableNode> SentenceLines(string id, SentenceFeedbackText said, bool two, AndroidVisualPalette palette)
    {
        var rows = new List<ComposableNode>();
        foreach (var line in said.Lines)
        {
            var key = $"{id}.{line.Id}";
            if (rows.Count > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            var size = SentenceDp(two ? 36 : 27) * (line.Quiet ? 0.8 : 1);
            var row = new Column(Arrangement.SpacedBy(6))
            {
                Modifier.FillMaxWidth().TestTag(key).ClearAndSetSemantics($"{line.Caption}: {SaidInTurn(line.Text, line.Meaning)}"),
                ActivitySmall(key + ".caption", line.Caption, palette),
                SentenceOrMarked(key + ".text", line.Text, line.Marked, size, line.Wrong ? SquareTone.Wrong : SquareTone.Right, palette),
            };
            if (line.Meaning is { } meaning)
                row.Add(ActivitySmall(key + ".meaning", meaning, palette));
            rows.Add(row);
        }
        return rows;
    }

    private ComposableNode SentenceOrMarked(string key, string text, IReadOnlyList<SentenceWord>? marked, double dp, SquareTone tone, AndroidVisualPalette palette) =>
        marked is not null ? SquareSentence(key, marked, dp, tone, text, palette) : ActivityFixed(key, WholeWords(text), dp, palette.Text, FontWeight.SemiBold);

    /// <summary>The finish: what the session came to, then every sentence, the ones to learn from first.</summary>
    /// <param name="picture">Over the message.</param>
    private ActivityPage SentenceFinishPage(string id, string label, SentenceFinishText said, List<ComposableNode> notices, Func<double, double, ComposableNode>? picture,
        List<ComposableNode> buttons, bool two, AndroidVisualPalette palette)
    {
        List<ComposableNode> message = [ActivityMessage(id, said.Title, two, palette)];
        if (said.Body is { } body)
            message.Add(ActivityUnder(id + ".body", body, two, palette));
        List<ComposableNode> foot = said.Average is { } average ? [ActivitySized(id + ".average", average, ActivityLabelSize, palette.OnPrimary)] : [];
        return new(room => new(ActivityChapterLabel(label, said.Label, palette),
                picture is null ? message : [picture(room.Width, two ? room.Height * 0.4 : 150), .. message], foot),
            _ => new([.. notices, .. FinishedSentences(id, said, palette)], [], []), buttons, Chapter: true);
    }

    private List<ComposableNode> FinishedSentences(string id, SentenceFinishText said, AndroidVisualPalette palette)
    {
        var rows = new List<ComposableNode>();
        foreach (var group in said.Groups)
        {
            var key = $"{id}.{group.Verdict.ToString().ToLowerInvariant()}";
            if (rows.Count > 0)
                rows.Add(new HorizontalDivider { Color = palette.Border });
            rows.Add(ActivitySmall(key + ".title", group.Title, palette));
            for (var i = 0; i < group.Lines.Length; i++)
            {
                var (row, line) = ($"{key}.{i}", group.Lines[i]);
                var parts = new Column(Arrangement.SpacedBy(2))
                {
                    Modifier.FillMaxWidth().TestTag(row).ClearAndSetSemantics(SaidInTurn(line.Text, line.Meaning, line.Wrote)),
                    SentenceOrMarked(row + ".text", line.Text, line.Marked, ActivityDp(20), SquareTone.Right, palette),
                };
                if (line.Meaning is { } meaning)
                    parts.Add(ActivitySmall(row + ".meaning", meaning, palette));
                if (line.Wrote is { } wrote)
                    parts.Add(ActivitySized(row + ".wrote", wrote, ActivityLabelSize, group.Verdict == SentenceVerdict.Compare ? palette.SecondaryText : palette.Danger));
                rows.Add(parts);
            }
        }
        return rows;
    }
}
