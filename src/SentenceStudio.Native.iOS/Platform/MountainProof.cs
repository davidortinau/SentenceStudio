#if DEBUG
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using CoreAnimation;
using Foundation;
using Microsoft.SwiftUI;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Controls;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.Platform;

/// <summary>
/// The mountain with made-up words, to see and measure how it draws at a size. Started in place of the app with
/// MOUNTAIN_PROOF=words[,light][,fade][,WIDTHxHEIGHT].
/// </summary>
internal sealed class MountainProof : Component
{
    private static readonly (double Share, string Light, string Dark)[] Sources =
        [(0.335, "#E0531D", "#FF7F4D"), (0.242, "#A87000", "#FFD23F"), (0.221, "#3A69CF", "#86AEFF"), (0.124, "#CF3F79", "#FF9FC6"), (0.078, "#0B8573", "#46C9AE")];

    private readonly int _words;
    private readonly bool _light, _fade;
    private readonly (double Width, double Height)? _room;
    private List<double> _frames = [];
    private double _width, _height, _last;
    private MountainLayout _layout = new(0, []);
    private byte[] _circles = [];
    private string _layers = string.Empty;
    private int _picked = -1;
    private int _moves;
    private double _work;
    private string _measured = " ";
    private CADisplayLink? _link;

    private MountainProof(int words, bool light, bool fade, (double, double)? room) => (_words, _light, _fade, _room) = (words, light, fade, room);

    internal static bool Asked(out Func<Component> page)
    {
        var asked = Environment.GetEnvironmentVariable("MOUNTAIN_PROOF")?.Split(',') ?? [];
        var words = asked.Length > 0 && int.TryParse(asked[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0;
        page = () => new MountainProof(words, asked.Contains("light"), asked.Contains("fade"),
            asked.Select(part => part.Split('x')).Where(size => size.Length == 2).Select(size => ((double, double)?)(double.Parse(size[0], CultureInfo.InvariantCulture), double.Parse(size[1], CultureInfo.InvariantCulture))).FirstOrDefault());
        return words > 0;
    }

    protected override Element Body()
    {
        var clock = Stopwatch.StartNew();
        var ink = _light ? "#2A0F05" : "#FFF3E8";
        var page = new VStack("proof")
        {
            Spacing = 8,
            Alignment = HorizontalAlignment.Leading,
            Children =
            [
                new Text("proof.count") { Value = $"{_words:N0} words, {_layout.Spacing:0.0} points apart, picked {_picked}" }.Font(Font.Title3).ForegroundStyle(Color.FromHex(ink)),
                new Text("proof.measured") { Value = _measured }.Font(Font.Body).ForegroundStyle(Color.FromHex(ink)),
                new CustomLayout("proof.room")
                {
                    Layout = AppOverlayLayout.Instance,
                    Children =
                    [
                        new Canvas("proof.mountain") { Circles = _circles, Layers = _layers }.ContentShape(Shape.Rectangle)
                            .OnTapGesture(at => { Pick(at.X, at.Y); Report(); })
                            .Gesture(onLocationChanged: at => Pick(at.X, at.Y), onLocationEnded: _ => Report(), minimumDistance: 4),
                        new Canvas("proof.lens") { Circles = Lens(out var layers), Layers = layers }.AllowsHitTesting(false),
                    ],
                }.Frame(width: _room?.Width, height: _room?.Height).OnGeometryChange(size => Room(size.Width, size.Height)),
            ],
        }.Padding(20).Background(Color.FromHex(_light ? "#FFF9F3" : "#1F0B04"));
        _work += clock.Elapsed.TotalMilliseconds;
        return page;
    }

    private void Room(double width, double height) => SetState(() =>
    {
        (_width, _height) = (width, height);
        _layout = MountainLayout.For(_words, width, height, 44);
        var circles = new List<float>();
        var layers = new StringBuilder();
        var first = 0;
        for (var at = 0; at < Sources.Length; at++)
        {
            var count = at == Sources.Length - 1 ? _words - first : (int)Math.Round(_words * Sources[at].Share);
            var known = (int)(count * 0.29);
            Layer(layers, circles, Enumerable.Range(first, known), Sources[at].Light, Sources[at].Dark, false, _layout.Radius);
            Layer(layers, circles, Enumerable.Range(first + known, count - known), Sources[at].Light, Sources[at].Dark, true, _layout.Radius);
            first += count;
        }
        (_circles, _layers) = (Pack(circles), layers.ToString().TrimEnd());
    });

    private void Layer(StringBuilder layers, List<float> circles, IEnumerable<int> words, string light, string dark, bool ring, double radius)
    {
        var line = ring && !_fade ? _light ? Math.Max(1.3, radius * 0.52) : Math.Max(1.1, radius * 0.42) : 0;
        var count = 0;
        foreach (var word in words)
        {
            circles.AddRange([(float)_layout.Points[word].X, (float)_layout.Points[word].Y, (float)(radius - line / 2)]);
            count++;
        }
        layers.Append(CultureInfo.InvariantCulture, $"{count}|{(_light ? light : dark)}||{(ring && _fade ? 0.4 : 1)}|{line:0.###}\n");
    }

    private static byte[] Pack(List<float> values) => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values)).ToArray();

