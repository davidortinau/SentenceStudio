using AndroidX.Compose;
using AndroidX.Compose.Animation.Core;
using AndroidX.Compose.Runtime;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// While what an activity needs is read or written (iOS ActivityWait): the page it will be on, with bars where its
/// text will stand. It says what is being done, and after a while that it goes on. It runs while it is composed.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>What the page that is waited for asks with.</summary>
    private enum ActivityAsks { Sentence, Words, Word }

    private const int WaitBeatMs = 900;

    private readonly AndroidWaits _waits = new();

    private static TimeSpan WaitClock => TimeSpan.FromMilliseconds(Environment.TickCount64);

    // ---- Parts --------------------------------------------------------------------------------

    /// <summary>What is being done, with the spinner, and under it the line that it takes longer. Both have their room from the start.</summary>
    /// <param name="spoken">For TalkBack, where <paramref name="said"/> is empty because the page says it itself.</param>
    private ComposableNode WaitSaid(string id, string said, AndroidVisualPalette palette, bool large = false, Color? ink = null, string? spoken = null) => new Composed(composer =>
    {
        var since = composer.Remember(() => _waits.Since(id, WaitClock), id);
        var stage = composer.Remember(() => new MutableState<int>((int)AndroidWaits.Stage(WaitClock - since)), id);
        composer.Effect(AndroidEffectKey.Of(id + ".wait"), async cancellationToken =>
        {
            _waits.Shows(id);
            try
            {
                foreach (var next in new[] { AndroidWaits.UnnoticedFor, AndroidWaits.SlowAfter })
                {
                    if (next - (WaitClock - since) is { Ticks: > 0 } left)
                        await Task.Delay(left, cancellationToken);
                    stage.Value = (int)AndroidWaits.Stage(next);
                }
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                _waits.Leaves(id, WaitClock);
            }
        });
        var spinner = new CircularProgressIndicator { Modifier = Modifier.Size(24) };
        if (ink is { } colour)
            spinner.Color = colour;
        var text = ActivitySized(id + ".text", said, large ? 22 : 19, ink ?? palette.Text, FontWeight.SemiBold);
        text.Modifier = Modifier.Weight(1f).TestTag(id + ".text");
        var slow = ActivitySized(id + ".slow", Localize("Sentence_MakingSlow"), ActivityLabelSize, ink ?? palette.SecondaryText);
        return new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().Alpha(stage.Value == (int)WaitStage.Unnoticed ? 0f : 1f),
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(id).ClearAndSetSemantics(spoken ?? said),
                spinner,
                text,
            },
            stage.Value == (int)WaitStage.Slow ? slow : KeptPlace(slow),
        };
    });

    /// <summary>Where a line of text will stand: <paramref name="share"/> of the width there is.</summary>
    private ComposableNode WaitBar(string id, float share, double height, AndroidVisualPalette palette, Color? ink = null) =>
        WaitShape(id, Modifier.FillMaxWidth(share).Height((float)height), 6, 0.35f, 0.9f, ink ?? palette.Border);

    /// <summary>Where a picture, a card or a button will stand: larger, so quieter.</summary>
    private ComposableNode WaitBlock(string id, Modifier place, AndroidVisualPalette palette, int corner = AndroidVisualTheme.CardRadius) =>
        WaitShape(id, place, corner, 0.25f, 0.5f, palette.Border);

    private ComposableNode WaitBlock(string id, int height, AndroidVisualPalette palette, int corner = AndroidVisualTheme.CardRadius) =>
        WaitBlock(id, Modifier.FillMaxWidth().Height(height), palette, corner);

    private ComposableNode WaitButton(string id, AndroidVisualPalette palette) =>
        WaitBlock(id, AndroidVisualTheme.ControlHeight, palette, WaitButtonCorner(palette));

    private static int WaitButtonCorner(AndroidVisualPalette palette) =>
        palette.HasCapsules ? AndroidVisualTheme.ControlHeight / 2 : AndroidVisualTheme.ControlRadius;

    /// <summary>Things of one size beside each other.</summary>
    private ComposableNode WaitRow(string id, int count, int height, AndroidVisualPalette palette, int corner, int gap = 12, float share = 1f)
    {
        var row = new Row(Arrangement.SpacedBy(gap)) { Modifier.FillMaxWidth(share) };
        for (var at = 0; at < count; at++)
            row.Add(new Box { Modifier.Weight(1f), WaitBlock($"{id}.{at}", height, palette, corner) });
        return row;
    }

    /// <summary>Lines of a text, no two beside each other as long.</summary>
    private IEnumerable<ComposableNode> WaitLines(string id, int count, double height, AndroidVisualPalette palette) =>
        Enumerable.Range(0, count).Select(at => WaitBar($"{id}.{at}", at == count - 1 ? 0.45f : (at % 3) switch { 0 => 0.96f, 1 => 0.88f, _ => 0.93f }, height, palette));

    /// <summary>It grows lighter and darker, which is drawn and not composed; with animations removed it stays still.</summary>
    private ComposableNode WaitShape(string id, Modifier place, int corner, float dim, float bright, Color ink) => new Composed(composer =>
    {
        var round = new CornerRadius(corner * WindowDensity);
        IState<float>? lit = null;
        if (global::Android.Animation.ValueAnimator.AreAnimatorsEnabled())
            lit = composer.RememberInfiniteTransition(id).AnimateFloat(composer, dim, bright,
                composer.Remember(() => AnimationSpecs.InfiniteRepeatable(AnimationSpecs.Tween(WaitBeatMs), RepeatMode.Reverse)), id);
        return new Box { place.TestTag(id).DrawBehind(scope => scope.DrawRoundRect(ink, round, alpha: lit?.Value ?? dim)) };
    });

    // ---- Pages of the shared screen -----------------------------------------------------------

    /// <summary>The wait for a question: where it will be asked, and where it will be answered.</summary>
    /// <param name="marks">How many are made, when that is known.</param>
    /// <param name="choices">It is answered by choosing; otherwise on a line.</param>
    private ActivityPage ActivityWaiting(string id, string said, bool two, AndroidVisualPalette palette,
        ActivityAsks asks = ActivityAsks.Sentence, int marks = 0, bool choices = false)
    {
        List<ComposableNode> top =
        [
            marks > 0 ? RoundProgress(id + ".marks", [.. Enumerable.Repeat(VocabQuizMark.Ahead, marks)], string.Empty, bare: true, palette) : WaitBar(id + ".marks", 1, 7, palette),
            WaitSaid(id, said, palette, large: two),
        ];
        var points = ActivityDp(two ? 32 : 28);
        List<ComposableNode> asked = asks switch
        {
            ActivityAsks.Word => [WaitBar(id + ".word", 0.5f, ActivityDp(two ? 64 : 48), palette)],
            ActivityAsks.Words => [WaitRow(id + ".words", 3, AndroidVisualTheme.ControlHeight, palette, 8), WaitRow(id + ".words.more", 2, AndroidVisualTheme.ControlHeight, palette, 8, share: 0.66f)],
            _ => [WaitBar(id + ".sentence.0", 0.92f, points, palette), WaitBar(id + ".sentence.1", 0.6f, points, palette), WaitBar(id + ".meaning", 0.74f, ActivityDp(ActivityLabelSize), palette)],
        };
        List<ComposableNode> Answer(ActivityRoom room) => choices
            ? ChoiceList(id + ".choices", [.. Enumerable.Range(0, 4).Select(at => WaitBlock($"{id}.choice.{at}", (int)ChoiceHeight(room, 4, two), palette, 8))])
            : [WaitBar(id + ".line", 0.45f, 40, palette), new Box { Modifier.FillMaxWidth().Height(2).Background(palette.Border) }];
        List<ComposableNode> check = [KeptButton(id)];
        if (two)
            return new(_ => new(top, asked, []), room => new([], Answer(room), []), check, Steady: choices);
        return new(room => choices ? new([.. top, .. asked], [], Answer(room)) : new([.. top, .. asked], Answer(room), []), null, check);
    }

    /// <summary>The wait for a page that starts with a message on the theme's colour: <paramref name="message"/> when it is known, or else bars for it.</summary>
    /// <param name="beside">What will stand beside or under the message.</param>
    private ActivityPage ActivityWaitingChapter(string id, List<ComposableNode> label, string said, string? message, ActivityGroups beside, bool two, AndroidVisualPalette palette)
    {
        var ink = palette.OnPrimary;
        List<ComposableNode> block = message is null
            ? [WaitBar(id + ".message.0", 0.9f, ActivityDp(two ? 46 : 34), palette, ink), WaitBar(id + ".message.1", 0.55f, ActivityDp(two ? 46 : 34), palette, ink), WaitSaid(id, said, palette, ink: ink)]
            : [ActivityMessage(id + ".message", message, two, palette), WaitSaid(id, string.Empty, palette, ink: ink, spoken: said)];
        return new(_ => new(label, block, [KeptPlace(ActivityChapterButton(id + ".start", Localize("Common_Loading"), () => { }, palette))]), _ => beside, [], Chapter: true);
    }

    /// <summary>The place of the button under it, so nothing moves when that comes.</summary>
    private ComposableNode KeptButton(string id) => KeptPlace(Action(Localize("DailyReview_Check"), id + ".check", () => { }, false));
}
