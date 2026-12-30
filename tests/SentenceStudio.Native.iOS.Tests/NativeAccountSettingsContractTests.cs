using System.Runtime.CompilerServices;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Slice 1 review fixes on the Next head: the source automation IDs, accessible names and
/// enablement rules (source Features/Authentication/SignInView.cs, Features/Settings/SettingsView.cs,
/// Features/Dashboard, App/ApplicationScene.LaunchSurface).
/// </summary>
public sealed class NativeAccountSettingsContractTests
{
    [Fact]
    public void SignIn_UsesTheLoadingRuleForFieldsNoticeAndSubmitTitle()
    {
        var signIn = Source("Views/Account/SignInComponent.cs");
        Assert.Contains("\"native.auth.loading\"", signIn);
        Assert.Contains("var enabled = controller.CanAuthenticate && !busy;", signIn);
        Assert.Contains("busy || loading ? \"Login_SigningIn\"", signIn);
        var controller = Source("App/AppController.cs");
        Assert.Contains("CanAuthenticate => _auth is not null && Auth.Phase != NativePhase.Loading", controller);
    }

    [Fact]
    public void SignIn_BrandKeepsTheSourceId_AndTheVisibilityButtonIsNamedByItsAction()
    {
        var parts = Source("Views/Account/AccountComponents.cs");
        Assert.Contains("new(prefix + \".brand\")", parts);
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("text(shown ? NativeText.HidePassword : NativeText.ShowPassword)", secret);
        Assert.Contains("IsEnabled = enabled,", SourceSlice.From(secret, "new ActionButton(id + \".visibility\")"));
    }

    [Fact]
    public void Settings_RestoresTheSourceIds()
    {
        var app = Source("App/AppRootComponent.cs");
        Assert.Contains("NavRow(\"native.settings.row.voice-quiz\"", app);
        Assert.DoesNotContain("\"native.shell.settings.voice-quiz\"", app);
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        Assert.Contains("new Surface(\"native.settings.screen\")", quiz);
        Assert.Contains("InlineMessage(\"native.settings.owner-unavailable\"", quiz);
    }

    [Fact]
    public void SettingsPages_UseTheSourcePageContainerIds()
    {
        var pages = Source("Views/Settings/SettingsPagesComponents.cs");
        Assert.Contains("ScreenId = \"native.settings.screen\"", pages);
        Assert.Contains("FormId = \"native.settings.form\"", pages);
        Assert.Contains("}, \"native.settings.about\"));", pages);
        Assert.DoesNotContain("native.settings.learning-mode.screen", pages);
        Assert.DoesNotContain("native.settings.about.screen", pages);
        var appearance = Source("Views/Settings/AppearanceComponent.cs");
        Assert.Contains("AppFormPage.Screen(new Form(AppFormPage.FormId)", appearance);
        Assert.DoesNotContain("native.settings.appearance.form", appearance);
        Assert.Contains("AppFormPage.Screen(new Form(AppFormPage.FormId)", Source("Views/Settings/SamSettingsComponent.cs"));
        var app = Source("App/AppRootComponent.cs");
        Assert.Contains("AppFormPage.Screen(new Form(\"native.settings.sidebar.form\")", app);
        Assert.Contains("}, \"native.settings.sidebar\"),", app);
        var signIn = Source("Views/Account/SignInComponent.cs");
        Assert.Contains("Children = sections.ToArray() }, \"native.app.root\", iosScreen: true));", signIn);
        Assert.Contains("MessageToast(\"native.auth.toast\", controller.AccountToast,", signIn);
        // A Form-level OnTapGesture takes the row buttons' taps (Create one did nothing).
        Assert.DoesNotContain("ClearsFocus", signIn);
        // Source NoticesView.cs:51: the alert's ID is the text's ID.
        Assert.Contains("style.AlertPanel(key + \".alert\", [style.Text(key, message,",
            Source("Views/Sam/NoticesComponent.cs"));
    }

