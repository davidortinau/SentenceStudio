using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

// Issue 537: with the Sam panel beside the page an iPad is still a regular width, so the Settings
// split view stayed two columns in what was left and drew its sidebar about 200 points wide,
// rows cut to "...". The split view now collapses to the one-column list by the width it has.
public sealed class SettingsSplitCollapseTests
{
    [Fact]
    public void SettingsSplitCollapsesByTheWidthItHasNotTheWindowsSizeClass()
    {
        var scene = Source("App/ApplicationScene.Settings.cs");
        Assert.Contains("_settingsSplit.WithSplitCollapsedBelowWidth(SettingsView.TwoColumnMinimumWidth);", scene);
        Assert.Contains("min: SettingsView.SidebarMinimumWidth", scene);
        // The width at which two columns still give the sidebar its minimum and a page 360 points.
        var view = Source("Features/Settings/SettingsView.cs");
        Assert.Contains("internal const double SidebarMinimumWidth = 280;", view);
        Assert.Contains("TwoColumnMinimumWidth = SidebarMinimumWidth + 360;", view);
    }

    private static string Source(string name) =>
        File.ReadAllText(Path.Combine(Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS")), name));

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
