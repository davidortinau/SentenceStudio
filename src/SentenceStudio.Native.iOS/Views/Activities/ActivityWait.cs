using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>What the page an activity waits for asks with, so the waiting one has the same shape.</summary>
internal enum ActivityAsks { Sentence, Words, Word }

/// <summary>
/// While what an activity needs is read or written: the page it will be on, with bars where its text will
/// stand. It says what is being done, and after a while that it goes on. It runs while it is drawn: the
/// first drawing starts it and the first beat without one ends it.
/// </summary>
internal sealed class ActivityWait(Action publish)
{
    private const double SlowAfterSeconds = 8;
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(900);
    // What is there sooner than this was not waited for, so nothing flashes up.
    private static readonly TimeSpan Unnoticed = TimeSpan.FromMilliseconds(350);

    private bool _running;
    private bool _drawn;
    private bool _noticed;
    private bool _slow;
    private bool _lit;

    private bool IsLit => _lit && !NativeMotion.IsReduced;

    /// <summary>What is being done, with the spinner, and under it room for the line that it takes longer.</summary>
    internal Element Said(string id, string said, AppStyle style, bool large = false, ColorPair? ink = null, string? spoken = null)
    {
        Draws();
        return new VStack(id + ".said")
        {
            Spacing = 4,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new HStack(id + ".now")
                {
                    Spacing = 10,
                    Children =
                    [
                        new Progress(id) { Title = string.Empty, AccessibilityText = spoken ?? said, TintLight = ink?.Light ?? string.Empty, TintDark = ink?.Dark ?? string.Empty },
                        style.Sized(id + ".text", said, (large ? 22 : 19) * style.TextScale, 600, ink).FixedSize(false, true),
                    ],
                },
                style.Sized(id + ".slow", _slow ? AppController.Text("Sentence_MakingSlow") : " ", ActivityScreen.LabelSize * style.TextScale, color: ink ?? AppColors.Secondary).FixedSize(false, true),
            ],
        }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading).Opacity(_noticed ? 1 : 0);
    }

    /// <summary>Where a line of text will stand: <paramref name="share"/> of the width there is.</summary>
    internal Element Bar(string id, double share, double height, double width, ColorPair? ink = null) =>
        Shaped(id, width * share, height, 6, 0.35, 0.9, ink);

    /// <summary>Where a picture, a card or a button will stand: larger, so quieter.</summary>
    internal Element Block(string id, double width, double height, double radius = 16) => Shaped(id, width, height, radius, 0.25, 0.5, null);

    /// <summary>Things of one size beside each other, over the whole width.</summary>
    internal Element Row(string id, int count, double height, double width, double radius = 10, double gap = 12) => new HStack(id)
    {
        Spacing = gap,
        Children = [.. Enumerable.Range(0, count).Select(index => Block($"{id}.{index}", Math.Max(1, (width - gap * (count - 1)) / count), height, radius))],
    };

    /// <summary>The width of a page's column: the window's without the gutters, or the widest it gets.</summary>
    internal static double PageWidth(AppStyle style, double maxWidth = double.PositiveInfinity) =>
        Math.Max(1, Math.Min(style.ViewportWidth, maxWidth) - 2 * LayoutMetrics.PageGutter(style.ViewportWidth));

    /// <summary>Lines of a text, no two beside each other as long.</summary>
    internal IEnumerable<Element> Lines(string id, int count, double height, double width) =>
        Enumerable.Range(0, count).Select(index => Bar($"{id}.{index}", index == count - 1 ? 0.45 : index % 3 == 0 ? 0.96 : index % 3 == 1 ? 0.88 : 0.93, height, width));

    private Element Shaped(string id, double width, double height, double radius, double dim, double bright, ColorPair? ink)
    {
        Draws();
        return new VStack(id) { Children = [] }.Frame(width: Math.Max(1, width), height: Math.Max(1, height))
            .Background(Shape.RoundedRectangle(radius).Fill((ink ?? AppColors.Border).ToColor())).Opacity(IsLit ? bright : dim)
            .Animation(Microsoft.SwiftUI.Elements.Animation.EaseInOut(Beat.TotalSeconds), IsLit);
    }

    private void Draws()
    {
        _drawn = true;
        if (_running)
            return;
        _running = true;
        (_noticed, _slow, _lit) = (false, false, false);
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        var since = DateTimeOffset.UtcNow;
        await Task.Delay(Unnoticed);
        while (_drawn)
        {
            _drawn = false;
            _noticed = true;
            _slow = (DateTimeOffset.UtcNow - since).TotalSeconds > SlowAfterSeconds;
            _lit = !_lit;
            publish();
            await Task.Delay(Beat);
        }
        _running = false;
    }
}