    [Fact]
    public void Settings_RestoresTheSourceAccessibleNames()
    {
        var appearance = Source("Views/Settings/AppearanceComponent.cs");
        Assert.Contains("AccessibilityText = text(\"Settings_ModeLabel\")", appearance);
        Assert.Contains("Title = OperatingSystem.IsMacOS() ? string.Empty : percent, AccessibilityText = percent", appearance);
        Assert.Contains("string.Format(CultureInfo.CurrentCulture, text(\"Selected\"), label) : label", appearance);
        Assert.Contains("AccessibilityText = text(\"LearningMode_Title\")",
            Source("Views/Settings/SettingsPagesComponents.cs"));
        var app = Source("App/AppRootComponent.cs");
        Assert.Contains("AccessibilityText = ProfileRowName(name, pair, text(\"Nav_Profile\"))", app);
        var name = SourceSlice.From(app, "internal static string ProfileRowName(");
        Assert.Contains("if (name != profile)\n            parts.Add(profile);", name);
    }

    [Fact]
    public void SettingsBack_ClosesOnlyThePage_SoTheSavedNoticeStays()
    {
        var controller = Source("App/AppController.cs");
        var close = SourceSlice.Between(controller, "internal void CloseSettingsPage()", "internal void EditQuiz(");
        Assert.Contains("CloseSettingsPages(force: false);", close);
        Assert.Contains("SettingsPage = null;", close);
        Assert.DoesNotContain("CloseSettings();", close);
        Assert.Contains("_controller.CloseSettingsPage();", Source("App/AppRootComponent.cs"));
    }

    [Fact]
    public void SecretField_KeepsThePlaceholderAtTheFieldStart()
    {
        var parts = Source("Views/Account/AccountComponents.cs");
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.DoesNotContain("TextAlignment", secret);
    }

