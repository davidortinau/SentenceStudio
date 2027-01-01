using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>The start and the tabs' introductions as the iOS head draws them (docs/moeum.md, "Milestone 7").</summary>
public sealed class NativeStartContractTests
{
    [Fact]
    public void TheTabs_OpenOnlyForSomebodyTheStartIsDoneWith()
    {
        Assert.Contains("&& _startDoneFor == owner;", SourceSlice.FromTo(Source("App/AppController.cs"), "internal bool HasAuthenticatedShell", "internal bool CanAuthenticate"));
        var follow = SourceSlice.Between(Source("App/AppController.Start.cs"), "private async Task FollowStartAsync()", "private void OnStartChanged()");
        // Every launch and every sign-in asks the start first, and Study is only marked open after the shared presenter agreed.
        Assert.Contains("_start.EnterAsync(owner,", follow);
        var done = SourceSlice.Between(follow, "if (await _auth.CompleteStartAsync(_lifetime.Token))", "_startDoneFor = owner;");
        // They open in this learner's language, whoever was signed in before.
        Assert.Contains("await RefreshProfileSummaryAsync();", done);
        SourceSlice.Between(Source("App/AppController.cs"), "await FollowStartAsync();\n            ShowSignInError();\n            await LoadDashboardIfNeededAsync();", "private void ReportFailure(");
    }

