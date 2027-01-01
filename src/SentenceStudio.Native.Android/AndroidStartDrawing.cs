using Android.Graphics;
using AndroidX.Compose;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;
using Color = AndroidX.Compose.Color;
using NativeCanvas = Android.Graphics.Canvas;
using NativeColor = Android.Graphics.Color;
using NativePath = Android.Graphics.Path;

namespace SentenceStudio.Native.Android;

/// <summary>The mountain of the first screen (<see cref="StartPicture"/>), made once for a size and a theme and drawn as one image.</summary>
internal sealed class AndroidStartPicture
{
    private (double Width, double Height, AndroidVisualPalette Palette, float Density)? _of;
    private ImageBitmap? _image;

    internal void Set(double width, double height, AndroidVisualPalette palette, float density)
    {
        if (_of == (width, height, palette, density))
            return;
        _of = (width, height, palette, density);
        var bitmap = Bitmap.CreateBitmap(Math.Max(1, (int)Math.Ceiling(width * density)), Math.Max(1, (int)Math.Ceiling(height * density)),
            Bitmap.Config.Argb8888!);
        using var canvas = new NativeCanvas(bitmap);
        using var paint = new Paint(PaintFlags.AntiAlias);
        foreach (var layer in StartPicture.For(width, height, Math.Clamp(width / 54, 7, 11)))
        {
            using var path = new NativePath();
            for (var at = 0; at < layer.Circles.Length; at += 3)
                path.AddCircle(layer.Circles[at] * density, layer.Circles[at + 1] * density, layer.Circles[at + 2] * density, NativePath.Direction.Cw!);
            paint.Color = ToneOf(layer.Tone, palette);
            paint.SetStyle(layer.IsRing ? Paint.Style.Stroke : Paint.Style.Fill);
            paint.StrokeWidth = (float)layer.Line * density;
            canvas.DrawPath(path, paint);
        }
        _image = new ImageBitmap(bitmap);
    }

    internal void Draw(DrawScope scope)
    {
        if (_image is { } image)
            scope.DrawImage(image);
    }

    // The web's (app.css, .start-tone-*).
    private static NativeColor ToneOf(StartPicture.Tone tone, AndroidVisualPalette palette) => NativeColor.ParseColor(tone switch
    {
        StartPicture.Tone.Deep => palette.Deep,
        StartPicture.Tone.Warm => "#FFD23F",
        StartPicture.Tone.Light => "#FFF3E8",
        _ => palette.Theme.OnPrimary,
    });
}

/// <summary>
/// The small mountain of the tapped words (<see cref="StartMountain"/>). Its places are for one fixed size that is drawn larger
/// or smaller, so a fold or a turn moves no dot to another place.
/// </summary>
internal sealed class AndroidStartMountain
{
    internal const double Width = 320, Height = 190;

    private const double FallsFrom = 160;

    private readonly StartMountain _mountain = new();
    private readonly AndroidStartFall _fall = new();
    private IReadOnlyList<StartDot> _dots = [];

    internal AndroidStartFall Fall => _fall;

    private (MountainLayout Layout, (string Source, float[] Points)[] Parts)? _level;
    private (int Level, IReadOnlyList<string> Tapped)? _levelOf;

    internal void Show(StartWordList words, StartState state, bool moves)
    {
        var tapped = state.Tapped;
        if (state.Level > 0)
        {
            if (_levelOf == (state.Level, tapped))
                return;
            _levelOf = (state.Level, tapped);
            _level = Level(words, state);
            // Hundreds do not fall, and none does when the level is taken back.
            _dots = _mountain.Show(words, tapped, Width, Height);
            _fall.Show(tapped, moves: false);
            return;
        }
        (_level, _levelOf) = (null, null);
        _dots = _mountain.Show(words, tapped, Width, Height);
        _fall.Show(_dots.Where(dot => dot.Falls).Select(dot => dot.Term), moves);
    }

    /// <summary>With a level there is a dot for each of its words too, under the tapped ones.</summary>
    private static (MountainLayout, (string, float[])[]) Level(StartWordList words, StartState state)
    {
        var layout = MountainLayout.For(state.WordCount, Width, Height, 22);
        var tapped = state.Tapped.Select(words.Find).OfType<StartWord>().Select(word => word.Source).Order(StringComparer.Ordinal).ToArray();
        var sources = Enumerable.Repeat(WordSources.List, Math.Max(0, layout.Points.Count - tapped.Length)).Concat(tapped);
        return (layout, [.. layout.Points.Zip(sources).GroupBy(dot => dot.Second)
            .Select(group => (group.Key, group.SelectMany(dot => new[] { (float)dot.First.X, (float)dot.First.Y }).ToArray()))]);
    }

    // One call for each colour: a round point is a dot, and one of the page's colour on it makes a ring.
    private static void Draw(NativeCanvas canvas, MountainLayout layout, (string Source, float[] Points)[] parts, float scale, AndroidVisualPalette palette)
    {
        using var paint = new Paint(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round };
        var inside = 1 - (palette.Theme.IsDarkSurface ? 0.42 : 0.52);
        foreach (var (source, points) in parts)
        {
            var at = Array.ConvertAll(points, value => value * scale);
            foreach (var (color, part) in new[] { (palette.Sources.Of(source), 1), (palette.Theme.Body, inside) })
            {
                paint.Color = NativeColor.ParseColor(color);
                paint.StrokeWidth = (float)(2 * layout.Radius * part * scale);
                canvas.DrawPoints(at, paint);
            }
        }
    }

    internal void Draw(DrawScope scope, AndroidVisualPalette palette)
    {
        var scale = (float)(scope.Size.Width / Width);
        if (_level is { } level)
        {
            Draw(scope.NativeCanvas, level.Layout, level.Parts, scale, palette);
            return;
        }
        var (radius, line) = _mountain.Ring(dark: false);
        foreach (var dot in _dots)
        {
            var (above, opacity) = _fall.Of(dot.Term);
            scope.DrawCircle(Color.FromHex(palette.Sources.Of(dot.Source)), (float)radius * scale,
                new Offset((float)dot.Point.X * scale, (float)(dot.Point.Y - above * FallsFrom) * scale), (float)opacity,
                DrawingStyle.Stroke((float)line * scale));
        }
    }
}
