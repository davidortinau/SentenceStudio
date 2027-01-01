using Android.Graphics;
using AndroidX.Compose;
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

    internal void Show(StartWordList words, IReadOnlyList<string> tapped, bool moves)
    {
        _dots = _mountain.Show(words, tapped, Width, Height);
        _fall.Show(_dots.Where(dot => dot.Falls).Select(dot => dot.Term), moves);
    }

    internal void Draw(DrawScope scope, AndroidVisualPalette palette)
    {
        var scale = (float)(scope.Size.Width / Width);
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
