using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// The Import Content page's two grids at a new width (issue 429): the type buttons and the
/// result filter choose their columns at 520 points, where the scene redraws nothing, so the
/// scene tells the open page at every width change and the page sets the columns in place
/// (drawn and measured across the turn in tests/SentenceStudio.Native.SwiftUIViews.Tests).
/// </summary>
public sealed class NativeImportContentWidthContractTests
{
    [Fact]
    public void AnOpenImportPageTakesTheNewWidthsColumnsAtEveryWidthChange()
    {
        var scene = Source("App/ApplicationScene.cs");
        var viewport = scene[scene.IndexOf("private void ViewportChanged(", StringComparison.Ordinal)
            ..scene.IndexOf("private static SwiftView? FindFocusedInput(", StringComparison.Ordinal)];
        // At every width change, not only at the 768-point breakpoint.
        var everyWidth = viewport[..viewport.IndexOf("if (crossedDesktopBreakpoint)", StringComparison.Ordinal)];
        Assert.Contains("if (_importContentSlot is not null)\n"
            + "            Features.Import.ImportContentView.ViewportChanged(_importContentSlot, _style);", everyWidth);

        var view = Source("Features/Import/ImportContentView.cs");
        // One rule for each grid, shared by the build and by the open page.
        Assert.Contains("internal static int TypeColumns(double width) => width < 520 ? 2 : 4;", view);
        Assert.Contains("internal static int FilterColumns(double width) => width < 520 ? 3 : 5;", view);
        Assert.Equal(2, view.Split("< 520").Length - 1);
        Assert.Contains("Views.LazyVGrid(TypeColumns(style.ViewportWidth), buttons)", view);
        Assert.Contains("Views.LazyVGrid(FilterColumns(style.ViewportWidth), pills.ToArray())", view);
        // The open page finds its grids by id: the gate's and the chooser's type buttons, the filter.
        Assert.Contains(".WithAccessibilityIdentifier($\"{idPrefix}.types\");", view);
        Assert.Contains("internal const string GateTypesId = \"native.import.content.autodetect.types\";", view);
        Assert.Contains("internal const string ChooserTypesId = \"native.import.content.chooser.types\";", view);
        Assert.Contains("TypeButtons(import, state, style, text, \"native.import.content.autodetect\")", view);
        Assert.Contains("TypeButtons(import, state, style, text, \"native.import.content.chooser\")", view);
        Assert.Contains("case GateTypesId or ChooserTypesId:\n"
            + "                    Set(view, TypeColumns(width));", view);
        Assert.Contains("case FilterId:\n"
            + "                    Set(view, FilterColumns(width));", view);
    }

    private static string RepositoryPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "..", ".."));

    private static string Source(string relativePath) =>
        File.ReadAllText(Path.Combine(RepositoryPath, "src", "SentenceStudio.Native.iOS", relativePath));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
