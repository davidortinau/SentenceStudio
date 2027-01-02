using Android.Graphics;
using Android.Runtime;
using AndroidX.Compose;
using AndroidX.Compose.UI.Input.Pointer;
using Kotlin.Coroutines;
using Kotlin.Coroutines.Intrinsics;
using Kotlin.Jvm.Functions;
using SentenceStudio.Services.Progress;
using Color = AndroidX.Compose.Color;
using NativeCanvas = Android.Graphics.Canvas;
using NativePath = Android.Graphics.Path;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The mountain as it is drawn: one path for each of the shared layers, kept until the words, the room or
/// the mode change, and one image of them all, made again when what is lit changes. Drawing thousands of
/// rings for each frame of a drag is what made one late; the image is one draw.
/// </summary>
internal sealed class AndroidMountainPicture
{
    /// <summary>The largest distance between two dots, for a mountain of a few words.</summary>
    internal const double LargestSpacing = 44;

    private List<(MountainLayer Layer, NativePath Path)> _layers = [];
    private (Mountain Mountain, double Width, double Height, AndroidVisualPalette Palette, float Density)? _of;
    private MountainLight? _light;
    private ImageBitmap? _image;
    private IReadOnlyList<MountainLayer> _raised = [], _marks = [];

    internal MountainLayout Layout { get; private set; } = new(0, []);

    /// <summary>Makes the picture what is asked for; nothing to do when it is that already.</summary>
    /// <param name="layout">The words' places where they are not the Library's (today's mountain).</param>
    internal void Set(Mountain mountain, MountainLight light, double width, double height, AndroidVisualPalette palette, float density,
        MountainLayout? layout = null)
    {
        var of = (mountain, width, height, palette, density);
        if (_of == of && ReferenceEquals(_light, light))
            return;
        if (_of is not { } last || last.Mountain != mountain || last.Width != width || last.Height != height)
            Layout = layout ?? MountainLayout.For(mountain.Met, width, height, LargestSpacing);
        var drawing = MountainDrawing.For(mountain, Layout, palette.Theme.IsDarkSurface, light);
        _layers = AndroidMountainPaths.Keep(_of == of ? _layers : [], drawing.Layers, layer => PathOf(layer, density));
        (_marks, _raised) = (drawing.Marks, drawing.Raised);
        (_of, _light) = (of, light);
        _image = ImageOf((int)Math.Ceiling(width * density), (int)Math.Ceiling(height * density), palette, density);
    }

    private static NativePath PathOf(MountainLayer layer, float density)
    {
        var path = new NativePath();
        var circles = layer.Circles;
        for (var at = 0; at < circles.Length; at += 3)
            path.AddCircle(circles[at] * density, circles[at + 1] * density, circles[at + 2] * density, NativePath.Direction.Cw!);
        return path;
    }

    private ImageBitmap ImageOf(int width, int height, AndroidVisualPalette palette, float density)
    {
        var bitmap = Bitmap.CreateBitmap(Math.Max(1, width), Math.Max(1, height), Bitmap.Config.Argb8888!);
        using var canvas = new NativeCanvas(bitmap);
        using var paint = new Paint(PaintFlags.AntiAlias);
        // The marks and the larger words are not kept: one can be equal to a layer under it in all but its place.
        foreach (var (layer, path) in _layers.Concat(_marks.Concat(_raised).Select(layer => (Layer: layer, Path: PathOf(layer, density)))))
        {
            paint.Color = global::Android.Graphics.Color.ParseColor(layer.IsPage ? palette.Theme.Body : palette.Sources.Of(layer.Source));
            paint.Alpha = (int)Math.Round(layer.Opacity * 255);
            paint.SetStyle(layer.IsRing ? Paint.Style.Stroke : Paint.Style.Fill);
            paint.StrokeWidth = (float)layer.Line * density;
            canvas.DrawPath(path, paint);
        }
        return new ImageBitmap(bitmap);
    }

    internal void Draw(DrawScope scope)
    {
        if (_image is { } image)
            scope.DrawImage(image);
    }

    /// <summary>The picked word's ring and, where its neighbours are too close to touch, the lens over it.</summary>
    internal void DrawPicked(DrawScope scope, int picked, AndroidVisualPalette palette)
    {
        if (_of is not { } of || picked < 0 || picked >= Layout.Points.Count)
            return;
        var density = of.Density;
        var word = Layout.Points[picked];
        Offset At(MountainPoint point) => new((float)point.X * density, (float)point.Y * density);
        void Ring(MountainPoint point, double radius) =>
            scope.DrawCircle(palette.Text, (float)(radius + 3) * density, At(point), style: DrawingStyle.Stroke(2 * density));
        var (place, radius) = RaisedAt(of.Mountain.Words[picked], word) is { } raised ? (raised, MountainDrawing.RaisedRadius) : (word, Layout.Radius);
        Ring(place, radius);
        if (MountainLens.For(Layout, picked, of.Width, of.Height) is not { } lens)
            return;
        var center = new MountainPoint(lens.X, lens.Y);
        var rim = (float)MountainLens.Radius * density;
        scope.DrawCircle(palette.Card, rim, At(center));
        var drawing = lens.Draw(of.Mountain, palette.Theme.IsDarkSurface, _light);
        var glass = new AndroidX.Compose.Path();
        var (x, y) = ((float)center.X * density, (float)center.Y * density);
        glass.AddOval(new AndroidX.Compose.Rect(x - rim, y - rim, x + rim, y + rim));
        scope.ClipPath(glass, inside =>
        {
            foreach (var layer in drawing.Layers.Concat(drawing.Marks))
            {
                var color = Color.FromHex(palette.Sources.Of(layer.Source));
                var style = layer.IsRing ? DrawingStyle.Stroke((float)layer.Line * density) : DrawingStyle.Fill;
                for (var at = 0; at < layer.Circles.Length; at += 3)
                    inside.DrawCircle(color, layer.Circles[at + 2] * density,
                        new Offset(layer.Circles[at] * density, layer.Circles[at + 1] * density), (float)layer.Opacity, style);
            }
        });
        scope.DrawCircle(palette.Text, rim - density, At(center), style: DrawingStyle.Stroke(2 * density));
        // The picked word is the one the lens is drawn around.
        Ring(center, MountainLens.DotRadius);
    }

