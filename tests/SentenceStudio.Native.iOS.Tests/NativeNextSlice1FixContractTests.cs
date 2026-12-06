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
        Assert.Contains("Title = percent, AccessibilityText = percent", appearance);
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
        // Next .25 reads the Slider name once (AccessibilityText, else Title).
        Assert.Contains("Title = duration, AccessibilityText = duration", quiz);
    }

    [Fact]
    public void Dashboard_RestoresTheSourceIdsAndNames()
    {
        var sections = Source("Next/DashboardSections.cs");
        Assert.Contains("style.Text(\"native.plan.streak\"", sections);
        var progress = SourceSlice.From(sections, "NextStyle.Bar(\"native.plan.progress.track\"");
        Assert.Contains("8, completion: true, Text(\"Dashboard_TodaysProgress\")", progress);
        Assert.Contains("AccessibilityText = NativeDashboardCardAccessibility.Label(name, metadata,", sections);
        var insight = Source("Next/DashboardChooseOwn.cs");
        Assert.Contains("AccessibilityText = Text(\"Dashboard_TodaysInsight\") + \", \"", insight);
    }

    [Fact]
    public void ProgressBars_UseTheSourceHeightTintAndTrack()
    {
        // Source SourceUiStyle.cs:590-597: Success for completion else Primary, on the progress track.
        var style = Source("Next/NextStyle.cs");
        var bar = SourceSlice.From(style, "internal static Progress Bar(");
        Assert.Contains("completion ? NextRoles.Success : NextRoles.Primary", bar);
        Assert.Contains("TrackLight = NextRoles.Track,", bar);
        Assert.Contains("Height = height,", bar);
        // Source PlanCardView.cs:42-49: a started card shows its minutes on a 4 pt bar.
        Assert.Contains("NextStyle.Bar($\"native.plan.card.progress.{card.Id}\"", Source("Next/DashboardSections.cs"));
        Assert.Contains("NextStyle.Bar(\"native.quiz.auto-advance.progress\"", Source("Next/QuizComponent.cs"));
        foreach (var file in new[] { "DashboardSections.cs", "DashboardStatistics.cs", "QuizComponent.cs",
            "ConversationComponent.cs", "SamComponent.cs", "ReadingComponent.cs" })
        {
            Assert.DoesNotContain("Waits for Next runtime: a track", Source("Next/" + file));
            Assert.DoesNotContain("Waits for Next runtime: Progress.Height", Source("Next/" + file));
        }
    }

    [Fact]
    public void SourceSwitchesAndMenus_UseThePrimaryTint()
    {
        // Source NativeForm.cs:83-88, 104-121, 169-174 (Choice and Switch) and QuizSettingsView.cs:31,48.
        var signIn = SourceSlice.From(Source("Next/SignInComponent.cs"), "new Toggle(NativeAccess.RememberMe)");
        Assert.Contains("TintLight = NextRoles.Primary,", SourceSlice.Between(signIn, "{", "Changed ="));
        var quiz = Source("Next/QuizSettingsComponent.cs");
        foreach (var start in new[] { "new Picker(\"native.settings.quiz.voice-language\")",
            "new Picker(\"native.settings.quiz.voice\")", "private Toggle Switch(" })
            Assert.Contains("TintLight = NextRoles.Primary,", SourceSlice.Between(SourceSlice.From(quiz, start), "{", "Changed ="));
        // Source QuizSettingsView.cs:58-68: the segmented direction picker has no tint.
        var direction = SourceSlice.From(quiz, "new Picker(\"native.settings.quiz.direction\")");
        Assert.DoesNotContain("TintLight", SourceSlice.Between(direction, "{", "Changed ="));
    }

    [Fact]
    public void SettingsFeedback_ShowsOnlyOnVoiceQuiz()
    {
        // Source SettingsView.cs:267-277: only the Voice & Quiz page shows the saved feedback.
        var appearance = Source("Next/AppearanceComponent.cs");
        Assert.DoesNotContain("FeedbackKey", appearance);
        Assert.DoesNotContain("native.settings.appearance.feedback", appearance);
        Assert.Contains("native.settings.quiz.feedback", Source("Next/QuizSettingsComponent.cs"));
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

    [Fact]
    public void SignInSubmit_IsPrimaryTintedWithAnOnPrimaryLabel()
    {
        var style = Source("Next/NextStyle.cs");
        var prominent = SourceSlice.Between(style, "internal static ActionButton Prominent(", "internal const string SourceImageScale");
        Assert.Contains("Style = \"borderedProminent\",", prominent);
        Assert.Contains("TintLight = NextRoles.Primary,", prominent);
        Assert.Contains("ForegroundLight = NextRoles.OnPrimary,", prominent);
        Assert.Contains("ForegroundDark = NextRoles.OnPrimary,", prominent);
        Assert.Contains("IsEnabled = enabled,", prominent);
        // R8-19 (Captain-approved deviation): Sign In is a full-width theme Primary button that keeps
        // the Primary fill when disabled; the other Prominent callers keep the source style.
        var signIn = Source("Next/SignInComponent.cs");
        Assert.DoesNotContain("NextStyle.Prominent(NativeAccess.SignIn,", signIn);
        Assert.Contains("style.Button(NativeAccess.SignIn,", signIn);
        Assert.Contains("NextButtonRole.Primary, controller.CanSignIn, fullWidth: true)", signIn);
        var button = SourceSlice.Between(style, "internal ActionButton Button(", "internal const double InputLineHeight");
        Assert.Contains("NextButtonRole.Primary => appearance.Primary,", button);
        Assert.Contains("NextButtonRole.Primary => appearance.OnPrimary,", button);
        Assert.Contains("DisabledOpacity = 0.65,", button);
    }

    [Fact]
    public void ShowHidePassword_ClosesTheKeyboard()
    {
        var controller = Source("Next/NextApplicationController.cs");
        Assert.Contains("FocusedSecret = null;", SourceSlice.FromTo(controller, "TogglePassword()", "Publish();"));
        var account = Source("Next/NextApplicationController.Account.cs");
        Assert.Contains("FocusedSecret = null;", SourceSlice.FromTo(account, "ToggleRegisterPassword()", "Publish();"));
        Assert.Contains("FocusedSecret = null;", SourceSlice.FromTo(account, "ToggleRegisterConfirm()", "Publish();"));
        var secret = SourceSlice.Between(Source("Next/AccountComponents.cs"),
            "internal static LabeledContent SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("Focused = focused, FocusChanged = focusChanged,", secret);
        Assert.Contains("_controller.FocusedSecret == NativeAccess.Password", Source("Next/NextAppComponent.cs"));
    }

    [Fact]
    public void SourceImages_UseTheLargeImageScale()
    {
        var style = Source("Next/NextStyle.cs");
        Assert.DoesNotContain("SourceImageSize", style);
        Assert.Contains("internal const string SourceImageScale = \"large\";", style);
        Assert.Contains("ImageScale = SourceImageScale,", style);
        var parts = Source("Next/AccountComponents.cs");
        Assert.Contains("\"translate\", NextRoles.Text, imageScale: NextStyle.SourceImageScale)", parts);
        Assert.Contains("imageScale: NextStyle.SourceImageScale)", SourceSlice.Between(parts,
            "internal static LabeledContent SecretField(", "internal static LabeledContent Field("));
        Assert.DoesNotContain("SourceImageSize", Source("Next/DashboardStatistics.cs"));
    }

    [Fact]
    public void TabBar_MinimizesOnScrollDownOnPhoneOnly()
    {
        var app = Source("Next/NextAppComponent.cs");
        Assert.Contains("MinimizeBehavior = NativeDeviceIdiom.IsPhone ? \"onScrollDown\" : NextDefaults.TabsMinimizeBehavior,", app);
        Assert.DoesNotContain("MinimizeBehavior = \"onScrollDown\",", app);
    }

    [Fact]
    public void AppearanceScaleEnds_HaveNoSpacer()
    {
        var appearance = Source("Next/AppearanceComponent.cs");
        var ends = SourceSlice.Between(appearance, "\"native.settings.scale.min\"", "\"native.settings.scale.max\"");
        Assert.DoesNotContain("new Spacer(", ends);
        Assert.Contains("new Surface(\"native.settings.scale.max.frame\")", ends);
        Assert.Contains("FrameAlignment = \"trailing\",", ends);
    }

    [Theory]
    [InlineData("Next/AccountComponents.cs", "\"native.register.go-to-sign-in\"")]
    [InlineData("Next/AccountComponents.cs", "\"native.register.submit\"")]
    [InlineData("Next/AccountComponents.cs", "\"native.forgot.submit\"")]
    [InlineData("Next/OnboardingComponent.cs", "Prominent(\"native.onboarding.start\"")]
    [InlineData("Next/OnboardingComponent.cs", "Prominent(\"native.onboarding.finish.starter\"")]
    [InlineData("Next/OnboardingComponent.cs", "Prominent(\"native.onboarding.next\"")]
    [InlineData("Next/ReadinessComponent.cs", "Prominent(\"native.auth.sync.retry\"")]
    [InlineData("Next/SamSettingsComponent.cs", "Prominent(id,")]
    [InlineData("Next/VocabularyDuplicatesComponent.cs", "Prominent(Prefix + \".mergeall\"")]
    [InlineData("Next/VocabularyWordComponent.cs", "Prominent(id + \".keep\"")]
    [InlineData("Next/VocabularyWordComponent.cs", "Prominent(id + \".save\"")]
    public void SourceProminentButtons_UseTheOnPrimaryLabel(string file, string marker)
    {
        var source = Source(file);
        Assert.DoesNotContain("Style = \"borderedProminent\"", source);
        var at = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at > 0, $"{marker} not found in {file}");
        Assert.Contains("NextStyle.Prominent(", source[Math.Max(0, at - 60)..(at + marker.Length)]);
    }

    [Theory]
    [InlineData("Next/MinimalPairsComponents.cs", "style.Button(NativeMinimalPairsAccess.CheckAnswer,")]
    [InlineData("Next/MinimalPairsComponents.cs", "style.Button(NativeMinimalPairsAccess.Done,")]
    [InlineData("Next/VocabularyListComponent.cs", "style.Button(Prefix + \".empty.add\",")]
    public void SourcePrimaryButtons_UseTheBootstrapButton(string file, string marker)
    {
        var source = Source(file);
        Assert.DoesNotContain("Style = \"borderedProminent\"", source);
        Assert.Contains(marker, source);
    }

    [Fact]
    public void InlineMessage_DrawsTheSourceFullFormByDefault()
    {
        var style = Source("Next/NextStyle.cs");
        Assert.Contains("Func<string, string> localized, bool compact = false)", style);
        Assert.Contains("NativeMessageKind.Error, Text);", SourceSlice.FromTo(Source("Next/NextActivityParts.cs"),
            "style.InlineMessage(id, message,", "\n"));
        Assert.Contains("Spacing = compact ? 8 : 12,", style);
        Assert.Contains("compact ? SourceTextRole.Body2 : SourceTextRole.Body1", style);
    }

    [Theory]
    [InlineData("Next/SignInComponent.cs")]
    [InlineData("Next/ReadinessComponent.cs")]
    [InlineData("Next/QuizSettingsComponent.cs")]
    [InlineData("Next/YouTubeImportComponent.cs")]
    [InlineData("Next/ClozeComponent.cs")]
    [InlineData("Next/DashboardChooseOwn.cs")]
    [InlineData("Next/VocabularyMatchingComponent.cs")]
    [InlineData("Next/RecentLookupsComponent.cs")]
    [InlineData("Next/NextActivityParts.cs", "rows.Add(style.InlineMessage(")]
    public void SourceCompactNotices_PassCompact(string file, string marker = "InlineMessage(")
    {
        var source = Source(file);
        var at = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at > 0, $"No InlineMessage in {file}");
        var call = source[at..source.IndexOf(';', at)];
        Assert.Contains("compact: true", call);
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