    [Fact]
    public void ThePage_TakesItsStepsAndTextsFromTheSharedStart()
    {
        var page = Source("Views/Account/StartComponent.cs");
        Assert.Contains("StartText.Screen(state, Text)", page);
        // The only texts of its own are buttons the other clients have under the same keys.
        Assert.Equal(["\"Common_Loading\"", "\"Levels_Question\"", "\"Nav_Logout\"", "\"Onboarding_Back\"", "\"Start_SignInOrCreate\""],
            System.Text.RegularExpressions.Regex.Matches(page, "(?<![A-Za-z])Text\\((\"[^\"]+\")\\)").Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));
        // A tapped word never waits for another action, and none is lost while one runs.
        Assert.DoesNotContain("IsBusy", SourceSlice.Between(Source("App/AppController.Start.cs"), "internal void UseStart(", "private void OpenTabsIfStarted()"));
    }

    [Fact]
    public void OnAnOpenedDuo_TheSystemPlacesTheHalvesAndBack()
    {
        var page = Source("Views/Account/StartComponent.cs");
        Assert.Contains("new ArrangementView(Prefix + \".book\")", page);
        Assert.Contains("new ToolbarItem(Prefix + \".back.item\")", page);
    }

    [Fact]
    public void TheMountainsViews_AreOutsideThePageThatIsHeld()
    {
        // A system segmented control gets no touch under the hold, while an accessibility action still changes it.
        var mountain = Source("Views/Library/MountainComponent.cs");
        Assert.DoesNotContain("new Picker", SourceSlice.Between(mountain, "private IEnumerable<Element> Content(", "private double RoomHeight("));
        Assert.Contains("[Views(browser)", SourceSlice.Between(mountain, "private Element WithViews(", "private Picker Views("));
    }

    [Theory]
    [InlineData("TabStudy")]
    [InlineData("TabLibrary")]
    [InlineData("TabSettings")]
    [InlineData("TabSam")]
    public void ATabsPicture_IsInTheAppAndUsed(string name)
    {
        Assert.Contains($"Image = \"{name}\"", Source("App/AppRootComponent.cs"));
        Assert.Contains("\"template\"", Source($"Resources/Assets.xcassets/{name}.imageset/Contents.json"));
        Assert.Contains("<path", Source($"Resources/Assets.xcassets/{name}.imageset/{name}.svg"));
    }

    [Fact]
    public void ADotFallsOnce_AndNotWithReducedMotion()
    {
        var pictures = Source("Views/Account/StartPictures.cs");
        Assert.Contains("if (dot.Falls && _isVisit && !NativeMotion.IsReduced)", pictures);
        Assert.Contains("_words.Render(\"start-frame\");", SourceSlice.Between(pictures, "private void OnFrame(", "private static string Layer("));
    }

    [Theory]
    [InlineData("NativeAccess.Email")]
    [InlineData("NativeAccess.Password")]
    [InlineData("NativeAccess.RememberMe")]
    [InlineData("NativeAccess.SignIn")]
    [InlineData("\"native.auth.forgot\"")]
    [InlineData("\"native.auth.register\"")]
    [InlineData("\"native.register.email\"")]
    [InlineData("\"native.register.password\"")]
    [InlineData("\"native.register.confirm-password\"")]
    [InlineData("\"native.register.submit\"")]
    [InlineData("\"native.register.sign-in\"")]
    [InlineData("\"native.register.go-to-sign-in\"")]
    [InlineData("\"native.forgot.email\"")]
    [InlineData("\"native.forgot.submit\"")]
    [InlineData("\"native.forgot.back\"")]
    public void TheAccountForms_KeepTheirIds(string id) => Assert.Contains(id, Source("Views/Account/AccountForms.cs"));

    [Fact]
    public void AnAccountField_IsNamedByItsLabel_AndShowClosesTheKeyboard()
    {
        var forms = Source("Views/Account/AccountForms.cs");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(forms, "new TextField(id)", "private static Element Secret("));
        Assert.Contains("AccessibilityText = label,", SourceSlice.FromTo(forms, "new SecureField(id)", ".Font(FieldFont(style))"));
        foreach (var toggle in new[] { "ToggleRegisterPassword()", "ToggleRegisterConfirm()" })
            Assert.Contains("FocusedSecret = null;", SourceSlice.FromTo(Source("App/AppController.Account.cs"), toggle, "Publish();"));
        Assert.Contains("FocusedSecret = null;", SourceSlice.FromTo(Source("App/AppController.cs"), "TogglePassword()", "Publish();"));
    }

    [Fact]
    public void RegisteringTellsTheStart_BeforeItAndWhenItIsRefused()
    {
        var register = SourceSlice.Between(Source("App/AppController.Account.cs"), "internal void Register()", "internal void RequestRecovery()");
        SourceSlice.Between(register, "_start!.RegisteringAsync(email", "_auth!.RegisterAsync(email");
        Assert.Contains("_start.NotRegisteredAsync(", SourceSlice.From(register, "default:"));
        Assert.Contains("StartDefaults.NameFor(null, email)", register);
    }

    [Theory]
    [InlineData("Views/Dashboard/StudyBoardComponent.cs", "Study")]
    [InlineData("App/AppRootComponent.cs", "Library")]
    [InlineData("Views/Library/MountainComponent.cs", "Library")]
    [InlineData("App/AppRootComponent.cs", "Settings")]
    [InlineData("Views/Sam/SamComponent.cs", "Sam")]
    public void ATabsIntroduction_StandsInItsPage(string file, string tab) =>
        Assert.Matches($"AppIntroduction\\.(Card|Row)\\([^;]*IntroducedTab\\.{tab}", Source(file));

    [Fact]
    public void WithoutAConnection_TheFormAndTheWaitStay_AndTryAgainAsksTheServer()
    {
        var start = Source("App/AppController.Start.cs");
        Assert.Contains("NativeServerReachability>()?.Forget();", SourceSlice.Between(start, "internal void RetryStart()", "private void ForgetStartOfOwner()"));
        // A session that cannot be confirmed stays on "Try again" and is not asked about without end.
        Assert.Contains("_couldNotOpen = Auth.UserId == owner;", start);
        Assert.Contains("if (!IsBusy && !_couldNotOpen &&", start);
        var controller = Source("App/AppController.cs");
        Assert.Contains("ShowSignInError();", SourceSlice.From(controller, "private void ReportFailure("));
        // At the end of every action, and with a start to go back to when the launch itself failed.
        Assert.Contains("await FollowStartAsync();\n            ShowSignInError();", controller);
        SourceSlice.Between(SourceSlice.From(controller, "Auth = await _auth.RestoreAsync(_lifetime.Token);\n            }"), "ReportFailure(ex);", "await FollowStartAsync();");
        Assert.Contains("_showsForm = false;\n                ShowSignInError();", SourceSlice.Between(controller, "if (failed)", "finally"));
        Assert.Contains("ClearSignInError();", SourceSlice.Between(start, "internal void BackInStart()", "internal void RetryStart()"));
        SourceSlice.Between(start, "await ApplyAccountLanguageAsync(owner);", "await _start.EnterAsync(owner,");
        Assert.Contains("controller.OpenRegister, controller.OffersRegister)", Source("Views/Account/AccountForms.cs"));
        // Connections from before airplane mode are not waited on.
        var shell = Source("App/AppController.Shell.cs");
        SourceSlice.Between(SourceSlice.From(shell, "internal void OnScenePhaseChanged("), "_connections?.Renew();", "if (!_awayFromForeground)\n            return;");
        Assert.Contains("ConnectivityChanged += OnConnectivityChanged;", shell);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS", relative)).Replace("\r\n", "\n");

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
