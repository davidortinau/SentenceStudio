using Android.Graphics;
using SentenceStudio.Services.Progress;
using NativeCanvas = Android.Graphics.Canvas;
using NativePath = Android.Graphics.Path;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The mountain over time as it is drawn: a week of the shared <see cref="MountainStage"/> made into a few sets of
/// dots. Every dot is a point with a round end, of which the canvas takes thousands in one call; a ring is a dot with a smaller
/// one of the page's colour on it. What stands still in a week is apart from what grows in.
/// </summary>
internal sealed class AndroidMountainFilm
{
    private readonly record struct Dots(float[] Points, float Radius, global::Android.Graphics.Color Color, bool Grows);

    private readonly Paint _paint = new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round };
    private readonly List<Dots> _still = [], _changed = [];
    private (MountainTimeline Timeline, double Width, double Height, AndroidVisualPalette Palette, float Density)? _of;
    private MountainStage? _stage;
    private int[] _growth = [];
    private int _week = -1;

    internal void Set(MountainTimeline timeline, double width, double height, AndroidVisualPalette palette, float density)
    {
        var of = (timeline, width, height, palette, density);
        if (_of == of)
            return;
        if (_of is not { } last || last.Timeline != timeline || last.Width != width || last.Height != height || _stage is null)
        {
            _stage = timeline.In(width, height, AndroidMountainPicture.LargestSpacing);
            _growth = _stage.Layout.Growth();
        }
        (_of, _week) = (of, -1);
    }

    /// <summary>Makes a week's dots; nothing to do when it is shown already.</summary>
    internal void Show(int week)
    {
        if (week == _week || _of is not { } of || _stage is not { } stage)
            return;
        _week = week;
        _still.Clear();
        _changed.Clear();
        var (palette, density) = (of.Palette, of.Density);
        var frame = stage.At(week, palette.Theme.IsDarkSurface);
        var page = Of(palette.Theme.Body);
        _still.Add(new(PointsOf(frame.ToCome, density, _ => true), Radius(frame.ToCome) * density, Of(palette.Theme.Border), false));

        var changed = Centers(frame.Changed);
        // The words met this week are the ones the mountain grew by; a word that became known stands already.
        var before = week == 0 ? 0 : of.Timeline.Weeks[week - 1].Met;
        var met = Enumerable.Range(before, of.Timeline.Weeks[week].Met - before).Select(at => stage.Layout.Points[_growth[at]])
            .Select(point => ((float)point.X, (float)point.Y)).ToHashSet();
        if (frame.Changed.Length > 0)
        {
            // The ring around a word, and the page in it, under the word itself.
            var points = PointsOf(frame.Changed, density, _ => true);
            var (ring, line) = (Radius(frame.Changed), (float)frame.ChangedLine);
            _changed.Add(new(points, (ring + line / 2) * density, Of(palette.Theme.Text), true));
            _changed.Add(new(points, (ring - line / 2) * density, page, true));
        }
        foreach (var layer in frame.Words.Layers)
        {
            var color = Of(palette.Sources.Of(layer.Source));
            color.A = (byte)Math.Round(layer.Opacity * 255);
            var (outer, inner) = (Radius(layer.Circles) + (float)layer.Line / 2, Radius(layer.Circles) - (float)layer.Line / 2);
            void Add(List<Dots> into, Func<(float, float), bool> which, bool grows)
            {
                var points = PointsOf(layer.Circles, density, which);
                if (points.Length == 0)
                    return;
                into.Add(new(points, outer * density, color, grows));
                if (layer.IsRing)
                    into.Add(new(points, inner * density, page, grows));
            }
            Add(_still, at => !changed.Contains(at), false);
            Add(_changed, at => changed.Contains(at) && !met.Contains(at), false);
            Add(_changed, at => changed.Contains(at) && met.Contains(at), true);
        }
    }

    private static float Radius(float[] circles) => circles.Length == 0 ? 0 : circles[2];

    private static global::Android.Graphics.Color Of(string hex) => global::Android.Graphics.Color.ParseColor(hex);

    private static HashSet<(float, float)> Centers(float[] circles)
    {
        var centers = new HashSet<(float, float)>(circles.Length / 3);
        for (var at = 0; at < circles.Length; at += 3)
            centers.Add((circles[at], circles[at + 1]));
        return centers;
    }

    private static float[] PointsOf(float[] circles, float density, Func<(float, float), bool> which)
    {
        var points = new List<float>(circles.Length / 3 * 2);
        for (var at = 0; at < circles.Length; at += 3)
            if (which((circles[at], circles[at + 1])))
            {
                points.Add(circles[at] * density);
                points.Add(circles[at + 1] * density);
            }
        return [.. points];
    }

    internal void DrawStill(NativeCanvas canvas) => Draw(canvas, _still, 1);

    /// <param name="grown">How large the new words and the rings are, 1 is whole.</param>
    internal void DrawChanged(NativeCanvas canvas, float grown) => Draw(canvas, _changed, grown);

    private void Draw(NativeCanvas canvas, List<Dots> all, float grown)
    {
        foreach (var dots in all)
        {
            var radius = dots.Grows ? dots.Radius * grown : dots.Radius;
            if (dots.Points.Length == 0 || radius <= 0)
                continue;
            _paint.Color = dots.Color;
            _paint.StrokeWidth = radius * 2;
            canvas.DrawPoints(dots.Points, _paint);
        }
    }
}