    private void Pick(double x, double y)
    {
        if (_link is null)
        {
            (_frames, _last, _moves, _work) = ([], 0, 0, 0);
            _link = CADisplayLink.Create(() =>
            {
                if (_link is not { } link)
                    return;
                if (_last > 0)
                    _frames.Add((link.Timestamp - _last) * 1000);
                _last = link.Timestamp;
            });
            _link.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
        }
        _moves++;
        var found = _layout.Nearest(x, y, 24);
        if (found >= 0)
            SetState(() => _picked = found);
    }

    private void Report()
    {
        _link?.Invalidate();
        _link = null;
        var frames = _frames.Order().ToList();
        if (frames.Count == 0)
            return;
        SetState(() => _measured = $"{_moves} moves, {frames.Count} frames: middle {frames[frames.Count / 2]:0.0} ms, slowest {frames[^1]:0.0} ms, over 20 ms {frames.Count(frame => frame > 20)}, C# {_work / Math.Max(1, _moves):0.00} ms a move");
    }

    /// <summary>The words around the picked one, far enough apart to touch.</summary>
    private byte[] Lens(out string layers)
    {
        layers = string.Empty;
        if (_picked < 0 || _layout.Spacing is <= 0 or >= 16)
            return [];
        const double size = 66, apart = 30;
        var center = _layout.Points[_picked];
        var (x, y) = (Math.Clamp(center.X, size, Math.Max(size, _width - size)), center.Y - size - 28);
        if (y < size)
            y = center.Y + size + 28;
        var circles = new List<float> { (float)x, (float)y, (float)size, (float)x, (float)y, (float)size };
        var lines = new StringBuilder(_light ? "1|#FFEADB||1|0\n1|#2A0F05||1|2\n" : "1|#34170B||1|0\n1|#FFF3E8||1|2\n");
        var scale = apart / _layout.Spacing;
        for (var word = 0; word < _layout.Points.Count; word++)
        {
            var (dx, dy) = ((_layout.Points[word].X - center.X) * scale, (_layout.Points[word].Y - center.Y) * scale);
            if (Math.Sqrt(dx * dx + dy * dy) > size - 12)
                continue;
            var source = 0;
            for (var (left, at) = (word, 0); at < Sources.Length - 1 && left >= (int)Math.Round(_words * Sources[at].Share); at++)
                (left, source) = (left - (int)Math.Round(_words * Sources[at].Share), at + 1);
            circles.AddRange([(float)(x + dx), (float)(y + dy), 9.5f]);
            lines.Append(CultureInfo.InvariantCulture, $"1|{(_light ? Sources[source].Light : Sources[source].Dark)}||1|{(word == _picked ? 6 : 3.5)}\n");
        }
        circles.AddRange([(float)center.X, (float)center.Y, (float)Math.Max(7, _layout.Radius + 3)]);
        lines.Append(_light ? "1|#2A0F05||1|2" : "1|#FFF3E8||1|2");
        layers = lines.ToString();
        return Pack(circles);
    }
}
#endif
