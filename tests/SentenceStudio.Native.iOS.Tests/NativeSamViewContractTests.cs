using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Slice 7: Sam on the Next head. Source contracts for the fourth tab, the panel sheet, the
/// settings row, and the shared presenter wiring (source App/ApplicationScene.cs:302-307,
/// App/ApplicationScene.Sam.cs:129-160, Features/Settings/SettingsView.cs).
/// </summary>
public sealed class NativeSamViewContractTests
{
    [Fact]
    public void SamSlotIsTheFourthTab_WithTheSourceSymbolRoleAndHiddenRule()
    {
        var app = Source("App/AppRootComponent.cs");
        var shell = SourceSlice.Between(app, "private Element Shell()", "private NavigationStack StudyStack()");
        var study = shell.IndexOf("AppController.StudyTab", StringComparison.Ordinal);
        var library = shell.IndexOf("AppController.LibraryTab", StringComparison.Ordinal);
        var settings = shell.IndexOf("AppController.SettingsTab", StringComparison.Ordinal);
        var sam = shell.IndexOf("AppController.SamTab", StringComparison.Ordinal);
        Assert.True(study < library && library < settings && settings < sam);
        var samTab = shell[sam..];
        Assert.Contains("Symbol = \"bubble.left.and.bubble.right.fill\"", samTab);
        Assert.Contains("Role = \"search\"", samTab);
        Assert.Contains("Hidden = !_controller.IsSamSlotShown", samTab);
        Assert.Contains("Title = _controller.SamPersona", samTab);
        // Source ApplicationScene.Sam:141: the unread notices badge (0 hides it).
        Assert.Contains("BadgeCount = _controller.NoticeUnread", samTab);
    }

    [Fact]
    public void BlockingOverlay_WrapsTheApp_AndCancelClosesTheSlotCheck()
    {
        var app = Source("App/AppRootComponent.cs");
        var shell = SourceSlice.Between(app, "private Element Shell()", "private NavigationStack StudyStack()");
        var overlay = SourceSlice.From(shell, "new AppBlockingOverlay(\"native.starter.blocking-overlay\")");
        Assert.Contains("IsPresented = _controller.IsBlockingOverlayPresented", overlay);
        Assert.Contains("CancelIdentifier = \"native.tab.sam.checking.cancel\"", overlay);
        Assert.Contains("Cancelled = _ => _controller.CancelSamSlotCheck()", overlay);
        Assert.Contains("Children = [notice]", overlay);
        var sam = Source("App/AppController.Sam.cs");
        Assert.Contains("internal void CancelSamSlotCheck()", sam);
    }

    [Fact]
    public void SamTabTap_OpensThePanelAndKeepsTheCurrentTab()
    {
        var shell = Source("App/AppController.Shell.cs");
        var select = SourceSlice.From(shell, "internal void SelectTab(");
        Assert.Contains("if (tab == SamTab)", select);
        Assert.Contains("OpenSamFromTab();", select);
    }

    [Fact]
    public void SamSheet_KeepsItsKeysAndClosesOnlyForAUserDismiss()
    {
        var app = Source("App/AppRootComponent.cs");
        var shell = SourceSlice.Between(app, "private Element Shell()", "private NavigationStack StudyStack()");
        Assert.Contains("new Sheet(\"native.sam.sheet\")", shell);
        Assert.Contains("new Alert(\"native.tab.sam.unavailable\")", shell);
        Assert.Contains("if (DismissReason.ByApp(reason))", shell);
        Assert.Contains("if (_controller.SamState.IsOpen)", shell);
        Assert.Contains("else if (_controller.IsNoticesAlonePresented)", shell);
        // The notifications alone share Sam's sheet (source UpdateNoticesAlone).
        Assert.Contains("new ComponentHost(\"native.notices.alone.host\", _noticesAlone)", shell);
        // Source SamDetent: compact 0.6, expanded full height.
        Assert.Contains("NativeSamPanelSize.Compact ? \"fraction:0.6\" : \"large\"", shell);
    }

