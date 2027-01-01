using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.iOS.Views.Library;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Dashboard;

/// <summary>
/// Today's words as a small mountain: under the cards where they stand in a column beside the activities, beside the
/// header's text where they are stacked, and only in the room those leave, so nothing moves for it. What was
/// practiced gets its mark and what became known fills in, one after another, once. A tap opens the Library's with these words lit.
/// </summary>
internal sealed class StudyMountainComponent : IDisposable
{
    private const string Prefix = "native.study.mountain";

    /// <summary>The line "152 of 808" under it.</summary>
    private const double PartHeight = 26;

    private readonly AppController _controller;
    private readonly AppPart _under, _beside, _moving;
    private readonly FrameClock _clock;
    // Made anew: the language of the app can change while it runs.
    private static MountainText Say => new(AppController.Text, CultureInfo.CurrentUICulture);
    private readonly Dictionary<string, (double Width, double Height)> _sizes = [];
    private bool _isColumn, _hasActivities;
    private double _pageInset;
    private (TodaysMountain Today, bool Moves, ColorScheme Scheme, string Theme, byte[] Circles, string Layers)? _drawn;
    private TodaysMountain? _shown;
    private IReadOnlyList<MountainStep> _steps = [];
    private string _stepsOf = string.Empty;
    private TimeSpan _elapsed;
    private TimeSpan? _frame;
    private CoreGraphics.CGRect _at;

    internal StudyMountainComponent(AppController controller)
    {
        _controller = controller;
        _under = new(Under);
        _beside = new(Beside);
        _moving = new(Moving);
        _clock = new(OnFrame);
    }

    // ------------------------------------------------------------------ its place on the page

    /// <summary>How the page is laid out this time; <paramref name="isColumn"/>: the cards stand in a column, with the mountain under them.</summary>
    internal void Arrange(bool isColumn, bool hasActivities, double pageInset) =>
        (_isColumn, _hasActivities, _pageInset) = (isColumn, hasActivities, pageInset);

    /// <summary>A part of the page whose size decides the room. Only the mountain is drawn again for it.</summary>
    internal Element Measured(Element element, string part) => element.OnGeometryChange(size =>
    {
        if (_sizes.TryGetValue(part, out var last) && Math.Abs(last.Width - size.Width) < 0.5 && Math.Abs(last.Height - size.Height) < 0.5)
            return;
        _sizes[part] = (size.Width, size.Height);
        RenderPlace("study-mountain-room");
    });

    internal Element UnderCards => new ComponentHost(Prefix + ".under.host", _under);
    internal Element BesideText => new ComponentHost(Prefix + ".beside.host", _beside);

    internal void Update()
    {
        RenderPlace("study-mountain");
        Follow();
    }

    private void RenderPlace(string reason) => (_isColumn ? _under : _beside).Render(reason);

    private double HeightOf(string part) => _sizes.TryGetValue(part, out var size) ? size.Height : 0;

    private VStack Under(AppPart part)
    {
        var root = new VStack(Prefix + ".under") { Spacing = 0 };
        var (page, header) = (HeightOf("page"), HeightOf("header"));
        if (!_sizes.TryGetValue("cards", out var cards) || page <= 0 || header <= 0)
            return root;
        // From the top of the page as it stands unscrolled; no lower than the activities, or than the largest mountain it goes.
        var used = _pageInset + header + LayoutMetrics.PageGap + cards.Height;
        var largest = used + NativeAdaptiveLayout.StudyMountainGap + cards.Width * 0.866;
        var end = Math.Floor(Math.Min(page - _pageInset,
            _hasActivities ? Math.Max(_pageInset + header + LayoutMetrics.PageGap + HeightOf("activities"), largest) : double.PositiveInfinity));
        return NativeAdaptiveLayout.StudyMountainUnderCards(cards.Width, end, used) is { } room
            && Mountain(part, room.Width, room.Height, null, room.Width) is { } mountain
                ? new VStack(Prefix + ".under") { Spacing = 0, Children = [mountain.Padding(new EdgeInsets(Math.Max(0, end - used - room.Height), 0, 0, 0))] } : root;
    }

    private VStack Beside(AppPart part)
    {
        var root = new VStack(Prefix + ".beside") { Spacing = 0, Alignment = HorizontalAlignment.Leading };
        if (!_sizes.TryGetValue("text", out var text) || !_sizes.TryGetValue("language", out var language))
            return root;
        var lines = new List<StudyMountainRoom.Line> { new(language.Width, 0, language.Height) };
        var top = language.Height + 2;
        void Add(double width, double height)
        {
            lines.Add(new(width, top, top + height));
            top += height + 2;
        }
        if (_controller.Dashboard.VocabSummary is not null)
        {
            var (met, known) = (_sizes.GetValueOrDefault("met"), _sizes.GetValueOrDefault("known"));
            if (met.Width + 16 + known.Width <= text.Width)
                Add(met.Width + 16 + known.Width, Math.Max(met.Height, known.Height));
            else
            {
                Add(met.Width, met.Height);
                Add(known.Width, known.Height);
            }
            if (_controller.Dashboard.VocabSummary is { } summary && StudySummaryText.From(summary, AppController.Text).Accuracy is not null
                && _sizes.TryGetValue("accuracy", out var accuracy))
                Add(accuracy.Width, accuracy.Height);
        }
        return StudyMountainRoom.BesideHeader(text.Width, text.Height, _controller.PageStyle.TextScale, lines) is { } room
            && Mountain(part, room.Width, room.Height, room, text.Width - lines[^1].Right - NativeAdaptiveLayout.StudyMountainGap) is { } mountain
                ? new VStack(Prefix + ".beside")
                {
                    Spacing = 0,
                    Alignment = HorizontalAlignment.Leading,
                    Children = [mountain.Padding(new EdgeInsets(room.Top, 0, 0, 0)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Trailing)],
                } : root;
    }

