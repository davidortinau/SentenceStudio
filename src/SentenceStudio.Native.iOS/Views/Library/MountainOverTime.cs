using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The mountain as it grew, in the place of the other two views and as large. The shared player says which week it
/// is at the time of a frame. What a week changes, and what grows within it, are parts of their own, so the
/// page is never drawn again while it plays.
/// </summary>
internal sealed class MountainOverTime : IDisposable
{
    private const string Prefix = "native.mountain.time";
    private const double GraphHeight = 66;

    /// <summary>The dates under the graph; all other text is 17 or more.</summary>
    private const double DateSize = 15;

    private readonly AppController _controller;
    private readonly AppPart _still, _moving, _numbers, _month, _play, _caption, _steps, _graph;
    private readonly FrameClock _clock;
    // Made anew: the language of the app can change while it runs.
    private static MountainText Say => new(AppController.Text, CultureInfo.CurrentUICulture);
    private double _width, _height, _inset;
    private bool _isWide, _isShort, _hasMonthInCorner;
    private (MountainTimeline Timeline, double Width, double Height, MountainStage Stage)? _stage;
    private (MountainStage Stage, int Week, ColorScheme Scheme, string Theme, MountainWeekParts Parts, byte[] Circles, string Layers)? _week;
    private (MountainTimeline Timeline, double Room, string Language, double Lines)? _longest;
    private (MountainTimeline Timeline, double Width, MountainGraph Graph)? _graphOf;
    private (double Width, double Height, string Hinge) _window;
    private string _said = string.Empty;
    private double _saidTimes;

    internal MountainOverTime(AppController controller)
    {
        _controller = controller;
        _still = new(Still);
        _moving = new(Moving);
        _numbers = new(Numbers);
        _month = new(Month);
        _play = new(PlayButton);
        _caption = new(Caption);
        _steps = new(StepButtons);
        _graph = new(Graph);
        _clock = new(OnFrame);
    }

    /// <summary>The player shown; null while another view is, or the words' past is not read.</summary>
    internal MountainPlayer? Player => _controller.Mountain is { IsOverTime: true, Player: { } player } ? player : null;

    /// <summary>The room the page has for the picture, which the view before had too.</summary>
    internal void SetRoom(double width, double height)
    {
        if (Math.Abs(width - _width) < 0.5 && Math.Abs(height - _height) < 0.5)
            return;
        (_width, _height) = (width, height);
        RenderWeek();
    }

    internal void Update()
    {
        RenderWeek();
        RenderButtons();
    }

    // On a phone play is among the steps.
    private void RenderButtons()
    {
        _play.Render("mountain-time");
        _steps.Render("mountain-time");
    }

    // ------------------------------------------------------------------ playing

    private void Toggle()
    {
        if (Player is not { } player)
            return;
        if (player.IsPlaying)
            player.Pause();
        else
        {
            player.Play();
            _window = Window;
            _clock.Start();
        }
        Update();
    }

    private void Step(Action<MountainPlayer> step)
    {
        if (Player is not { } player)
            return;
        step(player);
        Update();
    }

    internal void StandStill()
    {
        _clock.Stop();
        if (Player is { IsPlaying: true })
            Step(player => player.Pause());
    }

    private (double Width, double Height, string Hinge) Window =>
        (_controller.PageStyle.ViewportWidth, _controller.PageStyle.ViewportHeight, _controller.HingeStatus);

    private void OnFrame(TimeSpan now)
    {
        // Left, covered, folded, or stopped by another view.
        if (Player is not { IsPlaying: true } player || !_controller.IsOverTimeSeen(player) || _window != Window)
        {
            StandStill();
            return;
        }
        var grown = player.Grown;
        if (player.Tick(now))
        {
            if (player.Timeline.MomentAt(player.Week) is not null)
            {
                var caption = Say.Caption(player.Timeline, player.Week);
                (_said, _saidTimes) = ($"{Say.Month(player.Timeline, player.Week)}. {caption.Title}. {caption.Detail}", _saidTimes + 1);
            }
            RenderWeek();
        }
        else if (player.Grown != grown && !NativeMotion.IsReduced)
            _moving.Render("mountain-time-frame");
        if (!player.IsPlaying)
        {
            _clock.Stop();
            RenderButtons();
        }
    }

