using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Slice 1 review fixes on the Next head: the source automation IDs, accessible names and
/// enablement rules (source Features/Authentication/SignInView.cs, Features/Settings/SettingsView.cs,
/// Features/Dashboard, App/ApplicationScene.LaunchSurface).
/// </summary>
public sealed class NativeNextSlice1FixContractTests
{
    [Fact]
    public void SignIn_UsesTheLoadingRuleForFieldsNoticeAndSubmitTitle()
    {
        var signIn = Source("Next/SignInComponent.cs");
        Assert.Contains("\"native.auth.loading\"", signIn);
        Assert.Contains("var enabled = controller.CanAuthenticate && !busy;", signIn);
        Assert.Contains("busy || loading ? \"Login_SigningIn\"", signIn);
        var controller = Source("Next/NextApplicationController.cs");
        Assert.Contains("CanAuthenticate => _auth is not null && Auth.Phase != NativePhase.Loading", controller);
    }

    [Fact]
    public void SignIn_BrandKeepsTheSourceId_AndTheVisibilityButtonIsNamedByItsAction()
    {
        var parts = Source("Next/AccountComponents.cs");
        Assert.Contains("new(prefix + \".brand\")", parts);
        var secret = SourceSlice.Between(parts, "internal static LabeledContent SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("text(shown ? NativeText.HidePassword : NativeText.ShowPassword)", secret);
        Assert.Contains("IsEnabled = enabled,", SourceSlice.From(secret, "new Button(id + \".visibility\")"));
    }

    [Fact]
    public void Settings_RestoresTheSourceIds()
    {
        var app = Source("Next/NextAppComponent.cs");
        Assert.Contains("NavRow(\"native.settings.row.voice-quiz\"", app);
        Assert.DoesNotContain("\"native.shell.settings.voice-quiz\"", app);
        var quiz = Source("Next/QuizSettingsComponent.cs");
        Assert.Contains("new Surface(\"native.settings.screen\")", quiz);
        Assert.Contains("InlineMessage(\"native.settings.owner-unavailable\"", quiz);
    }

    [Fact]
    public void VoiceQuiz_NamesThePickerOnce_AndTheSliderOnce()
    {
        var quiz = Source("Next/QuizSettingsComponent.cs");
        Assert.Contains("AccessibilityText = text(\"Settings_PromptLanguageLabel\")", quiz);
        // The Next Slider adds its Title as a label too, so an empty Title avoids a doubled name.
        Assert.Contains("Title = string.Empty, AccessibilityText = duration", quiz);
    }

    [Fact]
    public void Dashboard_RestoresTheSourceIdsAndNames()
    {
        var sections = Source("Next/DashboardSections.cs");
        Assert.Contains("style.Text(\"native.plan.streak\"", sections);
        var progress = SourceSlice.From(sections, "new Progress(\"native.plan.progress.track\")");
        Assert.Contains("AccessibilityText = Text(\"Dashboard_TodaysProgress\")", progress);
        Assert.Contains("AccessibilityText = NativeDashboardCardAccessibility.Label(name, metadata,", sections);
        var insight = Source("Next/DashboardChooseOwn.cs");
        Assert.Contains("AccessibilityText = Text(\"Dashboard_TodaysInsight\") + \", \"", insight);
    }

    [Fact]
    public void SettingsRows_StayEnabled_AndOpenOnlyWhenLibraryNavigationIsNotBlocked()
    {
        var app = Source("Next/NextAppComponent.cs");
        var rows = SourceSlice.Between(app, "NavRow(\"native.settings.row.appearance\"", "NavRow(\"native.settings.row.about\"");
        Assert.DoesNotContain("enabled: !_controller.IsBusy", rows);
        var controller = Source("Next/NextApplicationController.cs");
        Assert.Contains("if (_disposed || IsLibraryNavigationBlocked)", controller);
    }

    [Fact]
    public void Launch_ShowsTheLaunchLogoOnTheLaunchBackground()
    {
        var app = Source("Next/NextAppComponent.cs");
        var launch = SourceSlice.From(app, "private static Surface LaunchSurface()");
        Assert.Contains("FillLight = LaunchBackgroundHex", launch);
        Assert.Contains("new ByteImage(\"native.launch.logo\")", launch);
        Assert.Contains("NextLaunchLogo.png", app);
        Assert.Contains("NextLaunchLogo.png", Source("SentenceStudio.Native.iOS.csproj"));
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