    // ------------------------------------------------------------------ the mountain

    /// <param name="under">How wide a line under the mountain can be; longer than the mountain it goes to the left.</param>
    private Element? Mountain(AppPart part, double width, double height, StudyMountainRoom.Beside? beside, double under)
    {
        _shown = null;
        if (_controller.StudyMountain is not { } study || study.In(width, height) is not { } today)
            return null;
        var style = _controller.PageStyle;
        var scale = Math.Max(1, style.TextScale);
        var isLow = beside is { IsLow: true };
        if (today.IsPart && !isLow)
        {
            height -= PartHeight * scale;
            if (study.In(width, height) is not { } smaller)
                return null;
            today = smaller;
        }
        // A low one has the line beside it. Where there is no room only a screen reader hears it.
        var said = Say.Part(today);
        if (said is not null && said.Sum(letter => letter >= 0x1100 ? 1 : 0.6) * 17 * scale > (isLow ? beside!.Free - width - 8 : under))
            said = null;
        var shown = new List<Element> { Picture(part, today, width, height) };
        if (said is not null)
            shown.Insert(isLow ? 0 : 1, style.Text(Prefix + ".part", said, TextRole.Body1, lineLimit: 1));
        return new ActionButton(Prefix)
        {
            Style = "plain",
            AccessibilityText = Say.SpokenToday(today),
            Action = _controller.OpenTodayOnMountain,
            Children = [(isLow ? (Element)new HStack(Prefix + ".shown") { Alignment = VerticalAlignment.Bottom, Spacing = 8, Children = [.. shown] }
                : new VStack(Prefix + ".shown") { Spacing = 0, Alignment = beside is null ? HorizontalAlignment.Center : HorizontalAlignment.Trailing, Children = [.. shown] }).ContentShape(Shape.Rectangle)],
        };
    }

    private Element Picture(AppPart part, TodaysMountain today, double width, double height)
    {
        var scheme = part.Scheme;
        var dark = scheme == ColorScheme.Dark;
        _shown = today;
        _steps = today.Steps(dark);
        var of = string.Join(',', _steps.Select(step => $"{today.Mountain.Words[step.Word].Id}{(step.IsKnown ? '+' : '.')}"));
        if (of != _stepsOf)
            (_stepsOf, _elapsed, _frame) = (of, TimeSpan.Zero, null);
        var moves = _steps.Count > 0 && !NativeMotion.IsReduced;
        var theme = _controller.Appearance.Selection.ThemeId;
        if (_drawn is not { } made || !ReferenceEquals(made.Today, today) || made.Moves != moves || made.Scheme != scheme || made.Theme != theme)
        {
            var drawing = MountainDrawing.For(moves ? today.At(0, 0) : today.Mountain, today.Layout, dark);
            _drawn = made = (today, moves, scheme, theme, drawing.CanvasCircles(),
                drawing.CanvasLayers(MountainPicture.Colors(_controller.Appearance, scheme), dark ? AppColors.Page.Dark : AppColors.Page.Light));
        }
        return new CustomLayout(Prefix + ".picture")
        {
            Layout = AppOverlayLayout.Instance,
            Children = moves ? [new Canvas(Prefix + ".dots") { Circles = made.Circles, Layers = made.Layers }, new ComponentHost(Prefix + ".moving.host", _moving)]
                : [new Canvas(Prefix + ".dots") { Circles = made.Circles, Layers = made.Layers }],
        }.Frame(width: width, height: height);
    }

    // ------------------------------------------------------------------ what comes in

    private Canvas Moving(AppPart part)
    {
        var scheme = part.Scheme;
        var pace = new MountainFillPace(_steps.Count);
        var color = MountainPicture.Colors(_controller.Appearance, scheme);
        var (circles, layers) = (new List<float>(), new List<string>());
        for (var at = 0; at < pace.Begun(_elapsed) && at < _steps.Count; at++)
        {
            var step = _steps[at];
            var size = pace.Size(at, _elapsed);
            circles.AddRange([(float)step.X, (float)step.Y, (float)(step.Radius * size)]);
            layers.Add(string.Create(CultureInfo.InvariantCulture, $"1|{color(step.Source)}||1|{step.Line:0.###}"));
        }
        return new Canvas(Prefix + ".moving")
        {
            Circles = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(circles)).ToArray(),
            Layers = string.Join('\n', layers),
        }.OnGeometryChange(CoordinateSpace.Global, frame => _at = frame);
    }

    // Starts when there is something to show and the page is looked at; stands still otherwise.
    private void Follow()
    {
        if (_shown is not null && _steps.Count > 0 && _controller.IsStudySeen)
            _clock.Start();
    }

    private void OnFrame(TimeSpan now)
    {
        if (_shown is not { } today || _steps.Count == 0 || !_controller.IsStudySeen)
        {
            _clock.Stop();
            _frame = null;
            return;
        }
        var reduced = NativeMotion.IsReduced;
        // Scrolled away it waits.
        if (!reduced && (_at.Height <= 0 || _at.GetMaxY() < _at.Height / 2 || _at.GetMinY() > _controller.PageStyle.ViewportHeight - _at.Height / 2))
        {
            _frame = null;
            return;
        }
        if (_frame is { } before && now > before)
            _elapsed += now - before;
        _frame = now;
        if (!reduced && _elapsed < new MountainFillPace(_steps.Count).Duration)
        {
            _moving.Render("study-mountain-frame");
            return;
        }
        _clock.Stop();
        _frame = null;
        _controller.StudyMountain?.KeepFilled(today);
    }

    public void Dispose() => _clock.Dispose();
}