    /// <summary>Where a word is drawn larger, a little inside the rim; null when it is not.</summary>
    private MountainPoint? RaisedAt(MountainWord word, MountainPoint point)
    {
        if (_raised.Count == 0 || _light?.On(word) != true)
            return null;
        return _raised.Where(layer => layer.IsPage).SelectMany(layer => Enumerable.Range(0, layer.Count)
                .Select(at => new MountainPoint(layer.Circles[at * 3], layer.Circles[at * 3 + 1])))
            .MinBy(at => Math.Pow(at.X - point.X, 2) + Math.Pow(at.Y - point.Y, 2));
    }

    /// <summary>What comes in over the picture: on each word its mark or its dot, as large as it has become.</summary>
    internal void DrawSteps(DrawScope scope, IReadOnlyList<MountainStep> steps, Func<int, double> size, int begun, AndroidVisualPalette palette)
    {
        if (_of is not { } of)
            return;
        for (var at = 0; at < begun && at < steps.Count; at++)
        {
            var step = steps[at];
            var grown = (float)size(at) * of.Density;
            scope.DrawCircle(Color.FromHex(palette.Sources.Of(step.Source)), (float)step.Radius * grown,
                new Offset((float)step.X * of.Density, (float)step.Y * of.Density),
                style: step.Line > 0 ? DrawingStyle.Stroke((float)step.Line * grown) : DrawingStyle.Fill);
        }
    }

    /// <summary>The word a touch picks, in pixels; the lens that is open answers a tap, and a drag passes it by.</summary>
    internal int Pick(float x, float y, int picked, bool tap) => _of is not { } of ? -1
        : MountainLens.Pick(Layout, tap ? MountainLens.For(Layout, picked, of.Width, of.Height) : null, x / of.Density, y / of.Density);
}

/// <summary>
/// A drag that reports where the finger is, which the facade's drag gestures do not. On a page that scrolls
/// (<paramref name="acrossOnly"/>) only a drag that starts sideways is one, so that the page still scrolls
/// from the picture. Calls Compose's own detectors, which the binding leaves out (proguard-compose-jni.cfg).
/// </summary>
internal sealed class AndroidPositionDrag(bool acrossOnly, Action<float, float> dragged)
    : Java.Lang.Object, IPointerInputEventHandler
{
    private const string Detector = "androidx/compose/foundation/gestures/DragGestureDetectorKt";
    private const string Signature = "(Landroidx/compose/ui/input/pointer/PointerInputScope;Lkotlin/jvm/functions/Function1;"
        + "Lkotlin/jvm/functions/Function0;Lkotlin/jvm/functions/Function0;Lkotlin/jvm/functions/Function2;"
        + "Lkotlin/coroutines/Continuation;)Ljava/lang/Object;";

    private readonly Nothing _nothing = new();
    private readonly Moved _moved = new(dragged);

    public Java.Lang.Object? Invoke(IPointerInputScope scope, IContinuation continuation)
    {
        var type = JNIEnv.FindClass(Detector);
        try
        {
            var method = JNIEnv.GetStaticMethodID(type, acrossOnly ? "detectHorizontalDragGestures" : "detectDragGestures", Signature);
            var result = JNIEnv.CallStaticObjectMethod(type, method, new JValue((Java.Lang.Object)scope), new JValue(_nothing),
                new JValue(_nothing), new JValue(_nothing), new JValue(_moved), new JValue((Java.Lang.Object)continuation));
            // Kotlin compares the answer with its one "suspended" object, which the binding shares: never disposed.
            var suspended = IntrinsicsKt.COROUTINE_SUSPENDED;
            if (!JNIEnv.IsSameObject(result, suspended.Handle))
                return Java.Lang.Object.GetObject<Java.Lang.Object>(result, JniHandleOwnership.TransferLocalRef);
            JNIEnv.DeleteLocalRef(result);
            return suspended;
        }
        finally
        {
            JNIEnv.DeleteGlobalRef(type);
            GC.KeepAlive(scope);
            GC.KeepAlive(continuation);
        }
    }

    private sealed class Nothing : Java.Lang.Object, IFunction0, IFunction1
    {
        public Java.Lang.Object Invoke() => Kotlin.Unit.Instance!;
        public Java.Lang.Object Invoke(Java.Lang.Object? p0) => Kotlin.Unit.Instance!;
    }

    private sealed class Moved(Action<float, float> dragged) : Java.Lang.Object, IFunction2
    {
        public Java.Lang.Object Invoke(Java.Lang.Object? p0, Java.Lang.Object? p1)
        {
            if (p0?.JavaCast<PointerInputChange>() is { } change)
            {
                // Two floats in one long, as Compose packs an offset.
                var at = change.Position;
                change.Consume();
                dragged(BitConverter.Int32BitsToSingle((int)(at >> 32)), BitConverter.Int32BitsToSingle((int)at));
            }
            return Kotlin.Unit.Instance!;
        }
    }
}
