using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// The feedback on a sentence and the finish that lists them, which Writing, Translation and Describe a
/// Scene share. What they say is <see cref="SentenceText"/>'s.
/// </summary>
internal sealed class SentenceParts(ActivityScreen screen, string speech, AppStyle style)
{
    private const double LabelSize = ActivityScreen.LabelSize;

    private Element Small(string id, string value, ColorPair? color = null) => ActivityScreen.Small(id, value, style, color);

    /// <summary>The learner's sentence and what it is held against, with why beside it.</summary>
    /// <param name="top">Over the title: the progress and any message.</param>
    /// <param name="picture">What the sentence describes; it stays with the feedback.</param>
    internal Element Feedback(string id, SentenceFeedbackText said, List<Element> top, Element? picture, Element[] buttons)
    {
        var two = screen.TwoPanes(style);
        var title = style.Sized(id + ".title", said.Title, (two ? 28 : 22) * style.TextScale, 600, said.IsRight ? AppColors.Success : null);
        List<Element> reason = said.Reason is { } why ? [style.Sized(id + ".reason", why, (two ? 18 : LabelSize) * style.TextScale).FixedSize(false, true)] : [];
        var scores = Small(id + ".scores", said.Scores);
        if (picture is not null)
            top = [picture, .. top];
        top.Add(title);
        return picture is not null && !two
            ? screen.Practice([.. top, .. reason], [], Lines(id, said), [scores], buttons, style, halves: true)
            : screen.Practice(top, two ? reason : [], Lines(id, said), two ? [scores] : [.. reason, scores], buttons, style, halves: picture is not null);
    }

    private List<Element> Lines(string id, SentenceFeedbackText said)
    {
        var width = screen.AnswerWidth(style);
        var points = (screen.TwoPanes(style) ? 36 : 27) * Math.Min(style.TextScale, NativeAdaptiveLayout.ActivitySideBySideMaxTextScale);
        var rows = new List<Element>();
        foreach (var line in said.Lines)
        {
            var key = $"{id}.{line.Id}";
            if (rows.Count > 0)
                rows.Add(new Divider(key + ".divider"));
            rows.Add(Small(key + ".caption", line.Caption));
            var size = line.Quiet ? points * 0.8 : points;
            rows.Add(line.Marked is { } marked
                ? WordSquares.Sentence(key, marked, size, width, line.Wrong ? SquareTone.Wrong : SquareTone.Right, line.Text, speech, style)
                : style.Sized(key, line.Text, size, 600, speechLanguage: speech).FixedSize(false, true));
            if (line.Meaning is { } meaning)
                rows.Add(Small(key + ".meaning", meaning));
        }
        return rows;
    }

    /// <summary>The finish: what the session came to, then every sentence, the ones to learn from first.</summary>
    /// <param name="picture">Over the message.</param>
    internal Element Finish(string id, SentenceFinishText said, List<Element> notices, Element? picture, Element[] buttons)
    {
        var two = screen.TwoPanes(style);
        List<Element> message = [ActivityScreen.Message(id, said.Title, two, style)];
        if (picture is not null)
            message.Insert(0, picture);
        if (said.Body is { } body)
            message.Add(ActivityScreen.Under(id + ".body", body, two, style));
        List<Element> foot = said.Average is { } average ? [style.Sized(id + ".average", average, LabelSize * style.TextScale, color: ActivityScreen.Ink)] : [];
        return screen.Chapter(new(said.Label, message, foot), notices, Sentences(id, said), [], buttons, style);
    }

    private List<Element> Sentences(string id, SentenceFinishText said)
    {
        var width = screen.AnswerWidth(style);
        var points = 20 * style.TextScale;
        var rows = new List<Element>();
        foreach (var group in said.Groups)
        {
            var key = $"{id}.{group.Verdict.ToString().ToLowerInvariant()}";
            if (rows.Count > 0)
                rows.Add(new Divider(key + ".divider"));
            rows.Add(Small(key + ".title", group.Title));
            for (var i = 0; i < group.Lines.Length; i++)
            {
                var (row, line) = ($"{key}.{i}", group.Lines[i]);
                List<Element> parts =
                [
                    line.Marked is { } marked ? WordSquares.Sentence(row + ".text", marked, points, width, SquareTone.Right, line.Text, speech, style)
                        : style.Sized(row + ".text", line.Text, points, 600, speechLanguage: speech).FixedSize(false, true),
                ];
                if (line.Meaning is { } meaning)
                    parts.Add(Small(row + ".meaning", meaning));
                if (line.Wrote is { } wrote)
                    parts.Add(Small(row + ".wrote", wrote, group.Verdict == SentenceVerdict.Compare ? null : AppColors.Danger));
                rows.Add(new VStack(row) { Spacing = 2, Alignment = HorizontalAlignment.Leading, Children = [.. parts] }.AccessibilityElement(AccessibilityChildBehavior.Combine));
            }
        }
        return rows;
    }
}