    private void RenderWeek()
    {
        if (Player is null)
            return;
        _still.Render("mountain-time-week");
        _moving.Render("mountain-time-week");
        _numbers.Render("mountain-time-week");
        _month.Render("mountain-time-week");
        _caption.Render("mountain-time-week");
        _graph.Render("mountain-time-week");
    }

    // ------------------------------------------------------------------ the picture

    internal Element Picture => new ComponentHost(Prefix + ".picture.host", _still);

    /// <summary>The counts of the week over the picture, as the other views have today's.</summary>
    internal Element NumbersOver => new ComponentHost(Prefix + ".numbers.host", _numbers);

    private (MountainWeekParts Parts, byte[] Circles, string Layers)? Week(ColorScheme scheme)
    {
        if (Player is not { } player || _width <= 0 || _height <= 0)
            return null;
        if (_stage is not { } room || !ReferenceEquals(room.Timeline, player.Timeline) || room.Width != _width || room.Height != _height)
            _stage = room = (player.Timeline, _width, _height, player.Timeline.In(_width, _height, MountainPicture.LargestSpacing));
        var theme = _controller.Appearance.Selection.ThemeId;
        if (_week is not { } made || !ReferenceEquals(made.Stage, room.Stage) || made.Week != player.Week || made.Scheme != scheme || made.Theme != theme)
        {
            var parts = room.Stage.PartsAt(player.Week, scheme == ColorScheme.Dark);
            _week = made = (room.Stage, player.Week, scheme, theme, parts, parts.Still.CanvasCircles(),
                parts.Still.CanvasLayers(MountainPicture.Colors(_controller.Appearance, scheme), Of(AppColors.Border, scheme), Of(AppColors.Text, scheme)));
        }
        return (made.Parts, made.Circles, made.Layers);
    }

    private static string Of(ColorPair color, ColorScheme scheme) => scheme == ColorScheme.Dark ? color.Dark : color.Light;

    private Element Still(AppPart part)
    {
        var week = Week(part.Scheme);
        return new CustomLayout(Prefix + ".picture")
        {
            Layout = AppOverlayLayout.Instance,
            Children =
            [
                new Canvas(Prefix + ".still") { Circles = week?.Circles ?? [], Layers = week?.Layers ?? string.Empty },
                new ComponentHost(Prefix + ".moving.host", _moving),
            ],
        }
        // The graph says the week; this is the picture of it.
        .AccessibilityElement(AccessibilityChildBehavior.Ignore)
        .AccessibilityLabel(Say.OverTime)
        .AccessibilityIdentifier(Prefix + ".picture");
    }

    private Canvas Moving(AppPart part)
    {
        var (circles, layers) = (Array.Empty<byte>(), string.Empty);
        if (Week(part.Scheme) is { } week && Player is { } player)
            (circles, layers) = week.Parts.Moving(NativeMotion.IsReduced ? 1 : player.Grown, MountainPicture.Colors(_controller.Appearance, part.Scheme),
                Of(AppColors.Text, part.Scheme));
        return new Canvas(Prefix + ".moving") { Circles = circles, Layers = layers };
    }

    private Element Numbers(AppPart part)
    {
        var (met, known, month) = Player is { } player
            ? (player.Timeline.Weeks[player.Week].Met, player.Timeline.Weeks[player.Week].Known, Say.Month(player.Timeline, player.Week, isShort: !_isWide))
            : (0, 0, string.Empty);
        return MountainComponent.Numbers(_controller.PageStyle, Say, Prefix, met, known, _hasMonthInCorner ? month : null);
    }

    // ------------------------------------------------------------------ under it