    [Fact]
    public void CoachSettingsRow_SitsBeforeAbout_AndOpensTheCoachPage()
    {
        var app = Source("App/AppRootComponent.cs");
        var coach = app.IndexOf(".. CoachSection(),", StringComparison.Ordinal);
        var about = app.IndexOf("new Section(\"native.settings.about.section\")", StringComparison.Ordinal);
        Assert.True(coach > 0 && coach < about);
        Assert.Contains("\"native.settings.row.coach\"", app);
        Assert.Contains("_controller.OpenSamSettings", app);
        // The Settings split view shows the open page in its detail column.
        Assert.Contains("NativeSettingsPage.Coach => new ComponentHost(\"native.settings.coach.host\", _samSettings)", app);
    }

    [Fact]
    public void SamUsesTheSharedPresenter_AndForgetsTheAccountOnSignOut()
    {
        var sam = Source("App/AppController.Sam.cs");
        Assert.Contains("GetRequiredService<NativeSamPresenter>()", sam);
        Assert.DoesNotContain("Features.Sam", sam);
        var controller = Source("App/AppController.cs");
        Assert.Contains("ClearSamForAccountBoundary();", controller);
        Assert.Contains("ReleaseSam();", controller);
    }

    [Fact]
    public void SamDestructiveActions_UseTheReleasedDangerColors()
    {
        var settings = Source("Views/Settings/SamSettingsComponent.cs");
        // Released SamSettingsView.Danger (SamSettingsView.cs:227-230): Danger tint and Danger label.
        var row = SourceSlice.Between(settings, "private static ActionButton Destructive(", "private static ActionButton Confirm(");
        Assert.Contains("TintLight = AppColors.Danger.Light,", row);
        Assert.Contains("ForegroundLight = AppColors.Danger.Light,", row);
        // Released NativeForm.Destructive (NativeForm.cs:161-167): a prominent Danger fill; its label is the one for that fill.
        Assert.Contains("AppStyle.Prominent(id, title, true, action, AppColors.Danger, \"destructive\", AppColors.ProminentDangerText)", settings);
        Assert.Contains("Confirm(\"native.sam.settings.delete.confirm\"", settings);
        Assert.Contains("Confirm(\"native.sam.memory.forgetall.confirm\"", settings);
        Assert.DoesNotContain("DangerButtonFill", settings);
    }

    [Fact]
    public void AWordRowFromSam_OpensTheLibraryEditorOverARunningQuizOrActivity()
    {
        // Issue 755: each tab keeps its own page, so the Study tab's quiz or activity stays as it
        // was while the Library tab opens the word. Only another page over the browser blocks it.
        var sam = Source("App/AppController.Sam.cs");
        var handler = SourceSlice.Between(sam, "private void OnSamWordRequested", "private void ClearSamForAccountBoundary");
        var guard = SourceSlice.Between(handler, "if (", "ReportWordOpenBlockedByScreen");
        Assert.DoesNotContain("IsQuizOpen", guard);
        Assert.DoesNotContain("IsActivityOpen", guard);
        Assert.Contains("SelectedTab = LibraryTab", handler);
        Assert.DoesNotContain("LeaveQuiz", handler);
        Assert.DoesNotContain("LeaveActivity", handler);
    }

    [Fact]
    public void AWordRowWithItsAnswerLeftOut_SaysThatOpeningItShowsTheAnswer()
    {
        // Issue 755: asked to open the word a quiz is hiding, the server sends its row without
        // the meaning (VocabularyWordDetailTool.HiddenAnswerRow); the row must not draw a blank.
        var rows = SourceSlice.Between(Source("Views/Sam/SamComponent.cs"), "native.sam.words.{index}.{i}", "return new Surface($\"native.sam.words.{index}\")");
        Assert.Contains("string.IsNullOrEmpty(row.NativeTerm) ? Text(\"Coach_WordList_AnswerHidden\")", rows);
        Assert.Contains("string.IsNullOrEmpty(row.TargetTerm) ? Text(\"Coach_WordList_Word\")", rows);
        Assert.Contains("AccessibilityText = $\"{target}, {native}, {mastery}\"", rows);
        Assert.DoesNotContain("row.NativeTerm, TextRole", rows);
    }

    [Fact]
    public void SamSettingsButtonRows_StackWhenTheButtonsDoNotFitOneLine()
    {
        var settings = Source("Views/Settings/SamSettingsComponent.cs");
        var row = SourceSlice.Between(settings, "private static AppFitStack Row(", "private Section Coach(");
        Assert.Contains("new(id) { Spacing = 8, Children = buttons }", row);
        Assert.DoesNotContain("HStack", SourceSlice.Between(settings, "private static ActionButton Bordered(", "private Section Coach("));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
