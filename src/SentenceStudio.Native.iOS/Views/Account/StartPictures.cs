using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Native.iOS.Views.Library;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.Views.Account;

/// <summary>
/// The two mountains of the start, each drawn for the room it gets: the first screen's picture, and the one that grows with
/// each tapped word. A dot falls to its place once; nothing else on the page is drawn for it.
/// </summary>
internal sealed class StartPictures : IDisposable
{
    private const string Prefix = "native.start";
    private static readonly TimeSpan Fall = TimeSpan.FromMilliseconds(420);
    // The room the mountain is laid out in; it is drawn as large as its place.
    private const double Width = 320, Height = 190;

    internal const double Flatness = Height / Width;

    private readonly AppController _controller;
    private readonly AppPart _welcome, _words;
    private readonly FrameClock _clock;
    private readonly Dictionary<string, TimeSpan?> _falling = [];
    private readonly HashSet<string> _landed = [];
    private StartMountain _mountain = new();
    private bool _isVisit;
    private TimeSpan _now;
    private (double Width, double Height) _welcomeRoom, _wordsRoom;
    private double _spacing;
    private bool _isCentered;
    private (double Width, double Height, double Spacing, ColorScheme Scheme, string Theme, byte[] Circles, string Layers)? _drawn;

    internal StartPictures(AppController controller)
    {
        _controller = controller;
        (_welcome, _words, _clock) = (new(Welcome), new(Words), new(OnFrame));
    }

    /// <summary>A new visit of the words has a new mountain, whose words of before stand there from the start.</summary>
    internal void Show(StartState state)
    {
        var isVisit = state.Step == StartStep.Words;
        if (isVisit && !_isVisit)
        {
            _mountain = new();
            _falling.Clear();
            _landed.Clear();
        }
        _isVisit = isVisit;
        _words.Render("start-words");
        if (state.Step is StartStep.Open or StartStep.Loading)
            _welcome.Render("start-words");
    }

    /// <param name="spacing">How far the dots stand from each other.</param>
    internal Element WelcomePicture(double spacing)
    {
        _spacing = spacing;
        return new ComponentHost(Prefix + ".picture.host", _welcome).WithAccessibilityHidden(true)
            .OnGeometryChange(size => Measured(ref _welcomeRoom, size, _welcome));
    }

    internal Element WordsPicture(bool isCentered)
    {
        _isCentered = isCentered;
        return new ComponentHost(Prefix + ".mountain.host", _words).WithAccessibilityHidden(true)
            .OnGeometryChange(size => Measured(ref _wordsRoom, size, _words));
    }

    private static void Measured(ref (double Width, double Height) room, CoreGraphics.CGSize size, AppPart part)
    {
        if (Math.Abs(room.Width - size.Width) < 0.5 && Math.Abs(room.Height - size.Height) < 0.5)
            return;
        room = (size.Width, size.Height);
        part.Render("start-room");
    }

    // ------------------------------------------------------------------ the first screen's

    private Element Welcome(AppPart part)
    {
        var (scheme, theme) = (part.Scheme, _controller.Appearance.Selection.ThemeId);
        var (width, height) = _welcomeRoom;
        if (_drawn is not { } made || made.Width != width || made.Height != height || made.Spacing != _spacing || made.Scheme != scheme || made.Theme != theme)
        {
            var circles = new List<float>();
            var layers = new List<string>();
            foreach (var layer in StartPicture.For(width, height, _spacing))
            {
                circles.AddRange(layer.Circles);
                layers.Add(Layer(layer.Circles.Length / 3, Color(layer.Tone, scheme, theme), 1, layer.Line));
            }
            _drawn = made = (width, height, _spacing, scheme, theme, Bytes(circles), string.Join('\n', layers));
        }
        return new Canvas(Prefix + ".picture") { Circles = made.Circles, Layers = made.Layers };
    }

    private static string Color(StartPicture.Tone tone, ColorScheme scheme, string theme)
    {
        string Of(ColorPair color) => scheme == ColorScheme.Dark ? color.Dark : color.Light;
        return tone switch
        {
            // Moeum's own brick; another theme's is between its two.
            StartPicture.Tone.Deep when theme == "moeum" => "#7A1F0B",
            StartPicture.Tone.Deep => Mixed(Of(AppColors.OnPrimary), Of(AppColors.Primary), 0.55),
            StartPicture.Tone.Warm => "#FFD23F",
            StartPicture.Tone.Light => "#FFF3E8",
            _ => Of(AppColors.OnPrimary),
        };
    }

