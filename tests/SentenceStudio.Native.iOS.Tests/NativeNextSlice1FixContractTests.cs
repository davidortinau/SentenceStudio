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
    public void SettingsPages_UseTheSourcePageContainerIds()
    {
        var pages = Source("Next/SettingsPagesComponents.cs");
        Assert.Contains("ScreenId = \"native.settings.screen\"", pages);
        Assert.Contains("FormId = \"native.settings.form\"", pages);
        Assert.Contains("}, \"native.settings.about\");", pages);
        Assert.DoesNotContain("native.settings.learning-mode.screen", pages);
        Assert.DoesNotContain("native.settings.about.screen", pages);
        var appearance = Source("Next/AppearanceComponent.cs");
        Assert.Contains("NextFormPage.Screen(new Form(NextFormPage.FormId)", appearance);
        Assert.DoesNotContain("native.settings.appearance.form", appearance);
        Assert.Contains("NextFormPage.Screen(new Form(NextFormPage.FormId)", Source("Next/SamSettingsComponent.cs"));
        var app = Source("Next/NextAppComponent.cs");
        Assert.Contains("NextFormPage.Screen(new Form(\"native.settings.sidebar.form\")", app);
        Assert.Contains("}, \"native.settings.sidebar\"),", app);
        Assert.Contains("}, \"native.app.root\");", Source("Next/SignInComponent.cs"));
        // Source NoticesView.cs:51: the alert's ID is the text's ID.
        Assert.Contains("style.AlertPanel(key + \".alert\", [style.Text(key, message,",
            Source("Next/NoticesComponent.cs"));
    }

    [Fact]
    public void Settings_RestoresTheSourceAccessibleNames()
    {
        var appearance = Source("Next/AppearanceComponent.cs");
        Assert.Contains("AccessibilityText = text(\"Settings_ModeLabel\")", appearance);
        Assert.Contains("Title = string.Empty, AccessibilityText = percent", appearance);
        Assert.Contains("string.Format(CultureInfo.CurrentCulture, text(\"Selected\"), label) : label", appearance);
        Assert.Contains("AccessibilityText = text(\"LearningMode_Title\")",
            Source("Next/SettingsPagesComponents.cs"));
        var app = Source("Next/NextAppComponent.cs");
        Assert.Contains("AccessibilityText = ProfileRowName(name, pair, text(\"Nav_Profile\"))", app);
        var name = SourceSlice.From(app, "internal static string ProfileRowName(");
        Assert.Contains("if (name != profile)\n            parts.Add(profile);", name);
    }

    [Fact]
    public void SettingsBack_ClosesOnlyThePage_SoTheSavedNoticeStays()
    {
        var controller = Source("Next/NextApplicationController.cs");
        var close = SourceSlice.Between(controller, "internal void CloseSettingsPage()", "internal void SelectVoiceLanguage(");
        Assert.Contains("CloseSettingsPages(force: false);", close);
        Assert.Contains("SettingsPage = null;", close);
        Assert.DoesNotContain("CloseSettings();", close);
        Assert.Contains("_controller.CloseSettingsPage();", Source("Next/NextAppComponent.cs"));
    }

    [Fact]
    public void SecretField_KeepsThePlaceholderAtTheFieldStart()
    {
        var parts = Source("Next/AccountComponents.cs");
        var secret = SourceSlice.Between(parts, "internal static LabeledContent SecretField(", "internal static LabeledContent Field(");
        Assert.DoesNotContain("TextAlignment", secret);
    }

    [Fact]
    public void AccountFields_AreNamedByTheirLabel()
    {
        // Source NativeForm.cs:36-38 and SignInView.cs:139: each field is named by its label.
        var parts = Source("Next/AccountComponents.cs");
        var secret = SourceSlice.Between(parts, "internal static LabeledContent SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(secret, "new SecureField(id)", "new LabeledContent("));
        var field = SourceSlice.From(parts, "internal static LabeledContent Field(");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(field, "new TextField(id)", "}],"));
        var pages = Source("Next/SettingsPagesComponents.cs");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(pages, "private static LabeledContent DisabledSecret(", "internal static Section SignOut("));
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
