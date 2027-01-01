using System.Collections.Immutable;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;
using ComposeButton = AndroidX.Compose.Button;

namespace SentenceStudio.Native.Android;

/// <summary>What the activities that ask a round of questions share (iOS RoundParts): a mark for each, the choices, and going on to the next.</summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>One mark for each question, and which one this is. The marks differ in shape as well as colour.</summary>
    /// <param name="bare">Short of room: the marks alone, without the line in words.</param>
    private ComposableNode RoundProgress(string id, ImmutableArray<VocabQuizMark> of, string line, bool bare, AndroidVisualPalette palette)
    {
        var marks = new Row(Arrangement.SpacedBy(4)) { Modifier.FillMaxWidth() };
        foreach (var mark in of.IsDefault ? [] : of)
        {
            var bar = Modifier.Weight(1f).Height(7);
            marks.Add(new Box
            {
                mark switch
                {
                    VocabQuizMark.Right => bar.Background(palette.Primary, Shape.RoundedCorners(3)),
                    VocabQuizMark.Wrong => bar.Border(2, palette.Wrong, 3),
                    VocabQuizMark.Current => bar.Background(palette.Text, Shape.RoundedCorners(3)),
                    _ => bar.Background(palette.Border, Shape.RoundedCorners(3)),
                },
            });
        }
        var column = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().TestTag(id).ClearAndSetSemantics(semantics => semantics.ContentDescription(line)),
            marks,
        };
        if (!bare)
            column.Add(ActivitySmall(id + ".line", line, palette));
        return column;
    }

    /// <summary>What a question or the page is called: large, and a heading to TalkBack.</summary>
    private Text ActivityTitle(string tag, string value, double sp, Color color)
    {
        var title = ActivitySized(tag, WholeWords(value), sp, color, FontWeight.SemiBold);
        title.Modifier = Modifier.TestTag(tag).ClearAndSetSemantics(semantics => semantics.Heading().ContentDescription(value));
        return title;
    }

    /// <summary>
    /// What a question with choices asks, and then what became of the answer: in one size, with room for two
    /// lines of either, so what is under it stays where it is. In one column a longer one ends in dots; it is
    /// said whole, and what it leaves out stands on the right choice.
    /// </summary>
    private ComposableNode SteadyTitle(string tag, string value, bool two, Color color)
    {
        var size = ActivityDp(two ? 26 : 21);
        var title = ActivityTitle(tag, value, two ? 26 : 21, color);
        if (!two)
        {
            title.MaxLines = 2;
            title.Overflow = TextOverflow.Ellipsis;
        }
        // Two lines and a little: a line with a Korean word in it comes from another font and is taller.
        return new Box { Modifier.FillMaxWidth().HeightIn(min: (float)(size * 2.75)), title };
    }

    /// <summary>
    /// What is said of an answer, between the question and the choices in one column. Its caption and a line
    /// have their place before it comes, so the choices stay where they are when large text fills the page.
    /// </summary>
    private ComposableNode SteadyExplained(List<ComposableNode> said)
    {
        var group = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().Padding(top: 8, bottom: 8).HeightIn(min: (float)(ActivityDp(ActivityLabelSize) * 1.25 + 12 + ActivityDp(20) * 2)),
        };
        foreach (var line in said)
            group.Add(line);
        return group;
    }

    /// <summary>What a chapter is called, small at its top.</summary>
    private List<ComposableNode> ActivityChapterLabel(string tag, string label, AndroidVisualPalette palette) =>
        [ActivitySized(tag, label, ActivityLabelSize, palette.OnPrimary, FontWeight.SemiBold)];

    /// <summary>One group from the top, as for a message, with its buttons.</summary>
    private static ActivityPage ActivityPlain(List<ComposableNode> items, List<ComposableNode> buttons) => new(_ => new(items, [], []), null, buttons);

    /// <summary>What a missed typed answer asks for; stronger when what was typed again is not it either.</summary>
    private Text TypeToGoOn(string id, bool wrongAgain, AndroidVisualPalette palette) =>
        ActivitySized(id, DailyReviewWords["VocabQuiz_TypeToGoOn"], ActivityLabelSize, wrongAgain ? palette.Wrong : palette.SecondaryText,
            wrongAgain ? FontWeight.SemiBold : null);

    /// <summary>The height of a choice, before and after it is answered. Beside the question the choices share the height there is.</summary>
    private static double ChoiceHeight(ActivityRoom room, int count, bool two) =>
        two ? Math.Clamp((room.Height - 32) / Math.Max(1, count) - 12, AndroidVisualTheme.ControlHeight, 120) : 56;

    private static List<ComposableNode> ChoiceList(string id, IReadOnlyCollection<ComposableNode> rows)
    {
        if (rows.Count == 0)
            return [];
        var list = new Column(Arrangement.SpacedBy(4)) { Modifier.FillMaxWidth().TestTag(id) };
        foreach (var row in rows)
            list.Add(row);
        return [list];
    }

    /// <summary>Next, filling while it counts down to going on by itself. Without motion it stays still; the time is the same.</summary>
    /// <param name="since">When the wait began; null when it waits for the learner.</param>
    private static ComposableNode FillingNext(string id, string title, DateTimeOffset? since, int durationMs, Action next, bool enabled, float density,
        AndroidVisualPalette palette)
    {
        if (since is not { } started || durationMs <= 0 || !global::Android.Animation.ValueAnimator.AreAnimatorsEnabled())
            return Action(title, id, next, enabled);
        float Done() => (float)Math.Clamp((DateTimeOffset.UtcNow - started).TotalMilliseconds / durationMs, 0, 1);
        return new Composed(composer =>
        {
            var wait = AndroidEffectKey.Of(id, started.UtcTicks);
            var done = composer.Remember(() => new MutableState<float>(Done()), wait);
            composer.Effect(wait, async cancellationToken =>
            {
                while (done.Value < 1)
                {
                    await Task.Delay(33, cancellationToken);
                    done.Value = Done();
                }
            });
            var filled = done.Value;
            var button = new ComposeButton(next, enabled: enabled)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: AndroidVisualTheme.ControlHeight)
                    .DrawBehind(scope =>
                    {
                        var corner = new CornerRadius(palette.HasCapsules ? scope.Size.Height / 2 : AndroidVisualTheme.ControlRadius * density);
                        scope.DrawRoundRect(palette.Primary.WithOpacity(0.8f), corner);
                        scope.ClipRect(new Rect(0, 0, scope.Size.Width * filled, scope.Size.Height), part => part.DrawRoundRect(palette.Primary, corner));
                    })
                    .TestTag(id).Semantics(semantics => semantics.ContentDescription(title)),
                Shape = ButtonShape,
                Colors = composer.ButtonColors(containerColor: Color.Transparent, contentColor: palette.OnPrimary,
                    disabledContainerColor: Color.Transparent, disabledContentColor: palette.OnPrimary),
            };
            button.Add(ButtonName(title));
            return button;
        });
    }
}
