using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Slice 7: Sam on the Next head. Source contracts for the fourth tab, the panel sheet, the
/// settings row, and the shared presenter wiring (source App/ApplicationScene.cs:302-307,
/// App/ApplicationScene.Sam.cs:129-160, Features/Settings/SettingsView.cs).
/// </summary>
public sealed class NextSamContractTests
{
    [Fact]
    public void SamSlotIsTheFourthTab_WithTheSourceSymbolRoleAndHiddenRule()
    {
        var app = Source("Next/NextAppComponent.cs");
        var shell = SourceSlice.Between(app, "private Alert Shell()", "private NavigationStack StudyStack()");
        var study = shell.IndexOf("NextApplicationController.StudyTab", StringComparison.Ordinal);
        var library = shell.IndexOf("NextApplicationController.LibraryTab", StringComparison.Ordinal);
        var settings = shell.IndexOf("NextApplicationController.SettingsTab", StringComparison.Ordinal);
        var sam = shell.IndexOf("NextApplicationController.SamTab", StringComparison.Ordinal);
        Assert.True(study < library && library < settings && settings < sam);
        var samTab = shell[sam..];
        Assert.Contains("Symbol = \"bubble.left.and.bubble.right.fill\"", samTab);
        Assert.Contains("Role = \"search\"", samTab);
        Assert.Contains("Hidden = !_controller.IsSamSlotShown", samTab);
        Assert.Contains("Title = _controller.SamPersona", samTab);
    }

    [Fact]
    public void SamTabTap_OpensThePanelAndKeepsTheCurrentTab()
    {
        var shell = Source("Next/NextApplicationController.Shell.cs");
        var select = SourceSlice.From(shell, "internal void SelectTab(");
        Assert.Contains("if (tab == SamTab)", select);
        Assert.Contains("OpenSamFromTab();", select);
    }

    [Fact]
    public void SamSheet_KeepsItsKeysAndClosesOnlyForAUserDismiss()
    {
        var app = Source("Next/NextAppComponent.cs");
        var shell = SourceSlice.Between(app, "private Alert Shell()", "private NavigationStack StudyStack()");
        Assert.Contains("new Sheet(\"native.sam.sheet\")", shell);
        Assert.Contains("new Alert(\"native.tab.sam.unavailable\")", shell);
        Assert.Contains("if (!NextPresentation.ByApp(reason) && _controller.SamState.IsOpen)", shell);
        // Source SamDetent: compact 0.6, expanded full height.
        Assert.Contains("NativeSamPanelSize.Compact ? \"fraction:0.6\" : \"large\"", shell);
    }

    [Fact]
    public void CoachSettingsRow_SitsBeforeAbout_AndOpensTheCoachPage()
    {
        var app = Source("Next/NextAppComponent.cs");
        var coach = app.IndexOf(".. CoachSection(),", StringComparison.Ordinal);
        var about = app.IndexOf("new Section(\"native.settings.about.section\")", StringComparison.Ordinal);
        Assert.True(coach > 0 && coach < about);
        Assert.Contains("\"native.settings.row.coach\"", app);
        Assert.Contains("_controller.OpenSamSettings", app);
        Assert.Contains("NativeSettingsPage.Coach => [new ComponentHost(\"native.settings.coach.host\", _samSettings)]", app);
    }

    [Fact]
    public void SamUsesTheSharedPresenter_AndForgetsTheAccountOnSignOut()
    {
        var sam = Source("Next/NextApplicationController.Sam.cs");
        Assert.Contains("GetRequiredService<NativeSamPresenter>()", sam);
        Assert.DoesNotContain("Features.Sam", sam);
        var controller = Source("Next/NextApplicationController.cs");
        Assert.Contains("ClearSamForAccountBoundary();", controller);
        Assert.Contains("ReleaseSam();", controller);
    }

    [Fact]
    public void SamDestructiveActions_UseTheDangerButtonTint()
    {
        var settings = Source("Next/SamSettingsComponent.cs");
        Assert.Contains("DangerButtonFill", settings);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
