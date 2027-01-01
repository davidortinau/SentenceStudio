using System.Reflection;
using System.Xml.Linq;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android.Tests;

public sealed class AndroidPackagingTests
{
    private static readonly string HeadRoot = Path.GetFullPath(typeof(AndroidPackagingTests)
        .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);

    [Fact]
    public void DebugHasAnIsolatedIdentityAndReleaseKeepsProductionIdentity()
    {
        var project = XDocument.Load(Path.Combine(
            HeadRoot, "SentenceStudio.Native.Android.csproj"));
        var ids = project.Descendants("ApplicationId").ToDictionary(
            node => (string?)node.Attribute("Condition") ?? string.Empty,
            node => node.Value);
        Assert.Equal("com.simplyprofound.sentencestudio.compose.debug",
            ids["'$(Configuration)' == 'Debug'"]);
        Assert.Equal("com.simplyprofound.sentencestudio",
            ids["'$(Configuration)' == 'Release'"]);
        Assert.Contains(project.Descendants("ProjectReference"), reference =>
            ((string?)reference.Attribute("Include"))?.EndsWith(
                "/SentenceStudio.Native.csproj", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void AilohaBindingIsReferencedOnlyForDebug()
    {
        var project = XDocument.Load(Path.Combine(
            HeadRoot, "SentenceStudio.Native.Android.csproj"));
        var bindings = project.Descendants("ProjectReference").Where(reference =>
            ((string?)reference.Attribute("Include"))?.Contains(
                "AilohaBinding/", StringComparison.Ordinal) == true);
        var binding = Assert.Single(bindings);
        Assert.Equal("'$(Configuration)' == 'Debug'",
            (string?)binding.Attribute("Condition"));
        Assert.StartsWith("#if DEBUG", File.ReadAllText(
            Path.Combine(HeadRoot, "DebugAgentApplication.cs")));
    }

    [Fact]
    public void NativeTheme_UsesSystemLightAndDarkBarAppearances()
    {
        var activity = File.ReadAllText(Path.Combine(HeadRoot, "MainActivity.cs"));
        Assert.Contains("Theme = \"@style/SentenceStudioNativeTheme\"", activity);
        foreach (var (folder, expectedLight) in new[]
        {
            ("values", "true"), ("values-night", "false")
        })
        {
            var resources = XDocument.Load(Path.Combine(
                HeadRoot, "Resources", folder, "styles.xml"));
            var style = Assert.Single(resources.Descendants("style"));
            Assert.Equal("SentenceStudioNativeTheme",
                (string?)style.Attribute("name"));
            var items = style.Elements("item").ToDictionary(
                item => (string?)item.Attribute("name") ?? string.Empty,
                item => item.Value);
            Assert.Equal(expectedLight, items["android:windowLightStatusBar"]);
            Assert.Equal(expectedLight, items["android:windowLightNavigationBar"]);
        }
        Assert.Contains("UseDynamicColor = false", File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs")));
    }

    [Fact]
    public void SignInControls_UseSharedRememberAndPasswordVisibilityContracts()
    {
        var shell = File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.cs"));
        var composition = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs"));
        Assert.Contains("rememberMe: Remember.Value", shell);
        Assert.Contains("new Checkbox(@checked: Remember.Value", composition);
        Assert.Contains("NativeAccess.PasswordVisibility", composition);
        Assert.Contains("VisualTransformation = ShowPassword.Value", composition);
        Assert.Contains("NativeText.ShowPasswordShort", composition);
        Assert.Contains("state.Phase is not (NativePhase.Loading or NativePhase.Blocked)",
            composition);
        Assert.Contains("new TextButton(", composition);
        Assert.DoesNotContain("TrailingIcon = new IconButton", composition);
        foreach (var culture in new[] { "AppResources.resx", "AppResources.ko.resx" })
        {
            var resources = XDocument.Load(Path.Combine(HeadRoot, "..",
                "SentenceStudio.Shared", "Resources", "Strings", culture));
            foreach (var key in new[]
            {
                "Login_ShowPassword", "Login_HidePassword",
                "Login_ShowPasswordShort", "Login_HidePasswordShort",
            })
                Assert.Contains(resources.Descendants("data"),
                    entry => (string?)entry.Attribute("name") == key);
        }
    }

    [Fact]
    public void AccountEntryAndOnboardingUseNativeRoutesNotAWebAppNotice()
    {
        var shell = File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.cs"));
        var composition = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs"));
        var auth = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Auth.cs"));
        var onboarding = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Onboarding.cs"));

        Assert.Contains("OpenRegistration", shell);
        Assert.Contains("OpenRecovery", shell);
        Assert.Contains("native.auth.register.open", composition);
        Assert.Contains("native.auth.forgot.open", composition);
        Assert.Contains("native.auth.register.submit", auth);
        Assert.Contains("native.auth.recovery.send", auth);
        // Source RegisterPage confirmation, as iOS (AF-N01).
        Assert.Contains("Register_CheckYourEmail", auth);
        Assert.Contains("Register_VerificationSent", auth);
        Assert.Contains("NativePasswordRecoveryOutcome.Accepted", auth);
        Assert.DoesNotContain("PostAsJsonAsync", auth);
        Assert.Contains("RenderOnboarding(palette)", composition);
        Assert.Contains("native.auth.onboarding.pending", onboarding);
        // Step 5 finishes through the shared presenter's owner-checked API write (AF-N04).
        Assert.DoesNotContain("native.auth.onboarding.unavailable", onboarding);
        Assert.Contains("auth.SaveOnboardingProfileAsync(draft, cancellationToken)", onboarding);
        Assert.Contains("auth.FinishOnboardingAsync(createStarter, cancellationToken)", onboarding);
        Assert.Contains("native.auth.onboarding.finish.starter", onboarding);
        Assert.Contains("native.auth.onboarding.finish.skip", onboarding);
        Assert.Contains("NativeOnboardingOptions.NativeLanguages", onboarding);
        Assert.Contains("NativeOnboardingOptions.TargetLanguages", onboarding);
        Assert.Contains("NativeOnboardingOptions.SessionMinutes", onboarding);
        Assert.Contains("NativeOnboardingOptions.CefrLevels", onboarding);
        Assert.Contains("Common_MinutesShort", onboarding);
        Assert.Contains("inline: true", onboarding);
        Assert.Contains("RenderOnboardingSteps(palette)", onboarding);
        Assert.Contains("new Row(Arrangement.Center", onboarding);
        Assert.Contains(".VerticalScroll(_onboardingScroll)", onboarding);
        Assert.Contains("composer.Effect(onboardingKey", composition);
        Assert.Contains("_onboardingScroll.ScrollToAsync(0, cancellationToken)",
            composition);
        Assert.Contains("_onboardingMinutes = 15", onboarding);
        Assert.Contains("_onboardingCefr = \"A2\"", onboarding);
        Assert.DoesNotContain("Complete your account setup in the WebApp",
            composition);
    }

    [Fact]
    public void PendingReadinessAndDataLoadsShowNativeProgressInsteadOfAStaticNotice()
    {
        var auth = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Auth.cs"));
        var composition = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs"));

        Assert.Contains("MainLayout_SyncingProfile", auth);
        Assert.Contains("native.auth.sync.progress", auth);
        Assert.Contains("native.auth.sync.retry", auth);
        Assert.Contains("native.auth.signin.progress", composition);
        // Study's plan loads, waits for sync and retries in the Guided card (Study redesign).
        var board = File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.StudyBoard.Compose.cs"));
        Assert.Contains("children.Add(StudyLoading(key + \".loading\", palette));", board);
        Assert.Contains("new CircularProgressIndicator { Modifier = Modifier.Size(24) }", board);
        Assert.Contains("native.dashboard.sync.retry", board);
        Assert.Contains("Localize(\"Native_SyncPending\")", board);
        Assert.Contains("Localize(\"Native_SyncPending\")", composition);
        Assert.Contains("native.dashboard.sync.caption", composition);
        Assert.DoesNotContain("DebugHealth_Sync", composition);
        Assert.Contains("ActivityLoading(\"native.quiz.status\", Localize(\"Common_Loading\"), palette)", File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.Quiz.Compose.cs")));
    }

    [Fact]
    public void PasswordReveal_UsesExplicitNoOpTransformationOnRecomposition()
    {
        var composition = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs"));
        Assert.Matches(
            @"VisualTransformation = ShowPassword\.Value\s*\?\s*AndroidX\.Compose\.UI\.Text\.Input\.VisualTransformation\.Companion\.None\s*:\s*new PasswordVisualTransformation",
            composition);
    }

    [Fact]
    public void QuizAutoPlayIsOwnedByTheSharedPresenter_NotQueuedTwiceByTheHead()
    {
        var shell = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.cs"));
        var policy = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidQuizInputPolicy.cs"));
        Assert.DoesNotContain("QueuePromptAutoPlay", shell);
        Assert.DoesNotContain("ShouldAutoPlay", policy);
        Assert.Contains("RequiredQuiz().PlayPromptAsync(cancellationToken)", shell);
    }

    [Fact]
    public void ClosingAResourceOpenedFromTheDashboardReloadsTheDashboard()
    {
        var resources = File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.Resources.cs"));
        var start = resources.IndexOf("private void OnResourceFormOpenChanged", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = resources.IndexOf("\n    }", start, StringComparison.Ordinal);
        var body = resources[start..end];
        // A renamed or deleted resource must not leave stale Today's Insight links. The form
        // returns to where it opened from (Study, either Dashboard mode, or the Library list).
        Assert.Contains("Destination = _resourceFormReturn;", body);
        Assert.Contains("ReloadDashboardAfterResources();", body);
    }

    [Fact]
    public void QuizPhotoIsTheOwnersDecodedBitmapReportedOnceAndOpensFromFeedback()
    {
        var quiz = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Quiz.Compose.cs"))
            + File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.Quiz.Question.Compose.cs"));
        var commands = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Quiz.cs"));
        var shell = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.cs"));
        var media = File.ReadAllText(Path.Combine(HeadRoot, "AndroidQuizMedia.cs"));
        // AF-Q05: the adapter returns owner-checked bytes that decoded to a bitmap.
        Assert.Contains("public async Task<NativeQuizPhotoAsset?> LoadPhotoAsync(", media);
        Assert.Contains("AndroidQuizMediaPolicy.DetectImageContentType(encoded)", media);
        Assert.Contains("Task.Run(() => Decode(encoded), cancellationToken)", media);
        Assert.Contains("ReferenceEquals(photo.Asset, asset)", media);
        // The thumbnail draws the presenter's asset and reports it drawn.
        Assert.Contains("_media.TryGetPhoto(prompt.Photo, out var bitmap)", quiz);
        Assert.Contains("AndroidQuizPhotoPolicy.NeedsRenderReport(Quiz, quizOwner)", quiz);
        Assert.Contains("ReportQuizPhotoRenderedAsync(photo.Owner, photo.Turn, photo.Asset)", quiz);
        Assert.Contains("quiz.PhotoRenderedAsync(turnId, _lifetime.Token)", commands);
        Assert.Contains("ReferenceEquals(current.Prompt?.Photo, asset)", commands);
        Assert.Contains("native.quiz.photo.toggle", quiz);
        Assert.Contains("AndroidQuizPhotoPolicy.CanOpenFullScreen(state) && !Busy.Value", quiz);
        Assert.Contains(".Clickable(OpenPhoto)", quiz);
        Assert.DoesNotContain("FeedbackPhotoCandidateUri", quiz);
        // A requested photo this head cannot draw falls back through the presenter.
        Assert.Contains("RequiredQuiz().PhotoFailedAsync(turnId, cancellationToken)", shell);
        var open = SourceSlice.Between(shell,
            "public void OpenPhoto()", "private void OnPhotoDismissed(");
        Assert.Contains("AndroidQuizPhotoPolicy.CanOpenFullScreen(Quiz)", open);
        Assert.Contains("_media.TryGetPhoto(state.Prompt.Photo, out var bitmap)", open);
        Assert.Contains("ShowPhotoDialog(bitmap, state.TurnId, uri, state.Phase)", open);
        Assert.Contains("ApplyQuizState(RequiredQuiz().DismissOverlay())", open);
    }

    [Theory]
    [InlineData(NativePhase.Ready)]
    [InlineData(NativePhase.Feedback)]
    public void UiModeChange_MidTurnKeepsRouteAndAnswerOrCorrection(
        NativePhase phase)
    {
        var activity = File.ReadAllText(Path.Combine(HeadRoot, "MainActivity.cs"));
        var shell = File.ReadAllText(Path.Combine(HeadRoot, "AndroidSliceShell.cs"));
        var composition = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs"));
        Assert.Contains("ConfigurationChanges = ConfigChanges.UiMode", activity);
        var callback = SourceSlice.Between(activity,
            "public override void OnConfigurationChanged", "internal void UpdateBackHandling");
        Assert.Contains("base.OnConfigurationChanged(newConfig)", callback);
        Assert.Contains("_shell?.RefreshForUiMode()", callback);
        Assert.DoesNotContain("new AndroidSliceShell", callback);
        var refresh = SourceSlice.Between(shell,
            "internal void RefreshForUiMode", "public void Start()");
        Assert.Contains("_revision.Value =", refresh);
        Assert.DoesNotContain("Destination =", refresh);
        Assert.DoesNotContain("Answer.Value =", refresh);
        Assert.DoesNotContain("Correction.Value =", refresh);
        Assert.Contains("MaterialTheme.IsSystemInDarkTheme(composer)", composition);
        Assert.False(AndroidQuizInputPolicy.ShouldClearForNewTurn(
            "same-turn", new NativeQuizState(
                phase, NativeDestination.VocabularyQuiz, TurnId: "same-turn")));
    }

    [Fact]
    public void FullscreenPhotoUsesComposeImageGesturesAndAccessibleClose()
    {
        var viewer = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidQuizPhotoDialog.cs"));
        var shell = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.cs"));
        var composition = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.Compose.cs"));
        Assert.Contains("new BoxWithConstraints(", viewer);
        Assert.Contains("Modifier.FillMaxSize().ClipToBounds()", viewer);
        Assert.Contains("Modifier.MatchParentSize()", viewer);
        Assert.Contains("Modifier.FillMaxSize().SafeDrawingPadding().Padding(16)",
            viewer);
        Assert.Contains("native.quiz.photo.backdrop", viewer);
        Assert.Contains(".DetectTapGestures(", viewer);
        Assert.Contains(".DetectTransformGestures(", viewer);
        Assert.Contains(".GraphicsLayer(", viewer);
        Assert.Contains("_transform.ContainsImage(", viewer);
        Assert.Contains("new Image(_painter, _imageLabel)", viewer);
        Assert.Contains("new IconButton(onClick:", viewer);
        Assert.Contains("native.quiz.photo.viewer", viewer);
        Assert.Contains("native.quiz.photo.image", viewer);
        Assert.Contains("native.quiz.photo.close", viewer);
        Assert.Contains(".SystemBarsPadding().Padding(16)", viewer);
        Assert.Contains(".FocusRequester(_closeFocus)", viewer);
        Assert.Contains("semantics.ContentDescription(_title)", viewer);
        Assert.Contains("semantics.ContentDescription(_closeLabel)", viewer);
        Assert.DoesNotContain("using Android.Widget", viewer);
        Assert.DoesNotContain("new Dialog(", viewer);
        var backdropTap = SourceSlice.Between(viewer,
            "onTap: location =>", "onDoubleTap: location =>");
        Assert.Contains("!_transform.ContainsImage(location.X, location.Y)",
            backdropTap);
        Assert.Contains("_onDismiss()", backdropTap);
        var closeButton = SourceSlice.Between(viewer,
            "var close = new IconButton(", "topBar.Add(close)");
        Assert.Contains("_onDismiss()", closeButton);
        Assert.Contains("Localize(NativeText.QuizPhoto)", shell);
        Assert.Contains("theme.Add(photoViewer.Render())", composition);
        Assert.Contains("photoViewer.FocusClose()", composition);
        Assert.Contains("AndroidQuizPhotoPresentationPolicy.CanPresent(",
            composition);
        Assert.Contains("_photoDialog?.Dispose()", shell);
        Assert.Contains("QueuePhotoFocusRestore()", shell);
        var dismiss = SourceSlice.Between(shell,
            "private void OnPhotoDismissed(", "public void PlayPrompt()");
        Assert.Contains("ApplyQuizState(_quiz.DismissOverlay())", dismiss);
        Assert.Contains("QueuePhotoFocusRestore()", dismiss);
        Assert.Contains("private void ClosePhotoDialogWithoutRestore()", dismiss);
        Assert.Contains("composer.Effect(restoreVersion", composition);
        Assert.Contains(".FocusRequester(_photoFocus!)", File.ReadAllText(
            Path.Combine(HeadRoot, "AndroidSliceShell.Quiz.Question.Compose.cs")));
    }

    [Fact]
    public void ActivityRoutesBackEscapeAndDestructionWithoutHostingWidgetPresentation()
    {
        var activity = File.ReadAllText(Path.Combine(
            HeadRoot, "MainActivity.cs"));
        var shell = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidSliceShell.cs"));
        var viewer = File.ReadAllText(Path.Combine(
            HeadRoot, "AndroidQuizPhotoDialog.cs"));
        Assert.Contains("this.SetContent(_shell.Build)", activity);
        Assert.Contains("activity._shell?.HandleBack()", activity);
        Assert.Contains("e?.KeyCode == Keycode.Escape", activity);
        Assert.Contains("e.Action == KeyEventActions.Down", activity);
        Assert.Contains("_shell?.HandlePhotoEscape()", activity);
        Assert.Contains("base.DispatchKeyEvent(e)", activity);
        Assert.Contains("_shell?.Dispose()", activity);
        // Back closes the photo viewer or "How well you know this word" before leaving the quiz.
        Assert.Contains("&& Quiz.Overlay != NativeQuizOverlay.None)", shell);
        Assert.Contains("Quiz.Overlay != NativeQuizOverlay.FullscreenPhoto", shell);
        Assert.Contains("viewer?.Dispose()", shell);
        Assert.Contains("_lifetime.Cancel()", shell);
        Assert.Contains("if (_disposed)", viewer);
        Assert.Contains("key: \"photo-tap\"", viewer);
        Assert.Contains("key: \"photo-transform\"", viewer);
        Assert.DoesNotContain("SetContentView(", activity);

        foreach (var file in Directory.EnumerateFiles(HeadRoot, "*.cs"))
        {
            var source = File.ReadAllText(file);
            foreach (var widget in new[]
            {
                "using Android.Widget", "new Dialog(", "new FrameLayout(",
                "new ImageView(", "new TextView(", "new EditText(",
                "new AlertDialog.Builder(", ".SetContentView("
            })
                Assert.DoesNotContain(widget, source);
        }
    }

    [Theory]
    [InlineData("Debug")]
    [InlineData("Release")]
    public void ManifestEnforcesApi36AndConfigurationSpecificHttp(string configuration)
    {
        var manifest = XDocument.Load(Path.Combine(
            HeadRoot, "Properties", $"AndroidManifest.{configuration}.xml"));
        XNamespace android = "http://schemas.android.com/apk/res/android";
        Assert.Equal("36",
            (string?)manifest.Descendants("uses-sdk").Single().Attribute(android + "minSdkVersion"));
        Assert.Contains(manifest.Descendants("queries").Descendants("action"),
            action => (string?)action.Attribute(android + "name")
                == "android.intent.action.TTS_SERVICE");
        var application = manifest.Descendants("application").Single();
        if (configuration == "Release")
        {
            Assert.Equal("false",
                (string?)application.Attribute(android + "usesCleartextTraffic"));
            Assert.Null(application.Attribute(android + "networkSecurityConfig"));
        }
        else
        {
            Assert.Equal("@xml/native_network_security_config",
                (string?)application.Attribute(android + "networkSecurityConfig"));
            var rules = XDocument.Load(Path.Combine(
                HeadRoot, "Resources", "xml", "native_network_security_config.xml"));
            Assert.Equal("false",
                (string?)rules.Descendants("base-config").Single()
                    .Attribute("cleartextTrafficPermitted"));
            var exception = Assert.Single(rules.Descendants("domain-config"));
            Assert.Equal("true",
                (string?)exception.Attribute("cleartextTrafficPermitted"));
            Assert.Equal(["10.0.2.2", "127.0.0.1", "localhost"],
                exception.Elements("domain").Select(domain => domain.Value));
            Assert.All(exception.Elements("domain"), domain =>
                Assert.True(AndroidDebugHttp.IsAllowedHost(domain.Value)));
            Assert.All(exception.Elements("domain"), domain =>
                Assert.Null(domain.Attribute("includeSubdomains")));
            var project = XDocument.Load(Path.Combine(
                HeadRoot, "SentenceStudio.Native.Android.csproj"));
            Assert.Contains(project.Descendants("AndroidResource"), resource =>
                (string?)resource.Attribute("Remove")
                    == "Resources/xml/native_network_security_config.xml"
                && (string?)resource.Attribute("Condition")
                    == "'$(Configuration)' == 'Release'");
        }
    }

    [Fact]
    public void Release_KeepsComposeMembersTheFacadeResolvesThroughJni()
    {
        // R8 removed these JNI targets in Release: the TextFieldValue
        // constructor and FontWeight.SemiBold getter crashed startup; the
        // others are reached by the theme, ScrollToAsync, LaunchedEffect
        // failure, image, pointer, and icon paths.
        var project = XDocument.Load(Path.Combine(
            HeadRoot, "SentenceStudio.Native.Android.csproj"));
        Assert.Contains(project.Descendants("ProguardConfiguration"), item =>
            (string?)item.Attribute("Include") == "proguard-compose-jni.cfg"
            && item.Attribute("Condition") is null);
        var rules = File.ReadAllText(Path.Combine(HeadRoot, "proguard-compose-jni.cfg"));
        Assert.Contains("class androidx.compose.ui.text.input.TextFieldValue", rules);
        Assert.Contains("<init>(java.lang.String, long, androidx.compose.ui.text.TextRange, int, "
            + "kotlin.jvm.internal.DefaultConstructorMarker);", rules);
        var colors = string.Join(", ", Enumerable.Repeat("long", 48));
        foreach (var scheme in new[] { "lightColorScheme", "darkColorScheme" })
            Assert.Contains($"{scheme}-_VG5OTI$default({colors}, int, int, java.lang.Object);",
                rules);
        Assert.Contains("public kotlin.coroutines.CoroutineContext getMain();", rules);
        Assert.Contains("public static java.lang.Object createFailure(java.lang.Throwable);",
            rules);
        foreach (var member in new[]
        {
            "public androidx.compose.ui.text.font.FontWeight getSemiBold();",
            "public androidx.compose.ui.text.font.FontWeight getBold();",
            "public androidx.compose.ui.layout.ContentScale getFit();",
            "public int getCenter-e0LSkKk();",
            "public final long unbox-impl();",
            "public static androidx.compose.material.icons.Icons$Filled INSTANCE;",
            "public static androidx.compose.material.icons.Icons$AutoMirrored$Filled INSTANCE;",
        })
            Assert.Contains(member, rules);
    }

    // The facade reads these companions' getters by name, so R8 removes one no rule keeps and the
    // Release app crashes where it is first drawn. FontWeight.Normal closed Release on the Study screen.
    [Fact]
    public void EveryComposeCompanionValueTheHeadUsesHasAKeepRule()
    {
        var rules = File.ReadAllText(Path.Combine(HeadRoot, "proguard-compose-jni.cfg"));
        var separator = Path.DirectorySeparatorChar;
        var source = string.Join('\n', Directory
            .EnumerateFiles(HeadRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}obj{separator}") && !file.Contains($"{separator}bin{separator}"))
            .Select(File.ReadAllText));
        var used = System.Text.RegularExpressions.Regex.Matches(source,
                @"\b(FontWeight|FontStyle|FontFamily|TextAlign|TextDecoration|ContentScale)\.([A-Z]\w+)\b(?!\()")
            .Select(match => (Type: match.Groups[1].Value, Member: match.Groups[2].Value))
            .Distinct().ToArray();

        Assert.Contains(("FontWeight", "Normal"), used);
        Assert.All(used, value => Assert.Matches(
            $@"{value.Type}\$Companion \{{[^}}]*\bget{value.Member}(-\w+)?\(\);", rules));
    }
}
