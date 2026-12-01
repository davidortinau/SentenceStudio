using AppKit;
using Microsoft.SwiftUI;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Native.iOS.Features.Import;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using Views = Microsoft.SwiftUI.SwiftUI;

// Issue 429: two grids of the Import Content page choose their columns when they are built, at
// 520 points: the four content type buttons (two columns under it, one row of four from there;
// the low-confidence gate and the chooser draw the same buttons) and the result filter's pills
// (three columns, five from there). Nothing told an open page that the width had crossed 520
// points (the scene redraws pages only at 768), so a phone turned with the page open kept the
// other side's columns until something else drew the page again.
//
// The case mounts the page's own type buttons and its own result filter once each, in a host
// that stays. Then it does what ApplicationScene.ViewportChanged does at a width change: the
// style takes the new width, the fonts are refreshed, and the page is told
// (ImportContentView.ViewportChanged). An 844-point page turns to 375 points and a 375-point
// page to 844, in English and Korean, at the default and the largest app text size. After the
// turn the mounted grid must have the columns of one built fresh at the new width and draw at
// the same height. As in the YouTube cases in Main.cs, the grids are in a column and not in
// their Form, and the page's method is looked up by name, so that this case builds against the
// code from before the method was there and fails on what is drawn. ISSUE_429_TURNED prints
// the measurements.
static class Issue429ImportCases
{
    public static (string Name, Action Test)[] Cases(Func<SwiftView, double, double, bool[][]> paintedMask,
        Func<NSView, double, double, bool[][]> hostMask) =>
    [
        ("Import page: turning the phone with the page open gives the type buttons and the result filter the new width's columns, both ways (issue 429)", () =>
        {
            const double margin = 100;
            const double high = 700;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var page = typeof(ImportContentView);
            var turned = page.GetMethod("ViewportChanged", flags);
            var opens = new ImportContentActions(_ => { }, null);
            // One of each outcome, so the filter has its five pills.
            ImportItemStatus[] outcomes = [ImportItemStatus.Created, ImportItemStatus.Created,
                ImportItemStatus.Updated, ImportItemStatus.Skipped, ImportItemStatus.Failed];
            var result = new ContentImportResult
            {
                ResourceId = "res-1", CreatedCount = 2, UpdatedCount = 1, SkippedCount = 1, FailedCount = 1,
                Items = [.. outcomes.Select((status, index) => new ContentImportItemResult
                    { VocabularyWordId = $"word-{index}", Lemma = $"word {index}", Status = status })],
            };
            // The Form row of a page that wide (the page less its margins and the row's insets).
            double RowWidth(double width) => width - 72;
            var faults = new List<string>();
            var drawn = new List<string>();
            foreach (var language in new[] { "en", "ko" })
            foreach (var scale in new[] { AppearanceSelection.DefaultFontScale, AppearanceSelection.MaxFontScale })
            foreach (var (from, to) in new[] { (844d, 375d), (375d, 844d) })
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
                string Words(string key) => SentenceStudio.LocalizationManager.Instance.GetString(key, culture);
                if (Words("Import_Created") == "Import_Created"
                    || (language == "ko") != Words("Import_Created").Any(letter => letter >= '가'))
                    throw new Exception($"The app's {language} strings were not read: Created is \"{Words("Import_Created")}\".");
                var appearance = SourceUiAppearance.FromSelection(AppearanceSelection.Default.WithFontScale(scale));
                using var import = new ImportContentCoordinator(null!, null!,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<ImportContentCoordinator>.Instance, Words);

                // The page's own grids, each with the grid itself: the chooser's type buttons,
                // and the results' last Section (its title and the filter; no result rows).
                (SwiftView Mounted, SwiftView Grid) Types(SourceUiStyle look, double width)
                {
                    var grid = (SwiftView)page.GetMethod("TypeButtons", flags)!.Invoke(null,
                        [import, import.State, look, (Func<string, string>)Words, "native.import.content.chooser"])!;
                    return (Views.VStack(grid).WithFixedWidth(RowWidth(width)), grid);
                }
                (SwiftView Mounted, SwiftView Grid) Filter(SourceUiStyle look, double width)
                {
                    var sections = ((IEnumerable<SwiftView>)page.GetMethod("Results", flags)!.Invoke(null,
                        [import, import.State with { Result = result }, result, look, (Func<string, string>)Words, opens])!)
                        .ToArray();
                    foreach (var section in sections[..^1])
                        section.Dispose();
                    var grid = Find(sections[^1], "native.import.content.filter")
                        ?? throw new Exception("The results' last Section has no native.import.content.filter.");
                    return (Views.VStack(sections[^1]).WithFixedWidth(RowWidth(width)), grid);
                }
                // How high the paint is, in points.
                double High(bool[][] mask, double width) =>
                    mask.Count(line => line.Any(pixel => pixel)) / (mask[0].Length / (RowWidth(width) + 2 * margin));

                foreach (var (what, build) in new (string, Func<SourceUiStyle, double, (SwiftView Mounted, SwiftView Grid)>)[]
                    { ("type buttons", Types), ("result filter", Filter) })
                {
                    var look = new SourceUiStyle(appearance, from);
                    var (mounted, grid) = build(look, from);
                    using var keep = mounted;
                    var host = SwiftUIHost.CreateView(mounted);
                    double before, after, fresh;
                    int columnsBefore, columns, freshColumns;
                    try
                    {
                        before = High(hostMask(host, RowWidth(from) + 2 * margin, high), from);
                        columnsBefore = grid.GridColumns;
                        // The turn, as ApplicationScene.ViewportChanged makes it.
                        look.ViewportWidth = to;
                        SourceUiStyle.RefreshTypography(mounted, appearance, to);
                        turned?.Invoke(null, [mounted, look]);
                        mounted.WithFixedWidth(RowWidth(to));
                        // SwiftUI applies a mounted view's changes on the run loop.
                        Foundation.NSRunLoop.Current.RunUntil(Foundation.NSDate.FromTimeIntervalSinceNow(0.05));
                        after = High(hostMask(host, RowWidth(to) + 2 * margin, high), to);
                        columns = grid.GridColumns;
                    }
                    finally
                    {
                        SwiftUIHost.DetachView(mounted, host);
                    }
                    var (freshMounted, freshGrid) = build(new SourceUiStyle(appearance, to), to);
                    using (freshMounted)
                    {
                        fresh = High(paintedMask(freshMounted, RowWidth(to) + 2 * margin, high), to);
                        freshColumns = freshGrid.GridColumns;
                    }
                    var where = $"The open page's {what} ({language}, text size {scale:0.##}), turned from a {from}-point page to a {to}-point one";
                    drawn.Add($"{where}: {columnsBefore} columns and {before:0.#} high before; {columns} columns and {after:0.#} high after; built fresh at {to}: {freshColumns} columns and {fresh:0.#} high");
                    // The two widths are on the two sides of the rule, or the turn shows nothing.
                    if (columnsBefore == freshColumns)
                        throw new Exception($"{where}: a page built at either width has {freshColumns} columns, so this turn shows nothing.");
                    if (columns != freshColumns || Math.Abs(after - fresh) > 1)
                        faults.Add($"{where} has {columns} columns and is {after:0.#} points high; a page opened at {to} points has {freshColumns} and is {fresh:0.#} high");
                }
            }
            if (Environment.GetEnvironmentVariable("ISSUE_429_TURNED") is not null)
                Console.WriteLine(string.Join(Environment.NewLine, drawn));
            if (faults.Count > 0)
                throw new Exception($"{faults.Count} of {drawn.Count} turns: {string.Join("; ", faults)}.");
        }),
    ];

    static SwiftView? Find(SwiftView node, string id)
    {
        if (node.AccessibilityIdentifier == id)
            return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found)
                return found;
        return null;
    }
}