    private static string Mixed(string first, string second, double part)
    {
        int Channel(string color, int at) => int.Parse(color.AsSpan(1 + 2 * at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return "#" + string.Concat(Enumerable.Range(0, 3).Select(at =>
            ((int)Math.Round(Channel(first, at) * part + Channel(second, at) * (1 - part))).ToString("X2", CultureInfo.InvariantCulture)));
    }

    // ------------------------------------------------------------------ the tapped words'

    private Element Words(AppPart part)
    {
        var state = _controller.StartShown;
        var (width, height) = _wordsRoom;
        if (state.Words is not { } list || width <= 0 || height <= 0)
            return new Canvas(Prefix + ".mountain");
        if (state.Level > 0)
            return Level(part, state, list, width, height);
        var dots = _mountain.Show(list, state.Tapped, Width, Height);
        var (radius, line) = _mountain.Ring(part.Scheme == ColorScheme.Dark);
        var scale = Math.Min(width / Width, height / Height);
        var (left, top) = (_isCentered ? (width - Width * scale) / 2 : 0, height - Height * scale);
        foreach (var gone in _landed.Concat(_falling.Keys).Except(state.Tapped).ToArray())
        {
            _landed.Remove(gone);
            _falling.Remove(gone);
        }
        var color = MountainPicture.Colors(_controller.Appearance, part.Scheme);
        var (circles, layers) = (new List<float>(), new List<string>());
        foreach (var dot in dots)
        {
            if (!_landed.Contains(dot.Term) && !_falling.ContainsKey(dot.Term))
            {
                if (dot.Falls && _isVisit && !NativeMotion.IsReduced)
                    _falling[dot.Term] = null;
                else
                    _landed.Add(dot.Term);
            }
            var way = !_falling.TryGetValue(dot.Term, out var begun) ? 1 : begun is { } from ? Math.Clamp((_now - from) / Fall, 0, 1) : 0;
            var y = top + dot.Point.Y * scale;
            // Faster and faster, from the top of the room.
            circles.AddRange([(float)(left + dot.Point.X * scale), (float)(y - (1 - way * way) * (y - radius * scale)), (float)(radius * scale)]);
            layers.Add(Layer(1, color(dot.Source), Math.Min(1, way / 0.7), line * scale));
        }
        if (_falling.Count > 0)
            _clock.Start();
        return new Canvas(Prefix + ".mountain") { Circles = Bytes(circles), Layers = string.Join('\n', layers) };
    }

    // With a level there is a dot for each of its words too, under the tapped ones; hundreds do not fall.
    private Canvas Level(AppPart part, StartState state, StartWordList list, double width, double height)
    {
        _falling.Clear();
        _landed.UnionWith(state.Tapped);
        var layout = MountainLayout.For(state.WordCount, width, height, 22);
        var tapped = state.Tapped.Select(list.Find).OfType<StartWord>().Select(word => word.Source).ToArray();
        var line = layout.Radius * (part.Scheme == ColorScheme.Dark ? 0.42 : 0.52);
        var sources = Enumerable.Repeat(WordSources.List, Math.Max(0, layout.Points.Count - tapped.Length)).Concat(tapped.Order(StringComparer.Ordinal)).ToArray();
        var color = MountainPicture.Colors(_controller.Appearance, part.Scheme);
        // The layout fills its room from the left when the words are few; these are never few.
        var circles = layout.Points.SelectMany(point => new[] { (float)point.X, (float)point.Y, (float)(layout.Radius - line / 2) }).ToList();
        var layers = sources.GroupBy(source => source).Select(group => Layer(group.Count(), color(group.Key), 1, line));
        return new Canvas(Prefix + ".mountain") { Circles = Bytes(circles), Layers = string.Join('\n', layers) };
    }

    private void OnFrame(TimeSpan now)
    {
        _now = now;
        foreach (var (term, begun) in _falling.ToArray())
        {
            if (begun is null)
                _falling[term] = now;
            else if (now - begun >= Fall)
            {
                _falling.Remove(term);
                _landed.Add(term);
            }
        }
        if (_falling.Count == 0)
            _clock.Stop();
        _words.Render("start-frame");
    }

    private static string Layer(int circles, string color, double opacity, double line) =>
        string.Create(CultureInfo.InvariantCulture, $"{circles}|{color}||{opacity:0.###}|{line:0.###}");

    private static byte[] Bytes(List<float> circles) => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(circles)).ToArray();

    public void Dispose() => _clock.Dispose();
}