internal sealed partial class ActivityScreen
{
    private readonly ActivityWait _wait = new(host.Publish);

    /// <summary>The wait for a question: where it will be asked, and where it will be answered.</summary>
    /// <param name="marks">How many are made, when that is known.</param>
    /// <param name="choices">It is answered by choosing; otherwise on a line.</param>
    internal Element Waiting(string id, string said, AppStyle style, ActivityAsks asks = ActivityAsks.Sentence, int marks = 0, bool choices = false)
    {
        var two = TwoPanes(style);
        var (asked, answer) = (SubjectWidth(style), AnswerWidth(style));
        Steady = choices;
        Question = 0;
        Element progress = marks > 0 ? RoundParts.Progress(id + ".marks", [.. Enumerable.Repeat(VocabQuizMark.Ahead, marks)], string.Empty, true, style)
            : _wait.Bar(id + ".marks", 1, 6, asked);
        var points = (two ? 32 : 28) * style.TextScale;
        List<Element> about = asks switch
        {
            ActivityAsks.Word => [_wait.Bar(id + ".word", 0.5, (two ? 64 : 48) * style.TextScale, asked)],
            ActivityAsks.Words => [_wait.Row(id + ".words", 3, 44, asked, 22), _wait.Row(id + ".words.more", 2, 44, asked * 0.66, 22)],
            _ => [_wait.Bar(id + ".sentence.0", 0.92, points, asked), _wait.Bar(id + ".sentence.1", 0.6, points, asked), _wait.Bar(id + ".meaning", 0.74, LabelSize * style.TextScale, asked)],
        };
        List<Element> answers = choices ? [.. Enumerable.Range(0, 4).Select(index => _wait.Block($"{id}.choice.{index}", answer, two ? 64 : 52, 8))]
            :
            [
                _wait.Bar(id + ".line", 0.45, 40, answer),
                new VStack(id + ".rule") { Children = [] }.Frame(maxWidth: double.PositiveInfinity, minHeight: 2, maxHeight: 2).Background(AppColors.Border.ToColor()),
            ];
        return Practice([progress, _wait.Said(id, said, style, two)], about, answers, [], [KeptButton(id, style)], style);
    }

    /// <summary>The wait for a page that starts with a message on the theme's colour: <paramref name="message"/> when it is known, or else bars for it.</summary>
    internal Element WaitingChapter(string id, string label, string said, string? message, AppStyle style)
    {
        var two = TwoPanes(style);
        var width = two ? SubjectWidth(style) : Math.Min(style.ViewportWidth, OneColumnMaxWidth) - 2 * PaneInset;
        List<Element> block = message is null
            ? [_wait.Bar(id + ".message.0", 0.9, 40, width, Ink), _wait.Bar(id + ".message.1", 0.55, 40, width, Ink), _wait.Said(id, said, style, ink: Ink)]
            : [Message(id + ".message", message, two, style), _wait.Said(id, string.Empty, style, ink: Ink, spoken: said)];
        var beside = two ? AnswerWidth(style) : width;
        return Chapter(new(label, block, []), [],
            [_wait.Bar(id + ".after.label", 0.25, LabelSize, beside), _wait.Bar(id + ".after.title", 0.6, 28, beside), _wait.Bar(id + ".after.body", 0.8, LabelSize, beside)], [], [], style);
    }

    /// <summary>The wait for one picture with all the room.</summary>
    internal Element WaitingPicture(string id, string said, AppStyle style) =>
        Whole([_wait.Said(id, said, style, TwoPanes(style))], (width, height) => _wait.Block(id + ".picture", width, Math.Max(80, height - 80), 12), [KeptButton(id, style)], style);

    // The place of the button under it, so nothing moves when that comes.
    private static Element KeptButton(string id, AppStyle style) =>
        Kept(style.Button(id + ".check", AppController.Text("DailyReview_Check"), static () => { }, fullWidth: true));
}
