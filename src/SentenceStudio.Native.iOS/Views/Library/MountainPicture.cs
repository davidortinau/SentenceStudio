using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Views.Library;

/// <summary>
/// The dots. What a finger changes, the ring around the picked word and the lens, is a picture of its own over the
/// mountain, so a drag never draws thousands of dots again. A tap picks; the drag is the page's.
/// </summary>
internal sealed class MountainPicture(AppController controller) : Component
{
    private const string Prefix = "native.mountain.picture";
    internal const double LargestSpacing = 46;

    private double _width, _height;
    private CoreGraphics.CGRect _frame;
    private (int Words, double Width, double Height, MountainLayout Layout)? _layout;
    private (Mountain Mountain, MountainLayout Layout, MountainLight Light, ColorScheme Scheme, string Theme, byte[] Circles, string Layers)? _drawn;
    private MountainLens? _lens;

    protected override Element Body()
    {
        var scheme = EnvironmentValue(EnvironmentValues.ColorScheme);
        var browser = controller.Mountain;
        var (circles, layers) = (Array.Empty<byte>(), string.Empty);
        var (overCircles, overLayers) = (Array.Empty<byte>(), string.Empty);
        var summary = string.Empty;
        var picked = string.Empty;
        _lens = null;
        if (browser?.Mountain is { } mountain)
        {
            var layout = LayoutOf(mountain.Met);
            var theme = controller.Appearance.Selection.ThemeId;
            if (_drawn is not { } made || !ReferenceEquals(made.Mountain, mountain) || !ReferenceEquals(made.Layout, layout)
                || !ReferenceEquals(made.Light, browser.Light) || made.Scheme != scheme || made.Theme != theme)
            {
                var drawing = MountainDrawing.For(mountain, layout, scheme == ColorScheme.Dark, browser.Light);
                _drawn = made = (mountain, layout, browser.Light, scheme, theme, drawing.CanvasCircles(), drawing.CanvasLayers(Colors(controller.Appearance, scheme), scheme == ColorScheme.Dark ? AppColors.Page.Dark : AppColors.Page.Light));
            }
            (circles, layers) = (made.Circles, made.Layers);
            _lens = MountainLens.For(layout, browser.Picked, _width, _height);
            (overCircles, overLayers) = Over(mountain, layout, browser.Picked, browser.Light, scheme);
            var say = new MountainText(AppController.Text, CultureInfo.CurrentUICulture);
            summary = say.Summary(mountain);
            if (browser.PickedWord is { } word)
                picked = say.Card(word, DateOnly.FromDateTime(DateTime.Now), time => time.ToLocalTime()).Spoken;
        }
        return new CustomLayout(Prefix)
        {
            Layout = AppOverlayLayout.Instance,
            Children =
            [
                new Canvas(Prefix + ".dots") { Circles = circles, Layers = layers },
                new Canvas(Prefix + ".over") { Circles = overCircles, Layers = overLayers },
            ],
        }
        .ContentShape(Shape.Rectangle)
        .OnTapGesture(at => Pick(at.X, at.Y, _lens))
        .OnGeometryChange(CoordinateSpace.Global, frame => _frame = frame)
        .OnGeometryChange(size =>
        {
            if (Math.Abs(size.Width - _width) < 0.5 && Math.Abs(size.Height - _height) < 0.5)
                return;
            (_width, _height) = (size.Width, size.Height);
            Render("mountain-room");
        })
        .AccessibilityElement(AccessibilityChildBehavior.Ignore)
        .AccessibilityLabel(summary)
        .AccessibilityValue(picked)
        .AccessibilityAdjustableAction(direction => controller.UseMountain(open => open.Step(direction == AccessibilityAdjustmentDirection.Increment ? 1 : -1)))
        .AccessibilityIdentifier(Prefix);
    }

    private MountainLayout LayoutOf(int words)
    {
        if (_layout is not { } made || made.Words != words || made.Width != _width || made.Height != _height)
            _layout = made = (words, _width, _height, MountainLayout.For(words, _width, _height, LargestSpacing));
        return made.Layout;
    }

    /// <summary>A finger that has the lens, in the window's points; false when it came down beside the mountain.</summary>
    internal bool Follow(CoreGraphics.CGPoint at, bool first)
    {
        if (first && !_frame.Contains(at))
            return false;
        Pick(at.X - _frame.X, at.Y - _frame.Y, null);
        return true;
    }

    private void Pick(double x, double y, MountainLens? open)
    {
        if (_layout is not { } made)
            return;
        var word = MountainLens.Pick(made.Layout, open, x, y);
        if (word >= 0)
            controller.UseMountain(mountain => mountain.Pick(word));
    }

    internal static Func<string?, string> Colors(ThemeAppearance appearance, ColorScheme scheme) =>
        source => scheme == ColorScheme.Dark ? appearance.Source(source).Dark : appearance.Source(source).Light;

    /// <summary>The ring around the picked word, and the lens with its card, its words and the ring in it.</summary>
    private (byte[] Circles, string Layers) Over(Mountain mountain, MountainLayout layout, int picked, MountainLight light, ColorScheme scheme)
    {
        if (picked < 0 || picked >= layout.Points.Count)
            return ([], string.Empty);
        var dark = scheme == ColorScheme.Dark;
        var ink = dark ? AppColors.Text.Dark : AppColors.Text.Light;
        var circles = new List<float>();
        var layers = new List<string>();
        void Circle(double x, double y, double radius, string color, double line)
        {
            circles.AddRange([(float)x, (float)y, (float)radius]);
            layers.Add(string.Create(CultureInfo.InvariantCulture, $"1|{color}||1|{line:0.##}"));
        }
        var at = layout.Points[picked];
        Circle(at.X, at.Y, Math.Max(7, layout.Radius + 3), ink, 2);
        if (_lens is { } lens)
        {
            Circle(lens.X, lens.Y, MountainLens.Radius, dark ? AppColors.Card.Dark : AppColors.Card.Light, 0);
            var drawing = lens.Draw(mountain, dark, light);
            foreach (var layer in drawing.Layers.Concat(drawing.Marks))
                circles.AddRange(layer.Circles);
            layers.Add(drawing.CanvasLayers(Colors(controller.Appearance, scheme), scheme == ColorScheme.Dark ? AppColors.Page.Dark : AppColors.Page.Light));
            Circle(lens.X, lens.Y, MountainLens.Radius, ink, 2);
            for (var word = 0; word < lens.Words.Count; word++)
                if (lens.Words[word] == picked)
                    Circle(lens.Points[word].X, lens.Points[word].Y, MountainLens.DotRadius + 3, ink, 2);
        }
        return (MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(circles)).ToArray(), string.Join('\n', layers));
    }
}
