using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Features.Import;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Models;
using Views = Microsoft.SwiftUI.SwiftUI;

// Issue 420: a YouTube row's badge is an icon and words on a filled surface, and the badge's
// text colour (source .text-bg-danger and .text-bg-success: white; .text-bg-warning and
// .text-bg-info: black) was set on the row around the two. The words' Text carries a colour of
// its own (SourceUiStyle.Text gives every text its tone's, the body text colour by default),
// and in SwiftUI the colour nearest a text wins: the icon took the badge's colour and the
// words the page's.
//
// The case takes each badge out of the pages' own rows (the import row and the channel's video
// row; a failed, an imported and a waiting one; English and Korean; the default and the largest
// app text size) and draws it in the light and in the dark appearance, once with only its words
// and once with only its icon. Of the pixels drawn, the one furthest from the badge's fill is
// the ink at full strength: it has to be the badge's text colour, within 12 of 255 a channel.
// (Black and white are the same in every colour space, so the bitmap's does not matter.) A
// text drawn in both appearances first shows that this host draws the dark one at all.
// ISSUE_420_DRAWN prints every colour read.
static class Issue420BadgeCases
{
    public static (string Name, Action Test)[] Cases() =>
    [
        ("YouTube rows: a badge's words and icon are drawn in the badge's own text colour, light and dark (issue 420)", () =>
        {
            const int tolerance = 12;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var created = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
            using var import = new YouTubeImportCoordinator(null!, null!,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeImportCoordinator>.Instance);
            using var channel = new YouTubeChannelCoordinator(null!, null!,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<YouTubeChannelCoordinator>.Instance);
            var opens = new YouTubeImportActions(_ => { }, null, null);

            // The host draws the appearance it is given: a surface that is red in the light one
            // and blue in the dark one.
            foreach (var dark in new[] { false, true })
            {
                using var probe = Views.HStack(Views.Text("Sample").WithPadding(4, 8, 4, 8).WithRoundedSurface("#FF0000", "#0000FF", 6));
                var fill = Colors(probe, 200, 80, dark).SelectMany(line => line).Where(pixel => pixel.A == 255)
                    .GroupBy(pixel => pixel).OrderByDescending(group => group.Count()).Select(group => group.Key).FirstOrDefault();
                if (dark ? fill.B < 200 || fill.R > 60 : fill.R < 200 || fill.B > 60)
                    throw new Exception($"This host did not draw the {(dark ? "dark" : "light")} appearance: a surface that is red in the light one and blue in the dark one came out {Hex(fill)} (alpha {fill.A}).");
            }

            // Each badge, by the row it is in: what it is, the status that gives it, the id it
            // has under its row's, and the text colour of its source class.
            (string Row, string What, VideoImportStatus Status, string Id, (byte R, byte G, byte B) Ink)[] badges =
            [
                ("import row", "Failed", VideoImportStatus.Failed, "status", (255, 255, 255)),
                ("import row", "Completed", VideoImportStatus.Completed, "status", (255, 255, 255)),
                ("import row", "Pending", VideoImportStatus.Pending, "status", (0, 0, 0)),
                ("channel's video row", "Failed", VideoImportStatus.Failed, "failed", (255, 255, 255)),
                ("channel's video row", "Imported", VideoImportStatus.Completed, "imported", (255, 255, 255)),
                ("channel's video row", "Importing", VideoImportStatus.CleaningTranscript, "importing", (0, 0, 0)),
            ];
            var faults = new List<string>();
            var drawn = new List<string>();
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
            foreach (var dark in new[] { false, true })
            foreach (var badge in badges)
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
                string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
                if (Words("Import_Failed") == "Import_Failed" || (language == "ko") != Words("Import_Failed").Any(letter => letter >= '가'))
                    throw new Exception($"The app's {language} strings were not read: Failed is \"{Words("Import_Failed")}\".");
                var look = new SourceUiStyle(SourceUiAppearance.FromSelection(
                    AppearanceSelection.Default.WithFontScale(scale)), 402);
                var body = dark ? look.Appearance.Text.Dark : look.Appearance.Text.Light;

                // The badge of the page's own row, taken out of it, with only its words
                // (wordsOnly) or only what is beside them.
                (byte R, byte G, byte B)? Read(bool wordsOnly, out string label)
                {
                    SwiftView row;
                    if (badge.Row == "import row")
                    {
                        YouTubeImportState state = new(true, false, YouTubeImportTab.History, "",
                            false, false, false, false, [], 0, "", null, null, false, [], false,
                            [new("1", "A video", true, null, badge.Status, null, created, null, false)],
                            1, null, []);
                        row = (SwiftView)typeof(YouTubeImportView).GetMethod("ImportRow", flags)!
                            .Invoke(null, [import, state, state.DisplayedImports[0], look, (Func<string, string>)Words, opens])!;
                    }
                    else
                    {
                        YouTubeChannelState state = new(true, false, false, false, false, false, null,
                            "https://www.youtube.com/@channel", "Korean", 24, true, true, true, null, false,
                            [new YouTubeDiscoveredVideo("v0", "A video", "https://youtu.be/v0", badge.Status)],
                            System.Collections.Immutable.ImmutableHashSet<string>.Empty, false, false, true, null,
                            false, null, []);
                        row = (SwiftView)typeof(YouTubeChannelView).GetMethod("VideoRow", flags)!
                            .Invoke(null, [channel, state, state.Videos[0], 0, look, (Func<string, string>)Words])!;
                    }
                    using (row)
                    {
                        var id = $"{row.AccessibilityIdentifier}.{badge.Id}";
                        var found = Find(row, id) ?? throw new Exception($"The {badge.Row} has no badge {id}.");
                        var (parent, index) = Place(row, found) ?? throw new Exception($"The {badge.Row}'s badge {id} has no place in it.");
                        parent.RemoveAt(index);
                        label = found.AccessibilityLabel;
                        var words = label;
                        var texts = Enumerable.Range(0, found.Children.Count).Where(child => found.Children[child].Text == words).ToArray();
                        if (texts.Length != 1 || found.Children.Count < 2)
                            throw new Exception($"The {badge.Row}'s badge {id} is not an icon beside its words \"{label}\": it has {found.Children.Count} children, {texts.Length} of them those words.");
                        for (var child = found.Children.Count - 1; child >= 0; child--)
                            if (child == texts[0] != wordsOnly)
                                found.RemoveAt(child);
                        using var alone = Views.HStack(found);
                        var pixels = Colors(alone, 400, 120, dark).SelectMany(line => line).Where(pixel => pixel.A == 255).ToArray();
                        if (pixels.Length == 0)
                            return null;
                        // The fill is what most of the badge is; the ink at full strength is
                        // what is furthest from it.
                        var fill = pixels.GroupBy(pixel => (pixel.R, pixel.G, pixel.B)).OrderByDescending(group => group.Count()).First().Key;
                        var ink = pixels.OrderByDescending(pixel => Apart((pixel.R, pixel.G, pixel.B), fill)).First();
                        return Apart((ink.R, ink.G, ink.B), fill) < 40 ? null : (ink.R, ink.G, ink.B);
                    }
                }

                var words = Read(true, out var label);
                var icon = Read(false, out _);
                var what = $"The {badge.Row}'s badge {badge.What} (\"{label}\", {language}, text size {scale:0.##}, {(dark ? "dark" : "light")})";
                drawn.Add($"{what}: words {(words is { } w ? Hex(w) : "not drawn")}, icon {(icon is { } i ? Hex(i) : "not drawn")}, the badge's text colour {Hex(badge.Ink)}, the page's {body}");
                foreach (var (part, read) in new[] { ("words", words), ("icon", icon) })
                    if (read is not { } colour)
                        faults.Add($"{what}: its {part} drew nothing that stands out from its fill");
                    else if (Apart(colour, badge.Ink) > tolerance)
                        faults.Add($"{what}: its {part} are drawn in {Hex(colour)}, not the badge's {Hex(badge.Ink)} (the page's text colour is {body})");
            }
            if (Environment.GetEnvironmentVariable("ISSUE_420_DRAWN") is not null)
                Console.WriteLine(string.Join(Environment.NewLine, drawn));
            if (faults.Count > 0)
                throw new Exception($"{faults.Count} faults in {drawn.Count} badges: {string.Join("; ", faults)}.");
        }),
    ];

    // The largest difference between two colours in any one channel, of 255.
    static int Apart((byte R, byte G, byte B) one, (byte R, byte G, byte B) other) =>
        Math.Max(Math.Abs(one.R - other.R), Math.Max(Math.Abs(one.G - other.G), Math.Abs(one.B - other.B)));

    static string Hex((byte R, byte G, byte B) colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";

    static string Hex((byte R, byte G, byte B, byte A) colour) => Hex((colour.R, colour.G, colour.B));

    static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } match)
                return match;
        return null;
    }

    static (SwiftView Parent, int Index)? Place(SwiftView node, SwiftView wanted)
    {
        for (var index = 0; index < node.Children.Count; index++)
            if (ReferenceEquals(node.Children[index], wanted))
                return (node, index);
            else if (Place(node.Children[index], wanted) is { } below)
                return below;
        return null;
    }

    // Draws a view in a real SwiftUI host, in the light or the dark appearance, and returns the
    // colour of every pixel: red, green, blue and alpha, of 255 (Main.cs's PaintedMask says
    // only whether a pixel is painted). The host has no background of its own, so a pixel that
    // is not painted is transparent. Only fully opaque pixels have the colour as it was drawn:
    // the others are mixed with nothing.
    internal static (byte R, byte G, byte B, byte A)[][] Colors(SwiftView root, double width, double height, bool dark)
    {
        var host = SwiftUIHost.CreateView(root);
        try
        {
            host.Appearance = NSAppearance.GetAppearance(dark ? NSAppearance.NameDarkAqua : NSAppearance.NameAqua)
                ?? throw new Exception($"This Mac has no {(dark ? "dark" : "light")} appearance to draw in.");
            host.Frame = new CGRect(0, 0, width, height);
            host.LayoutSubtreeIfNeeded();
            using var bitmap = host.BitmapImageRepForCachingDisplayInRect(host.Bounds)
                ?? throw new Exception("The host has no bitmap to draw in.");
            host.CacheDisplay(host.Bounds, bitmap);
            if (!bitmap.HasAlpha || bitmap.IsPlanar || bitmap.BitsPerSample != 8 || bitmap.SamplesPerPixel != 4)
                throw new Exception("The host's bitmap is not 8-bit meshed red, green, blue and alpha, so its colours cannot be read.");
            var samples = (int)bitmap.BitsPerPixel / 8;
            var alphaFirst = bitmap.BitmapFormat.HasFlag(NSBitmapFormat.AlphaFirst);
            var (red, alpha) = alphaFirst ? (1, 0) : (0, 3);
            // Read once: each of these is a call into the bitmap, and there is one read per pixel.
            var (data, stride, wide) = (bitmap.BitmapData, (int)bitmap.BytesPerRow, (int)bitmap.PixelsWide);
            var colours = new (byte R, byte G, byte B, byte A)[(int)bitmap.PixelsHigh][];
            for (var y = 0; y < colours.Length; y++)
            {
                colours[y] = new (byte R, byte G, byte B, byte A)[wide];
                for (var x = 0; x < wide; x++)
                {
                    var at = y * stride + x * samples;
                    colours[y][x] = (Marshal.ReadByte(data, at + red), Marshal.ReadByte(data, at + red + 1),
                        Marshal.ReadByte(data, at + red + 2), Marshal.ReadByte(data, at + alpha));
                }
            }
            return colours;
        }
        finally
        {
            SwiftUIHost.DetachView(root, host);
        }
    }
}