    [Fact]
    public void AccountFields_AreNamedByTheirLabel()
    {
        // Source NativeForm.cs:36-38 and SignInView.cs:139: each field is named by its label.
        var parts = Source("Views/Account/AccountComponents.cs");
        var secret = SourceSlice.Between(parts, "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(secret, "new SecureField(id)", "new LabeledContent("));
        var field = SourceSlice.From(parts, "internal static LabeledContent Field(");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(field, "new TextField(id)", "}],"));
        var pages = Source("Views/Settings/SettingsPagesComponents.cs");
        Assert.Contains("AccessibilityText = label,", SourceSlice.Between(pages, "private static LabeledContent Secret(", "private static VStack Rules("));
    }

    [Fact]
    public void VoiceQuiz_NamesThePickerOnce_AndTheSliderOnce()
    {
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        Assert.Contains("AccessibilityText = text(\"Settings_PromptLanguageLabel\")", quiz);
        // Next .25 reads the Slider name once (AccessibilityText, else Title).
        Assert.Contains("Title = OperatingSystem.IsMacOS() ? string.Empty : duration, AccessibilityText = duration", quiz);
    }

    [Fact]
    public void Dashboard_StudyBoardNamesWhatItShows()
    {
        // The Study screen (redesign, 2026-12-15): the streak badge on the warning role with its
        // own text role, the Guided card's mastery bar as a completion bar, and each tile one
        // spoken name with its plan step.
        var board = Source("Views/Dashboard/StudyBoardComponent.cs");
        Assert.Contains("style.Text(Prefix + \".streak.text\"", board);
        Assert.Contains("color: AppColors.OnWarning", board);
        Assert.Contains("FillLight = AppColors.Warning.Light,", board);
        Assert.Contains("completion: true, Format(\"Study_ResourceStats\"", board);
        Assert.Contains("AccessibilityText = string.Join(\", \", spoken),", board);
        Assert.Contains("Format(\"Study_StepState\", mark.Step, NativeStudyBoard.StepCount(state.Cards).Total", board);
    }

    [Fact]
    public void ProgressBars_UseTheSourceHeightTintAndTrack()
    {
        // Source SourceUiStyle.cs:590-597: Success for completion else Primary, on the progress track.
        var style = Source("Styling/AppStyle.cs");
        var bar = SourceSlice.From(style, "internal static Progress Bar(");
        Assert.Contains("completion ? AppColors.Success : AppColors.Primary", bar);
        Assert.Contains("TrackLight = AppColors.Track.Light,", bar);
        Assert.Contains("Height = height,", bar);
        Assert.Contains("AppStyle.Bar(key + \".mastery\"", Source("Views/Dashboard/StudyBoardComponent.cs"));
        Assert.Contains("AppStyle.Bar(\"native.quiz.auto-advance.progress\"", Source("Views/Activities/QuizComponent.cs"));
        foreach (var file in new[] { "Views/Dashboard/DashboardSections.cs", "Views/Dashboard/StudyBoardComponent.cs",
            "Views/Activities/QuizComponent.cs", "Views/Activities/ConversationComponent.cs",
            "Views/Sam/SamComponent.cs", "Views/Activities/ReadingComponent.cs" })
        {
            Assert.DoesNotContain("Waits for Next runtime: a track", Source(file));
            Assert.DoesNotContain("Waits for Next runtime: Progress.Height", Source(file));
        }
    }

    [Fact]
    public void SourceSwitchesAndMenus_UseThePrimaryTint()
    {
        // Source NativeForm.cs:83-88, 104-121, 169-174 (Choice and Switch) and QuizSettingsView.cs:31,48.
        var signIn = SourceSlice.From(Source("Views/Account/SignInComponent.cs"), "new Toggle(NativeAccess.RememberMe)");
        Assert.Contains("TintLight = AppColors.SwitchTrack.Light,", SourceSlice.Between(signIn, "{", "Changed ="));
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        // A menu's value is text on the surface, so it takes the readable primary; a switch's tint is a fill.
        // The menus are the Language row of the Languages and Quiz pages, and a voice.
        var languages = Source("Views/Settings/LanguageSettingsSections.cs");
        foreach (var start in new[] { "new Picker(pickerId)",
            "new Picker(NativeLanguageVoicesAccess.Voice(row.Language))" })
            Assert.Contains("TintLight = AppColors.PrimaryText.Light,", SourceSlice.Between(SourceSlice.From(languages, start), "{", "Changed ="));
        // A switch's on-track is a fill, but the fill primary of dark Sketchy and Flatly is nearly the dark
        // card, so an on switch looked fainter than an off one: it takes the readable primary in dark mode.
        var switchSlice = SourceSlice.Between(SourceSlice.From(quiz, "private Toggle Switch("), "{", "Changed =");
        Assert.Contains("TintLight = AppColors.SwitchTrack.Light,", switchSlice);
        Assert.Contains("TintDark = AppColors.SwitchTrack.Dark,", switchSlice);
        Assert.Contains("SwitchTrack = new(appearance.Primary.Light, appearance.PrimaryText.Dark);",
            Source("Controls/AppCompositions.cs"));
        // No switch anywhere tints its track with the fill primary.
        foreach (var file in new[] { "Views/Settings/QuizSettingsComponent.cs", "Views/Account/SignInComponent.cs",
            "Views/Library/ImportContentComponent.cs", "Views/Library/YouTubeImportComponent.cs",
            "Views/Library/YouTubeChannelComponent.cs", "Views/Dashboard/DashboardChooseOwn.cs" })
        {
            var text = Source(file);
            for (var at = text.IndexOf("Toggle", StringComparison.Ordinal); at >= 0;
                at = text.IndexOf("Toggle", at + 1, StringComparison.Ordinal))
            {
                var end = text.IndexOf("Changed =", at, StringComparison.Ordinal);
                var block = end < 0 ? string.Empty : text[at..end];
                Assert.DoesNotContain("AppColors.Primary.", block);
            }
        }
        // Source QuizSettingsView.cs:58-68: the segmented direction picker has no tint.
        var direction = SourceSlice.From(quiz, "new Picker(\"native.settings.quiz.direction\")");
        Assert.DoesNotContain("TintLight", SourceSlice.Between(direction, "{", "Changed ="));
    }

    [Fact]
    public void ChannelSelectAllButton_TintsWithTheReadablePrimaryNotTheFillPrimary()
    {
        // Its label and border are text on the card; the fill primary of dark Sketchy and Flatly is nearly the card.
        var channel = Source("Views/Library/YouTubeChannelComponent.cs");
        var selectAll = SourceSlice.Between(SourceSlice.From(channel, "new ActionButton(Prefix + \".select-all\")"), "{", "Action =");
        Assert.Contains("TintLight = AppColors.PrimaryText.Light,", selectAll);
        Assert.Contains("TintDark = AppColors.PrimaryText.Dark,", selectAll);
        Assert.DoesNotContain("Appearance.Primary.", selectAll);
    }

    [Fact]
    public void DarkThemeText_UsesTheReadablePrimaryNotTheFillPrimary()
    {
        // Sketchy and Flatly have a dark primary: the root tint (selected sidebar row, tab label,
        // picker values) and the Primary text tone must not use it as text on a dark surface.
        var style = Source("Styling/AppStyle.cs");
        Assert.Contains(".Tint(AppColors.PrimaryText.ToColor())", style);
        Assert.DoesNotContain(".Tint(AppColors.Primary.ToColor())", style);
        Assert.Contains("AppTextTone.Primary => AppColors.PrimaryText,", style);
        Assert.Contains("AppTextTone.Primary => appearance.PrimaryText,", style);
        var settings = Source("Views/Settings/SettingsPagesComponents.cs");
        Assert.DoesNotContain("AppColors.Primary.Light, AppColors.Primary.Dark,", settings);
        // The readable primary is the theme table's --ss-primary-text, not a contrast computed in the app.
        var appearance = Source("Styling/ThemeAppearance.cs");
        Assert.Contains("PrimaryText => new(LightColors.PrimaryText, DarkColors.PrimaryText);", appearance);
        Assert.DoesNotContain("ContrastRatio", appearance);
    }

    [Fact]
    public void QuizSettingsAndMinimalPairs_UseTheReadablePrimaryForTextAndTints()
    {
        // Save Preferences, Start Session and the pair glyphs are text or tints on dark Sketchy and
        // Flatly surfaces: they take PrimaryText. A switch's tint and the swipe-action fill keep Primary.
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        Assert.Contains("\"checkmark.circle\", string.Empty, AppColors.PrimaryText.Light, AppColors.PrimaryText.Dark,", quiz);
        Assert.DoesNotContain("string.Empty, AppColors.Primary.Light, AppColors.Primary.Dark,", quiz);
        var pairs = Source("Views/Activities/MinimalPairsComponents.cs");
        Assert.DoesNotContain("controller.Appearance.Primary;", pairs);
        Assert.Contains("controller.Appearance.PrimaryText;", pairs);
        Assert.Contains("var primaryText = appearance.PrimaryText;", pairs);
        Assert.Contains("primary.Light, primary.Dark,\n", pairs.Replace("\r\n", "\n"));
    }

    [Fact]
    public void SettingsFeedback_ShowsOnlyOnVoiceQuiz()
    {
        // Source SettingsView.cs:267-277: only the Voice & Quiz page shows the saved feedback.
        var appearance = Source("Views/Settings/AppearanceComponent.cs");
        Assert.DoesNotContain("FeedbackKey", appearance);
        Assert.DoesNotContain("native.settings.appearance.feedback", appearance);
        Assert.Contains("native.settings.quiz.feedback", Source("Views/Settings/QuizSettingsComponent.cs"));
    }

    [Fact]
    public void SettingsFeedback_IsDrawnInTheSectionOfTheChangedControl_NotAfterSavePreferences()
    {
        // Issue 615: a setting is stored as it is changed, so its message ("a prompt type is
        // needed", "not saved") must be on screen beside the switch, not the page's last section.
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        Assert.DoesNotContain("native.settings.quiz.section.feedback", quiz);
        var modalities = SourceSlice.Between(quiz, "\"native.settings.quiz.section.modalities\"",
            "\"native.settings.quiz.section.save\"");
        Assert.Contains("SettingsFeedbackPlace.Modalities", modalities);
        Assert.Contains("SettingsFeedbackPlace.Top", quiz);
        // The help lines are several screens tall at large text sizes: the message follows the
        // switches directly, before them (seen off screen on an iPhone simulator).
        Assert.True(modalities.IndexOf("SettingsFeedbackPlace.Modalities", StringComparison.Ordinal)
            < modalities.IndexOf("native.settings.quiz.modalities.help", StringComparison.Ordinal));
        Assert.True(quiz.IndexOf("SettingsFeedbackPlace.Direction", StringComparison.Ordinal)
            < quiz.IndexOf("native.settings.quiz.direction.help", StringComparison.Ordinal));
        // The switches' failure stays on the page after the toast has gone (review of 309439db):
        // drawn after the last of them, Hide Choices, before the modalities section.
        var toggles = SourceSlice.Between(quiz, "Switch(LearnerSettings.QuizChoicesHidden",
            "\"native.settings.quiz.section.modalities\"");
        Assert.Contains("state.HasFeedbackAt(SettingsFeedbackPlace.Toggles)", toggles);
    }

    [Fact]
    public void SettingsFailure_IsAlsoAToastOverTheVoiceQuizPage()
    {
        // Issue 615: the row beside a control at the screen's bottom edge is off screen at large
        // text sizes; the toast over the top is on screen and is announced to VoiceOver.
        var quiz = Source("Views/Settings/QuizSettingsComponent.cs");
        Assert.Contains("MessageToast(\"native.settings.quiz.toast\", state.Notice", quiz);
        Assert.Contains("controller.DismissSettingsNotice", Source("App/AppRootComponent.cs"));
    }

    [Fact]
    public void SyncNow_IsInSettings_AndStudyHasNoRefresh()
    {
        var app = Source("App/AppRootComponent.cs");
        var toolbar = SourceSlice.Between(app, "private Toolbar StudyToolbar(", "private static ToolbarItem StudyToolbarItem(");
        Assert.DoesNotContain("refresh", toolbar, StringComparison.OrdinalIgnoreCase);
        var sidebar = SourceSlice.Between(app, ".. CoachSection(),", "NavRow(\"native.settings.row.about\"");
        Assert.Contains("SyncNowRow()", sidebar);
        var controller = Source("App/AppController.SyncNow.cs");
        Assert.Contains("monitor.SyncNowAsync(_lifetime.Token)", controller);
        Assert.Contains("OnSamPlanChanged();", controller);
        Assert.Contains("ResetSettingsSyncForAccountBoundary();", Source("App/AppController.Sam.cs"));
        // The failure keeps its time, so a sync confirmed after it replaces the line (SyncNowText),
        // and the count of what waits from the same attempt, not the status read afterwards.
        Assert.Contains("(outcome, waiting) = await monitor.SyncNowAsync(_lifetime.Token);", controller);
        Assert.Contains("_settingsSyncFailure = NativeSyncNowText.Failure(outcome, DateTimeOffset.Now, waiting);", controller);
        Assert.DoesNotContain("monitor.Status.WaitingChanges", controller);
        Assert.DoesNotContain("NativeSyncNowText.FailureKey(", controller);
    }

    [Fact]
    public void SettingsRows_StayEnabled_AndOpenOnlyWhenLibraryNavigationIsNotBlocked()
    {
        var app = Source("App/AppRootComponent.cs");
        var rows = SourceSlice.Between(app, "NavRow(\"native.settings.row.appearance\"", "NavRow(\"native.settings.row.about\"");
        Assert.DoesNotContain("enabled: !_controller.IsBusy", rows);
        var controller = Source("App/AppController.cs");
        Assert.Contains("if (_disposed || IsLibraryNavigationBlocked)", controller);
    }

    [Fact]
    public void Launch_ShowsTheLaunchLogoOnTheLaunchBackground()
    {
        var app = Source("App/AppRootComponent.cs");
        var launch = SourceSlice.From(app, "private static Surface LaunchSurface()");
        Assert.Contains("FillLight = LaunchBackgroundHex", launch);
        Assert.Contains("new ByteImage(\"native.launch.logo\")", launch);
        Assert.Contains("AppLaunchLogo.png", app);
        Assert.Contains("AppLaunchLogo.png", Source("SentenceStudio.Native.iOS.csproj"));
    }

    [Fact]
    public void SignInSubmit_IsPrimaryTintedWithAnOnPrimaryLabel()
    {
        var style = Source("Styling/AppStyle.cs");
        var prominent = SourceSlice.Between(style, "internal static ActionButton Prominent(", "internal ActionButton AuthSubmit(");
        Assert.Contains("Style = \"borderedProminent\",", prominent);
        // Callers that pass no tint get the default Primary fill.
        Assert.Contains("TintLight = (tint ?? AppColors.Primary).Light,", prominent);
        Assert.Contains("ForegroundLight = AppColors.OnPrimary.Light,", prominent);
        Assert.Contains("ForegroundDark = AppColors.OnPrimary.Dark,", prominent);
        Assert.Contains("IsEnabled = enabled,", prominent);
        // R8-19 (Captain-approved deviation): Sign In is a full-width theme Primary button that keeps
        // the Primary fill when disabled; the other Prominent callers keep the source style.
        var signIn = Source("Views/Account/SignInComponent.cs");
        Assert.DoesNotContain("AppStyle.Prominent(NativeAccess.SignIn,", signIn);
        Assert.Contains("style.Button(NativeAccess.SignIn,", signIn);
        Assert.Contains("OperatingSystem.IsMacOS() ? AppButtonRole.Login : AppButtonRole.Primary,", signIn);
        Assert.Contains("controller.CanSignIn, fullWidth: true)", signIn);
        var button = SourceSlice.Between(style, "internal ActionButton Button(", "internal const double InputLineHeight");
        Assert.Contains("AppButtonRole.Primary => appearance.Primary,", button);
        Assert.Contains("AppButtonRole.Primary => appearance.OnPrimary,", button);
        Assert.Contains("DisabledOpacity = 0.65,", button);
    }

    [Fact]
    public void ShowHidePassword_ClosesTheKeyboard()
    {
        // iOS closes the keyboard; on macOS the released field keeps the focus (ac92b130 review M1).
        var controller = Source("App/AppController.cs");
        Assert.Contains("if (!OperatingSystem.IsMacOS())\n            FocusedSecret = null;",
            SourceSlice.FromTo(controller, "void ClearSecretFocusOnIOS()", "}").Replace("\r\n", "\n"));
        Assert.Contains("ClearSecretFocusOnIOS();", SourceSlice.FromTo(controller, "TogglePassword()", "Publish();"));
        var account = Source("App/AppController.Account.cs");
        Assert.Contains("ClearSecretFocusOnIOS();", SourceSlice.FromTo(account, "ToggleRegisterPassword()", "Publish();"));
        Assert.Contains("ClearSecretFocusOnIOS();", SourceSlice.FromTo(account, "ToggleRegisterConfirm()", "Publish();"));
        var secret = SourceSlice.Between(Source("Views/Account/AccountComponents.cs"),
            "internal static Element SecretField(", "internal static LabeledContent Field(");
        Assert.Contains("Focused = focused, FocusChanged = focusChanged,", secret);
        Assert.Contains("_controller.FocusedSecret == NativeAccess.Password", Source("App/AppRootComponent.cs"));
    }

    [Fact]
    public void SourceImages_UseTheLargeImageScale()
    {
        var style = Source("Styling/AppStyle.cs");
        Assert.DoesNotContain("SourceImageSize", style);
        Assert.Contains("internal const string SourceImageScale = \"large\";", style);
        Assert.Contains("ImageScale = SourceImageScale,", style);
        var parts = Source("Views/Account/AccountComponents.cs");
        Assert.Contains("\"translate\", AppColors.Text, imageScale: AppStyle.SourceImageScale)", parts);
        Assert.Contains("imageScale: AppStyle.SourceImageScale)", SourceSlice.Between(parts,
            "internal static Element SecretField(", "internal static LabeledContent Field("));
        Assert.DoesNotContain("SourceImageSize", Source("Views/Dashboard/StudyBoardComponent.cs"));
    }

    [Fact]
    public void TabBar_MinimizesOnScrollDownOnPhoneOnly()
    {
        var app = Source("App/AppRootComponent.cs");
        Assert.Contains("MinimizeBehavior = NativeDeviceIdiom.IsPhone ? \"onScrollDown\" : SwiftUIDefaults.TabsMinimizeBehavior,", app);
        Assert.DoesNotContain("MinimizeBehavior = \"onScrollDown\",", app);
    }

    [Fact]
    public void AppearanceScaleEnds_HaveNoSpacer()
    {
        var appearance = Source("Views/Settings/AppearanceComponent.cs");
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
        var account = Source("App/AppController.Account.cs");
        var open = SourceSlice.Between(account, "private void OpenAccountEntry(", "internal void ChangeRegisterName(");
        Assert.Contains("OperatingSystem.IsMacOS() && Auth is { Phase: NativePhase.Error, ErrorKey: not null }", open);
        Assert.Contains("Auth = Auth with { Phase = NativePhase.Ready, ErrorKey = null };", open);

        var parts = Source("Views/Account/AccountComponents.cs");
        Assert.Contains("internal const double MacOSCardWidth = 440;", parts);
        Assert.Contains("form.Frame(maxWidth: MacOSCardWidth)", parts);
        Assert.Contains(": iosScreen ? AppFormPage.Screen(form, id) : form;", parts);
        Assert.Equal(4, parts.Split("return AccountParts.Page(new Form(Screen)").Length - 1);
        Assert.DoesNotContain("return new Form(Screen)", parts);

        var signIn = Source("Views/Account/SignInComponent.cs");
        Assert.Contains("AccountParts.Page(new Form(\"native.auth.screen\")", signIn);
        Assert.Contains("NativeMessageKind.Error, text, icon: false)", signIn);
        var style = Source("Styling/AppStyle.cs");
        Assert.Contains("Element content = inline && icon", style);
    }

    // Stacked auth labels (macOS): the released form-label over a full-width input with its
    // placeholder on one line, and a click on the field area (also the left half) focuses the
    // field. iOS keeps its LabeledContent rows.
    [Fact]
    public void MacOSAuthFields_StackLabelOverInput_AndIOSKeepsRows()
    {
        var parts = Source("Views/Account/AccountComponents.cs");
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
        Assert.Contains("AccountParts.AuthField(style, NativeAccess.Email,", Source("Views/Account/SignInComponent.cs"));
    }

    // 6da56add L2: the released NativeForm.Editor MinHeight has no Dynamic Type factor, so the
    // Import paste editor stays 192 pt at AX-XXXL. Only the drawn text uses InputAtTextScale.
    [Fact]
    public void Editor_MinHeightUsesTheInputRoleWithoutDynamicType()
    {
        var style = Source("Styling/AppStyle.cs");
        var editor = SourceSlice.Between(style, "internal TextEditor Editor(", "return inputTypography");
        Assert.Contains("var frame = Typography.For(TextRole.Input, viewportWidth,", editor);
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
        var source = Source("Views/Account/AccountComponents.cs");
        var at = source.IndexOf("style.AuthSubmit(", source.IndexOf(marker, StringComparison.Ordinal) - 120,
            StringComparison.Ordinal);
        Assert.True(at > 0, $"{marker} has no AuthSubmit");
        var call = source[at..(at + 420)];
        Assert.Contains(marker, call);
        Assert.Contains("() => AppStyle.Prominent(", call);
        var factory = SourceSlice.Between(Source("Styling/AppStyle.cs"), "internal ActionButton AuthSubmit(",
            "internal const string SourceImageScale");
        Assert.Contains("OperatingSystem.IsMacOS()", factory);
        Assert.Contains("Button(key, title, action, AppButtonRole.Login, enabled, fullWidth: true)", factory);
        Assert.Contains(": ios();", factory);
    }

    [Fact]
    public void InlineToastClose_HasReleasedMinimumFrameOnMacOSOnly()
    {
        var source = Source("Styling/AppStyle.cs");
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
        var text = SourceSlice.Between(Source("Styling/AppStyle.cs"), "internal StyledText Text(",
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
        var source = Source("Views/Activities/QuizComponent.cs");
        var label = SourceSlice.Between(source, "private Element MacChoiceLabel(", "// Released SourceUiStyle.QuizPrimaryButton");
        Assert.Contains("Alignment = \"center\"", label);
        Assert.Contains(".MultilineTextAlignment(TextAlignment.Center)", label);
        Assert.DoesNotContain("circle.fill", label);
        Assert.Contains("OperatingSystem.IsMacOS() ? MacChoiceLabel(id, answer, graded, hidden) : new HStack(", source);
        var toolbar = SourceSlice.Between(source, "private Toolbar WithToolbar(", "private Element FullPhoto(");
        Assert.Contains("OperatingSystem.IsMacOS()", toolbar);
        Assert.Contains("state.Phase == NativePhase.Feedback || state.RequiresCorrection || state.Sentence is not null", toolbar);
        Assert.Contains("if (actions.Count > 0 && !macHeaderHidden)", toolbar);
    }

    [Theory]
    [InlineData("Views/Account/OnboardingComponent.cs", "Prominent(\"native.onboarding.start\"")]
    [InlineData("Views/Account/OnboardingComponent.cs", "Prominent(\"native.onboarding.finish.starter\"")]
    [InlineData("Views/Account/OnboardingComponent.cs", "Prominent(\"native.onboarding.next\"")]
    [InlineData("Views/Account/ReadinessComponent.cs", "Prominent(\"native.auth.sync.retry\"")]
    [InlineData("Views/Settings/SamSettingsComponent.cs", "Prominent(id,")]
    [InlineData("Views/Library/VocabularyDuplicatesComponent.cs", "Prominent(Prefix + \".mergeall\"")]
    [InlineData("Views/Library/VocabularyWordComponent.cs", "Prominent(id + \".keep\"")]
    [InlineData("Views/Library/VocabularyWordComponent.cs", "Prominent(id + \".save\"")]
    public void SourceProminentButtons_UseTheOnPrimaryLabel(string file, string marker)
    {
        var source = Source(file);
        Assert.DoesNotContain("Style = \"borderedProminent\"", source);
        var at = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at > 0, $"{marker} not found in {file}");
        Assert.Contains("AppStyle.Prominent(", source[Math.Max(0, at - 60)..(at + marker.Length)]);
    }

    [Theory]
    [InlineData("Views/Activities/MinimalPairsComponents.cs", "style.Button(NativeMinimalPairsAccess.CheckAnswer,")]
    [InlineData("Views/Activities/MinimalPairsComponents.cs", "style.Button(NativeMinimalPairsAccess.Done,")]
    [InlineData("Views/Library/VocabularyListComponent.cs", "style.Button(Prefix + \".empty.add\",")]
    public void SourcePrimaryButtons_UseTheBootstrapButton(string file, string marker)
    {
        var source = Source(file);
        Assert.DoesNotContain("Style = \"borderedProminent\"", source);
        Assert.Contains(marker, source);
    }

    [Fact]
    public void InlineMessage_DrawsTheSourceFullFormByDefault()
    {
        var style = Source("Styling/AppStyle.cs");
        Assert.Contains("Func<string, string> localized, bool compact = false, bool icon = true)", style);
        Assert.Contains("NativeMessageKind.Error, Text);", SourceSlice.FromTo(Source("Views/Activities/ActivityParts.cs"),
            "style.InlineMessage(id, message,", "\n"));
        Assert.Contains("Spacing = compact ? 8 : 12,", style);
        Assert.Contains("compact ? TextRole.Body2 : TextRole.Body1", style);
    }

    [Theory]
    [InlineData("Views/Account/SignInComponent.cs")]
    [InlineData("Views/Account/ReadinessComponent.cs")]
    [InlineData("Views/Settings/QuizSettingsComponent.cs")]
    [InlineData("Views/Library/YouTubeImportComponent.cs")]
    [InlineData("Views/Activities/ClozeComponent.cs")]
    [InlineData("Views/Dashboard/StudyBoardComponent.cs")]
    [InlineData("Views/Activities/VocabularyMatchingComponent.cs")]
    [InlineData("Views/Library/RecentLookupsComponent.cs")]
    [InlineData("Views/Activities/ActivityParts.cs", "rows.Add(style.InlineMessage(")]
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
        foreach (var file in new[] { "App", "Controls", "Styling", "Views" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(HeadPath, folder), "*.cs", SearchOption.AllDirectories)))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("NextRoles", source);
            Assert.DoesNotMatch(@"\bnew Theme\b|\bTheme Root\(|\bMicrosoft\.SwiftUI\.Theme\b", source);
            Assert.DoesNotMatch("\"@[a-z][a-z-]*\"", source);
        }
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
