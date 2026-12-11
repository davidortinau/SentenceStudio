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
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("text(shown ? NativeText.HidePassword : NativeText.ShowPassword)", secret);
        Assert.Contains("IsEnabled = enabled,", SourceSlice.From(secret, "new ActionButton(id + \".visibility\")"));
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
        Assert.Contains("}, \"native.settings.about\"));", pages);
        Assert.DoesNotContain("native.settings.learning-mode.screen", pages);
        Assert.DoesNotContain("native.settings.about.screen", pages);
        var appearance = Source("Next/AppearanceComponent.cs");
        Assert.Contains("NextFormPage.Screen(new Form(NextFormPage.FormId)", appearance);
        Assert.DoesNotContain("native.settings.appearance.form", appearance);
        Assert.Contains("NextFormPage.Screen(new Form(NextFormPage.FormId)", Source("Next/SamSettingsComponent.cs"));
        var app = Source("Next/NextAppComponent.cs");
        Assert.Contains("NextFormPage.Screen(new Form(\"native.settings.sidebar.form\")", app);
        Assert.Contains("}, \"native.settings.sidebar\"),", app);
        var signIn = Source("Next/SignInComponent.cs");
        Assert.Contains("Children = sections.ToArray() }, \"native.app.root\", iosScreen: true));", signIn);
        Assert.Contains("MessageToast(\"native.auth.toast\", controller.AccountToast,", signIn);
        // A Form-level OnTapGesture takes the row buttons' taps (Create one did nothing).
        Assert.DoesNotContain("ClearsFocus", signIn);
        // Source NoticesView.cs:51: the alert's ID is the text's ID.
        Assert.Contains("style.AlertPanel(key + \".alert\", [style.Text(key, message,",
            Source("Next/NoticesComponent.cs"));
    }

    [Fact]
    public void Settings_RestoresTheSourceAccessibleNames()
    {
        var appearance = Source("Next/AppearanceComponent.cs");
        Assert.Contains("AccessibilityText = text(\"Settings_ModeLabel\")", appearance);
        Assert.Contains("Title = OperatingSystem.IsMacOS() ? string.Empty : percent, AccessibilityText = percent", appearance);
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
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.DoesNotContain("TextAlignment", secret);
    }

    [Fact]
    public void AccountFields_AreNamedByTheirLabel()
    {
        // Source NativeForm.cs:36-38 and SignInView.cs:139: each field is named by its label.
        var parts = Source("Next/AccountComponents.cs");
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(secret, "new SecureField(id)", "new LabeledContent("));
        var field = SourceSlice.From(parts, "internal static LabeledContent Field(");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(field, "new TextField(id)", "}],"));
        var pages = Source("Next/SettingsPagesComponents.cs");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(pages, "private static LabeledContent Secret(", "private static VStack Rules("));
    }

    [Fact]
    public void VoiceQuiz_NamesThePickerOnce_AndTheSliderOnce()
    {
        var quiz = Source("Next/QuizSettingsComponent.cs");
        Assert.Contains("AccessibilityText = text(\"Settings_PromptLanguageLabel\")", quiz);
        // Next .25 reads the Slider name once (AccessibilityText, else Title).
        Assert.Contains("Title = OperatingSystem.IsMacOS() ? string.Empty : duration, AccessibilityText = duration", quiz);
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
        Assert.Contains("completion ? AppColors.Success : AppColors.Primary", bar);
        Assert.Contains("TrackLight = AppColors.Track.Light,", bar);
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
        Assert.Contains("TintLight = AppColors.Primary.Light,", SourceSlice.Between(signIn, "{", "Changed ="));
        var quiz = Source("Next/QuizSettingsComponent.cs");
        // A menu's value is text on the surface, so it takes the readable primary; a switch's tint is a fill.
        foreach (var start in new[] { "new Picker(\"native.settings.quiz.voice-language\")",
            "new Picker(\"native.settings.quiz.voice\")" })
            Assert.Contains("TintLight = AppColors.PrimaryText.Light,", SourceSlice.Between(SourceSlice.From(quiz, start), "{", "Changed ="));
        Assert.Contains("TintLight = AppColors.Primary.Light,",
            SourceSlice.Between(SourceSlice.From(quiz, "private Toggle Switch("), "{", "Changed ="));
        // Source QuizSettingsView.cs:58-68: the segmented direction picker has no tint.
        var direction = SourceSlice.From(quiz, "new Picker(\"native.settings.quiz.direction\")");
        Assert.DoesNotContain("TintLight", SourceSlice.Between(direction, "{", "Changed ="));
    }

    [Fact]
    public void DarkThemeText_UsesTheReadablePrimaryNotTheFillPrimary()
    {
        // Sketchy and Flatly have a dark primary: the root tint (selected sidebar row, tab label,
        // picker values) and the Primary text tone must not use it as text on a dark surface.
        var style = Source("Next/NextStyle.cs");
        Assert.Contains(".Tint(AppColors.PrimaryText.ToColor())", style);
        Assert.DoesNotContain(".Tint(AppColors.Primary.ToColor())", style);
        Assert.Contains("NextTextTone.Primary => AppColors.PrimaryText,", style);
        Assert.Contains("NextTextTone.Primary => appearance.PrimaryText,", style);
        var settings = Source("Next/SettingsPagesComponents.cs");
        Assert.DoesNotContain("AppColors.Primary.Light, AppColors.Primary.Dark,", settings);
        // The readable primary is the theme table's --ss-primary-text, not a contrast computed in the app.
        var appearance = Source("Styling/SourceUiAppearance.cs");
        Assert.Contains("PrimaryText => new(LightColors.PrimaryText, DarkColors.PrimaryText);", appearance);
        Assert.DoesNotContain("ContrastRatio", appearance);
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
        var prominent = SourceSlice.Between(style, "internal static ActionButton Prominent(", "internal ActionButton AuthSubmit(");
        Assert.Contains("Style = \"borderedProminent\",", prominent);
        // Callers that pass no tint get the default Primary fill.
        Assert.Contains("TintLight = (tint ?? AppColors.Primary).Light,", prominent);
        Assert.Contains("ForegroundLight = AppColors.OnPrimary.Light,", prominent);
        Assert.Contains("ForegroundDark = AppColors.OnPrimary.Dark,", prominent);
        Assert.Contains("IsEnabled = enabled,", prominent);
        // R8-19 (Captain-approved deviation): Sign In is a full-width theme Primary button that keeps
        // the Primary fill when disabled; the other Prominent callers keep the source style.
        var signIn = Source("Next/SignInComponent.cs");
        Assert.DoesNotContain("NextStyle.Prominent(NativeAccess.SignIn,", signIn);
        Assert.Contains("style.Button(NativeAccess.SignIn,", signIn);
        Assert.Contains("OperatingSystem.IsMacOS() ? NextButtonRole.Login : NextButtonRole.Primary,", signIn);
        Assert.Contains("controller.CanSignIn, fullWidth: true)", signIn);
        var button = SourceSlice.Between(style, "internal ActionButton Button(", "internal const double InputLineHeight");
        Assert.Contains("NextButtonRole.Primary => appearance.Primary,", button);
        Assert.Contains("NextButtonRole.Primary => appearance.OnPrimary,", button);
        Assert.Contains("DisabledOpacity = 0.65,", button);
    }

    [Fact]
    public void ShowHidePassword_ClosesTheKeyboard()
    {
        // iOS closes the keyboard; on macOS the released field keeps the focus (ac92b130 review M1).
        var controller = Source("Next/NextApplicationController.cs");
        Assert.Contains("if (!OperatingSystem.IsMacOS())\n            FocusedSecret = null;",
            SourceSlice.FromTo(controller, "void ClearSecretFocusOnIOS()", "}").Replace("\r\n", "\n"));
        Assert.Contains("ClearSecretFocusOnIOS();", SourceSlice.FromTo(controller, "TogglePassword()", "Publish();"));
        var account = Source("Next/NextApplicationController.Account.cs");
        Assert.Contains("ClearSecretFocusOnIOS();", SourceSlice.FromTo(account, "ToggleRegisterPassword()", "Publish();"));
        Assert.Contains("ClearSecretFocusOnIOS();", SourceSlice.FromTo(account, "ToggleRegisterConfirm()", "Publish();"));
        var secret = SourceSlice.Between(Source("Next/AccountComponents.cs"),
            "internal static Element SecretField(", "internal static LabeledContent Field(");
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
        Assert.Contains("\"translate\", AppColors.Text, imageScale: NextStyle.SourceImageScale)", parts);
        Assert.Contains("imageScale: NextStyle.SourceImageScale)", SourceSlice.Between(parts,
            "internal static Element SecretField(", "internal static LabeledContent Field("));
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

    // Area J review L1-L3 (6bb6ce8e): on macOS a route change clears the sign-in error (released
    // LoginPage starts with errorMessage null), the auth column is capped at the released 440 px,
    // and the error alert has no icon. iOS keeps its released behavior.
    [Fact]
    public void MacOSAuth_ClearsErrorOnRouteChange_CapsCardWidth_AndDropsAlertIcon()
    {
        var account = Source("Next/NextApplicationController.Account.cs");
        var open = SourceSlice.Between(account, "private void OpenAccountEntry(", "internal void ChangeRegisterName(");
        Assert.Contains("OperatingSystem.IsMacOS() && Auth is { Phase: NativePhase.Error, ErrorKey: not null }", open);
        Assert.Contains("Auth = Auth with { Phase = NativePhase.Ready, ErrorKey = null };", open);

        var parts = Source("Next/AccountComponents.cs");
        Assert.Contains("internal const double MacOSCardWidth = 440;", parts);
        Assert.Contains("form.Frame(maxWidth: MacOSCardWidth)", parts);
        Assert.Contains(": iosScreen ? NextFormPage.Screen(form, id) : form;", parts);
        Assert.Equal(4, parts.Split("return AccountParts.Page(new Form(Screen)").Length - 1);
        Assert.DoesNotContain("return new Form(Screen)", parts);

        var signIn = Source("Next/SignInComponent.cs");
        Assert.Contains("AccountParts.Page(new Form(\"native.auth.screen\")", signIn);
        Assert.Contains("NativeMessageKind.Error, text, icon: false)", signIn);
        var style = Source("Next/NextStyle.cs");
        Assert.Contains("Element content = inline && icon", style);
    }

    // Stacked auth labels (macOS): the released form-label over a full-width input with its
    // placeholder on one line, and a click on the field area (also the left half) focuses the
    // field. iOS keeps its LabeledContent rows.
    [Fact]
    public void MacOSAuthFields_StackLabelOverInput_AndIOSKeepsRows()
    {
        var parts = Source("Next/AccountComponents.cs");
        var auth = SourceSlice.Between(parts, "internal static Element AuthField(", "private static string Prompt(");
        Assert.Contains("if (!OperatingSystem.IsMacOS())\n            return Field(", auth.Replace("\r\n", "\n"));
        Assert.Contains("return Stacked(style, id, label, new TextField(id)", auth);
        // ac92b130 review M1: without labelsHidden a macOS Form puts the editable part in the
        // trailing half of the box, so a left-half click does not focus the field.
        Assert.Contains("}.LabelsHidden());", auth);
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "private static Surface Stacked(");
        Assert.Contains("macOS ? UnderPlaceholder(id, placeholder, value, input.LabelsHidden()) : input,", secret);
        Assert.Contains("PlaceholderColorLight = AppColors.Tertiary.Light,", auth);
        Assert.Contains("? Stacked(style, id, label, row)", secret);
        Assert.Contains(": new LabeledContent(id + \".row\") { Title = label, Children = [row] };", secret);
        // ac92b130 review 2 L1: a Surface with no Axis stacks vertically; any Axis turns the label
        // into a side-by-side row again.
        var stacked = SourceSlice.Between(parts, "private static Surface Stacked(", "internal static Element AuthField(");
        Assert.DoesNotContain("Axis", stacked);
        Assert.Contains("style.InputBox(id + \".box\", input.TextFieldStyle(TextFieldStyle.Plain), compact: true),", stacked);
        Assert.Equal(3, parts.Split("AccountParts.AuthField(").Length - 1);
        Assert.Contains("AccountParts.AuthField(style, NativeAccess.Email,", Source("Next/SignInComponent.cs"));
    }

    // 6da56add L2: the released NativeForm.Editor MinHeight has no Dynamic Type factor, so the
    // Import paste editor stays 192 pt at AX-XXXL. Only the drawn text uses InputAtTextScale.
    [Fact]
    public void Editor_MinHeightUsesTheInputRoleWithoutDynamicType()
    {
        var style = Source("Next/NextStyle.cs");
        var editor = SourceSlice.Between(style, "internal TextEditor Editor(", "return inputTypography");
        Assert.Contains("var frame = SourceUiTypography.For(SourceTextRole.Input, viewportWidth,", editor);
        Assert.Contains("MinHeight = rows * frame.Size * frame.LineHeight,", editor);
        Assert.DoesNotContain("MinHeight = rows * size", editor);
        Assert.DoesNotContain("MinHeight = rows * font.", editor);
        Assert.Contains("/// </summary>\n    internal Surface InlineToast(", style.Replace("\r\n", "\n"));
    }

    // Area J-8/J-5: on macOS the auth submits are the released Blazor .btn-primary (Login role,
    // full width); iOS keeps the source Prominent button through the iOS factory.
    [Theory]
    [InlineData("\"native.register.go-to-sign-in\"")]
    [InlineData("\"native.register.submit\"")]
    [InlineData("\"native.forgot.back\"")]
    [InlineData("\"native.forgot.submit\"")]
    public void AuthSubmits_AreReleasedPrimaryOnMacOSAndProminentOnIOS(string marker)
    {
        var source = Source("Next/AccountComponents.cs");
        var at = source.IndexOf("style.AuthSubmit(", source.IndexOf(marker, StringComparison.Ordinal) - 120,
            StringComparison.Ordinal);
        Assert.True(at > 0, $"{marker} has no AuthSubmit");
        var call = source[at..(at + 420)];
        Assert.Contains(marker, call);
        Assert.Contains("() => NextStyle.Prominent(", call);
        var factory = SourceSlice.Between(Source("Next/NextStyle.cs"), "internal ActionButton AuthSubmit(",
            "internal const string SourceImageScale");
        Assert.Contains("OperatingSystem.IsMacOS()", factory);
        Assert.Contains("Button(key, title, action, NextButtonRole.Login, enabled, fullWidth: true)", factory);
        Assert.Contains(": ios();", factory);
    }

    [Fact]
    public void InlineToastClose_HasReleasedMinimumFrameOnMacOSOnly()
    {
        var source = Source("Next/NextStyle.cs");
        var helper = SourceSlice.Between(source, "private static Element ToastCloseFrame(",
            "internal Surface InlineToast(");
        Assert.Contains("OperatingSystem.IsMacOS()", helper);
        Assert.Contains("symbol.Frame(minWidth: 21, minHeight: 21)", helper);
        Assert.Contains(": symbol;", helper);
        var toast = SourceSlice.Between(source, "internal Surface InlineToast(", "return new Surface(key)");
        Assert.Contains("Children = [ToastCloseFrame(new AppSymbol(NativeMessageAccess.ToastDismiss", toast);
    }

    // Released .fw-bold is weight 700; strong changes only the theme face, so a bold term in the
    // default theme needs the weight override on both the weight and the face lookup.
    [Fact]
    public void StyledText_WeightOverride_ReplacesTheRoleWeight()
    {
        var text = SourceSlice.Between(Source("Next/NextStyle.cs"), "internal StyledText Text(",
            "/// <summary>Source Views.Circle");
        Assert.Contains("int? weight = null)", text);
        Assert.Contains("appearance.FontWeight(weight ?? metrics.Weight, heading, strong)", text);
        Assert.Contains("appearance.FontPostScriptName(weight ?? metrics.Weight, heading, strong)", text);
    }

    // Quiz G-3/G-4 review 2 L1 and I: released macOS .btn rows center the answer with no mark,
    // and the header with More hides while the answer shows (VocabQuiz.razor:16, :425-445).
    [Fact]
    public void QuizChoice_OnMacOS_IsCenteredWithoutMarkAndMoreHidesDuringAnswer()
    {
        var source = Source("Next/QuizComponent.cs");
        var label = SourceSlice.Between(source, "private Element MacChoiceLabel(", "// Released SourceUiStyle.QuizPrimaryButton");
        Assert.Contains("Alignment = \"center\"", label);
        Assert.Contains(".MultilineTextAlignment(TextAlignment.Center)", label);
        Assert.DoesNotContain("circle.fill", label);
        Assert.Contains("OperatingSystem.IsMacOS() ? MacChoiceLabel(id, answer, graded) : new HStack(", source);
        var toolbar = SourceSlice.Between(source, "private Toolbar WithToolbar(", "private Element FullPhoto(");
        Assert.Contains("OperatingSystem.IsMacOS()", toolbar);
        Assert.Contains("state.Phase == NativePhase.Feedback || state.RequiresCorrection || state.Sentence is not null", toolbar);
        Assert.Contains("if (actions.Count > 0 && !macHeaderHidden)", toolbar);
    }

    [Theory]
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
        Assert.Contains("Func<string, string> localized, bool compact = false, bool icon = true)", style);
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

    [Fact]
    public void AppOwnsItsPalette_NoLibraryThemeOrRoleNames()
    {
        // D5: the app resolves its palette to C# colors; the library Theme and "@role" names are not used.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(HeadPath, "Next"), "*.cs"))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("NextRoles", source);
            Assert.DoesNotMatch(@"\bnew Theme\b|\bTheme Root\(|\bMicrosoft\.SwiftUI\.Next\.Theme\b", source);
            Assert.DoesNotMatch("\"@[a-z][a-z-]*\"", source);
        }
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