/// <summary>The graph under the mountain over time (<see cref="MountainGraph"/>), its shapes kept until the words, the width or the theme change.</summary>
internal sealed class AndroidMountainGraph
{
    internal const double Height = 66;

    private readonly Paint _paint = new(PaintFlags.AntiAlias) { StrokeJoin = Paint.Join.Round };
    private (MountainTimeline Timeline, double Width, AndroidVisualPalette Palette, float Density)? _of;
    private NativePath _met = new(), _known = new(), _line = new();

    internal MountainGraph? Graph { get; private set; }

    internal MountainGraph Set(MountainTimeline timeline, double width, AndroidVisualPalette palette, float density)
    {
        if (Graph is { } made && _of == (timeline, width, palette, density))
            return made;
        _of = (timeline, width, palette, density);
        var graph = Graph = new(timeline, width, Height);
        NativePath Along(Func<MountainWeek, int> count, bool closed)
        {
            var path = new NativePath();
            for (var week = 0; week <= timeline.Last; week++)
            {
                var (x, y) = ((float)graph.X(week) * density, (float)graph.Y(count(timeline.Weeks[week])) * density);
                if (week == 0)
                    path.MoveTo(x, y);
                else
                    path.LineTo(x, y);
            }
            if (!closed)
                return path;
            path.LineTo((float)graph.X(timeline.Last) * density, (float)graph.Ground * density);
            path.LineTo((float)graph.X(0) * density, (float)graph.Ground * density);
            path.Close();
            return path;
        }
        (_met, _known, _line) = (Along(week => week.Met, true), Along(week => week.Known, true), Along(week => week.Met, false));
        return graph;
    }

    internal void Draw(NativeCanvas canvas, int week)
    {
        if (Graph is not { } graph || _of is not { } of)
            return;
        var (palette, density) = (of.Palette, of.Density);
        var (card, primary) = (palette.Theme.CardSurface, palette.Theme.Primary);
        var at = (float)graph.X(week) * density;
        Fill(_met, card, 1);
        canvas.Save();
        canvas.ClipRect(0, 0, at, (float)Height * density);
        Fill(_met, primary, 0.28);
        Fill(_known, primary, 1);
        Stroke(palette.Theme.Text, 2.5f);
        canvas.DrawPath(_line, _paint);
        canvas.Restore();
        foreach (var moment in of.Timeline.Moments)
        {
            var (x, y) = ((float)graph.X(moment.Week) * density, (float)graph.Y(of.Timeline.Weeks[moment.Week].Met) * density);
            Circle(x, y, 4.75f, palette.Theme.Body);
            Circle(x, y, 3.25f, moment.Week <= week ? palette.Theme.Text : palette.Theme.TertiaryText);
        }
        Stroke(palette.Theme.Text, 2);
        canvas.DrawLine(at, 2 * density, at, (float)Height * density, _paint);
        var now = (float)graph.Y(of.Timeline.Weeks[week].Met) * density;
        Circle(at, now, 9.25f, palette.Theme.Text);
        Circle(at, now, 6.75f, primary);

        void Fill(NativePath path, string color, double opacity)
        {
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = global::Android.Graphics.Color.ParseColor(color);
            _paint.Alpha = (int)Math.Round(opacity * 255);
            canvas.DrawPath(path, _paint);
        }
        void Stroke(string color, float width)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.Color = global::Android.Graphics.Color.ParseColor(color);
            _paint.StrokeWidth = width * density;
        }
        void Circle(float x, float y, float radius, string color)
        {
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = global::Android.Graphics.Color.ParseColor(color);
            canvas.DrawCircle(x, y, radius * density, _paint);
        }
    }
}