    /// <summary>The caption, the buttons and the graph. They keep their places from week to week.</summary>
    /// <param name="left">The height under the picture that is in view.</param>
    /// <param name="hasMonth">The month stands in the corner of the picture, where large text has no room.</param>
    internal Element Controls(AppStyle style, double width, double left, bool hasMonth)
    {
        _hasMonthInCorner = hasMonth;
        var scale = Math.Max(1, style.TextScale);
        _inset = width;
        // From here the player stands in one row with the caption, and the month is written out.
        _isWide = width >= 500 * scale;
        // A closed Duo: play beside the caption and the other buttons over the graph, so that all of it is in view.
        _isShort = !_isWide && scale <= 1.2 && left < 270;
        var (play, caption, steps) = (new ComponentHost(Prefix + ".play.host", _play), new ComponentHost(Prefix + ".caption.host", _caption),
            new ComponentHost(Prefix + ".steps.host", _steps));
        var graph = new ComponentHost(Prefix + ".graph.host", _graph);
        var legend = Legend(style);
        Element[] rows = _isWide ? [Row(".row", play, caption, steps), legend, graph]
            : _isShort ? [Row(".row", play, caption), Row(".legend.row", legend.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading), steps), graph]
            : _hasMonthInCorner ? [caption, legend, graph, steps]
            // Large text: a long caption goes last, where it moves nothing, and the buttons are near the picture.
            : [new ComponentHost(Prefix + ".month.host", _month), steps, legend, graph, caption];
        return new VStack(Prefix) { Spacing = _isShort ? 2 : 6, Alignment = HorizontalAlignment.Leading, Children = rows };

        static HStack Row(string id, params Element[] children) => new(Prefix + id) { Spacing = LayoutMetrics.PageGap, Children = children };
    }

    private Element Legend(AppStyle style)
    {
        var legend = Say.Legend;
        Element Name(string id, string name, bool isLine) => new HStack(Prefix + id)
        {
            Spacing = 6,
            Children =
            [
                new VStack(Prefix + id + ".mark").Frame(width: 16, height: isLine ? 3 : 12).Background((isLine ? AppColors.Text : AppColors.Primary).ToColor()),
                style.Text(Prefix + id + ".text", name, TextRole.Body1, AppTextTone.Secondary, lineLimit: 1),
            ],
        };
        return AppFlowLayout.Make(Prefix + ".legend", 16, 2, [Name(".legend.met", legend.Met, true), Name(".legend.known", legend.Known, false)]).Padding(new EdgeInsets(0, MountainGraph.Edge, 0, 0))
        // The slider says both counts.
        .AccessibilityElement(AccessibilityChildBehavior.Ignore).WithAccessibilityHidden(true);
    }

    private Element PlayButton(AppPart part) => Play();

    private ActionButton Play()
    {
        var isPlaying = Player is { IsPlaying: true };
        return new ActionButton(Prefix + ".play")
        {
            Style = "plain",
            AccessibilityText = isPlaying ? Say.Pause : Say.Play,
            Action = Toggle,
            Children = [((Element)AppStyle.Glyph(Prefix + ".play.symbol", isPlaying ? "pause.fill" : "play.fill", AppColors.OnPrimary, size: 22))
                .Frame(width: 52, height: 52).Background(AppColors.Primary.ToColor(), Shape.Circle).ContentShape(Shape.Circle)],
        };
    }

    // Beside the caption on a wide page; on a phone a row of its own, with play in its middle.
    private VStack StepButtons(AppPart part) => new(Prefix + ".steps.place") { Children = [StepRow()] };

    private Element StepRow()
    {
        var style = _controller.PageStyle;
        var speed = Player?.Speed ?? 1;
        ActionButton Button(string id, string name, Element shown, Action action) => new(Prefix + id)
        {
            Style = "plain",
            AccessibilityText = name,
            Action = action,
            Children = [shown.ContentShape(Shape.Rectangle)],
        };
        Element Moment(string id, string name, string symbol, int by) => Button(id, name,
            ((Element)AppStyle.Glyph(Prefix + id + ".symbol", symbol, AppColors.Text, size: 18)).Frame(width: LayoutMetrics.MinimumTouchHeight, height: LayoutMetrics.MinimumTouchHeight),
            () => Step(player => player.ToMoment(by)));
        var previous = Moment(".previous", Say.PreviousMoment, "backward.end", -1);
        var next = Moment(".next", Say.NextMoment, "forward.end", 1);
        var faster = Button(".speed", Say.Speed(speed), ((Element)style.Text(Prefix + ".speed.text", $"{speed}\u00d7", TextRole.Body1Strong, lineLimit: 1))
            .Padding(new EdgeInsets(0, 14, 0, 14)).Frame(minWidth: 52, minHeight: LayoutMetrics.MinimumTouchHeight)
            .Overlay(Shape.Capsule.Stroke(AppColors.Border.ToColor(), 1.5)), () => Step(player => player.ChangeSpeed()));
        if (_isWide || _isShort)
            return new HStack(Prefix + ".steps.row") { Spacing = 4, Children = [previous, next, faster] };
        if (!_hasMonthInCorner)
            return AppFlowLayout.Make(Prefix + ".steps.flow", LayoutMetrics.PageGap, LayoutMetrics.ItemGap, [previous, Play(), next, faster]);
        // The speed's own width on the other side keeps play in the middle.
        return new HStack(Prefix + ".steps")
        {
            Spacing = LayoutMetrics.PageGap,
            Children =
            [
                ((Element)new HStack(Prefix + ".steps.start")).Frame(maxWidth: double.PositiveInfinity),
                previous, Play(), next,
                ((Element)new HStack(Prefix + ".steps.end") { Children = [faster] }).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Trailing),
            ],
        };
    }

    private Element Month(AppPart part) => new VStack(Prefix + ".month.place")
    {
        Alignment = HorizontalAlignment.Leading,
        Children = Player is { } player
            ? [_controller.PageStyle.Text(Prefix + ".month", Say.Month(player.Timeline, player.Week, isShort: true), TextRole.Body1Bold, color: AppColors.PrimaryText)] : [],
    };

    private Element Caption(AppPart part)
    {
        var style = _controller.PageStyle;
        var caption = Player is { } player ? Say.Caption(player.Timeline, player.Week) : new(string.Empty, string.Empty);
        return new VStack(Prefix + ".caption")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 2,
            Announcement = _said,
            AnnouncementRequest = _saidTimes,
            Children =
            [
                style.Text(Prefix + ".caption.title", caption.Title, TextRole.Body1Bold),
                style.Text(Prefix + ".caption.detail", caption.Detail, TextRole.Body1, AppTextTone.Secondary),
            ],
        }.Frame(maxWidth: double.PositiveInfinity, minHeight: CaptionHeight(style), alignment: _isWide ? Alignment.Leading : Alignment.TopLeading);
    }

    // Room for the longest caption there is, so that the graph does not move from week to week.
    private double CaptionHeight(AppStyle style)
    {
        if (Player is not { } player || !_hasMonthInCorner)
            return 0;
        var beside = _isWide ? 52 + 44 * 2 + 52 + 8 + 2 * LayoutMetrics.PageGap : _isShort ? 52 + LayoutMetrics.PageGap : 0;
        var room = Math.Max(1, _inset - beside) / (17 * style.TextScale);
        if (_longest is not { } longest || !ReferenceEquals(longest.Timeline, player.Timeline) || longest.Room != room || longest.Language != CultureInfo.CurrentUICulture.Name)
        {
            // A Hangul syllable is about as wide as it is high, another letter half of it; a line ends at a word.
            double Lines(string text, double letter) => Math.Ceiling(text.Sum(one => one >= 0x1100 ? 0.95 : letter) * 1.06 / room);
            _longest = longest = (player.Timeline, room, CultureInfo.CurrentUICulture.Name, Enumerable.Range(0, player.Timeline.Weeks.Count).Max(week =>
            {
                var caption = Say.Caption(player.Timeline, week);
                return Lines(caption.Title, 0.55) + Lines(caption.Detail, 0.5);
            }));
        }
        return Math.Ceiling(longest.Lines * 22 * style.TextScale) + 2;
    }

    // ------------------------------------------------------------------ the graph, which is the slider

    private Element Graph(AppPart part)
    {
        var style = _controller.PageStyle;
        var root = new VStack(Prefix + ".graph") { Spacing = 2, Alignment = HorizontalAlignment.Leading };
        if (Player is not { } player || _inset <= 0)
            return Slider(root, string.Empty);
        var timeline = player.Timeline;
        if (_graphOf is not { } made || !ReferenceEquals(made.Timeline, timeline) || made.Width != _inset)
            _graphOf = made = (timeline, _inset, new(timeline, _inset, GraphHeight));
        var graph = made.Graph;
        var (circles, layers) = Draw(graph, timeline, player.Week, part.Scheme);
        return Slider(new VStack(Prefix + ".graph")
        {
            Spacing = 2,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new Canvas(Prefix + ".drawing") { Circles = circles, Layers = layers, Width = _inset, Height = GraphHeight }
                    .ContentShape(Shape.Rectangle)
                    .Gesture(at => Go(graph.WeekAt(at.X)), at => Go(graph.WeekAt(at.X)), minimumDistance: 0),
                Dates(style, graph, timeline),
            ],
        }, Say.SpokenWeek(timeline, player.Week));
    }

    private Element Slider(Element graph, string week) => graph
        .AccessibilityElement(AccessibilityChildBehavior.Ignore)
        .AccessibilityLabel(Say.OverTime)
        .AccessibilityValue(week)
        .AccessibilityAdjustableAction(direction =>
            Step(player => player.Go(player.Week + (direction == AccessibilityAdjustmentDirection.Increment ? 1 : -1))))
        .AccessibilityIdentifier(Prefix + ".slider");

    private void Go(int week)
    {
        if (Player is { } player && (player.Week != week || player.IsPlaying))
            Step(own => own.Go(week));
    }

    // As many dates as have room, each under its own week; the ends keep inside.
    private CustomLayout Dates(AppStyle style, MountainGraph graph, MountainTimeline timeline)
    {
        var size = DateSize * style.TextScale;
        var weeks = graph.Dates(size);
        var between = weeks.Count > 1 ? _inset / (weeks.Count - 1) : _inset;
        return new CustomLayout(Prefix + ".dates")
        {
            Layout = AppOverLayout.Instance,
            Children = [.. weeks.Select(week =>
            {
                var date = style.Sized($"{Prefix}.date.{week}", Say.GraphDate(timeline, week), size, color: AppColors.Secondary).LineLimit(1);
                return week == timeline.Last ? date.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Trailing)
                    : week == 0 ? date.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading)
                    : date.Frame(width: between).Offset(graph.X(week) - between / 2).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
            })],
        };
    }

    private static (byte[] Circles, string Layers) Draw(MountainGraph graph, MountainTimeline timeline, int week, ColorScheme scheme)
    {
        var points = new List<float>();
        var layers = new List<string>();
        void Add(string color, double opacity, double line, string shape, params ReadOnlySpan<(double X, double Y, double Radius)> circles)
        {
            foreach (var (x, y, radius) in circles)
                points.AddRange([(float)x, (float)y, (float)radius]);
            layers.Add(string.Create(CultureInfo.InvariantCulture, $"{circles.Length}|{color}||{opacity:0.###}|{line:0.###}{shape}"));
        }
        (double, double, double)[] Along(Func<MountainWeek, int> count, int last, bool isArea) =>
        [
            .. Enumerable.Range(0, last + 1).Select(at => (graph.X(at), graph.Y(count(timeline.Weeks[at])), 0.0)),
            .. isArea ? [(graph.X(last), graph.Ground, 0.0), (graph.X(0), graph.Ground, 0.0)] : Array.Empty<(double, double, double)>(),
        ];
        var (text, primary) = (Of(AppColors.Text, scheme), Of(AppColors.Primary, scheme));
        Add(Of(AppColors.Card, scheme), 1, 0, "|area", Along(at => at.Met, timeline.Last, true));
        Add(primary, 0.28, 0, "|area", Along(at => at.Met, week, true));
        Add(primary, 1, 0, "|area", Along(at => at.Known, week, true));
        Add(text, 1, 2.5, "|line", Along(at => at.Met, week, false));
        foreach (var moment in timeline.Moments)
        {
            var (x, y) = (graph.X(moment.Week), graph.Y(timeline.Weeks[moment.Week].Met));
            Add(Of(AppColors.Page, scheme), 1, 0, string.Empty, (x, y, 4.75));
            Add(moment.Week <= week ? text : Of(AppColors.Tertiary, scheme), 1, 0, string.Empty, (x, y, 3.25));
        }
        var (now, height) = (graph.X(week), graph.Y(timeline.Weeks[week].Met));
        Add(text, 1, 2, "|line", (now, 2, 0), (now, GraphHeight, 0));
        Add(text, 1, 0, string.Empty, (now, height, 9.25));
        Add(primary, 1, 0, string.Empty, (now, height, 6.75));
        return (MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(points)).ToArray(), string.Join('\n', layers));
    }

    public void Dispose() => _clock.Dispose();
}
