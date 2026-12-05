using System.Runtime.CompilerServices;
using System.Xml.Linq;
using SentenceStudio.Native.iOS.Platform;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeHeadContractTests
{
    [Theory]
    [InlineData("https://example.invalid/", false)]
    [InlineData("http://localhost:56301/", true)]
    [InlineData("http://127.0.0.1:56301/", true)]
    public void NativeApiEndpoint_AcceptsHttpsOrExplicitDebugLoopback(
        string input, bool allowLocalHttp) =>
        Assert.Equal(input, NativeApiEndpoint.Validate(input, allowLocalHttp).AbsoluteUri);

    [Theory]
    [InlineData("http://localhost:56301/", false)]
    [InlineData("http://api.example.invalid/", true)]
    [InlineData("https://person:secret@example.invalid/", true)]
    [InlineData("https://example.invalid/profile", true)]
    [InlineData("https://example.invalid/?token=x", true)]
    [InlineData("file:///tmp/api", true)]
    public void NativeApiEndpoint_RejectsInsecureOrNonRootConfiguration(
        string input, bool allowLocalHttp) =>
        Assert.Throws<ArgumentException>(() =>
            NativeApiEndpoint.Validate(input, allowLocalHttp));

    [Fact]
    public void NativeProject_IsIosSwiftUiWithIsolatedDebugAndReleaseIds()
    {
        var project = XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        Assert.Equal("net11.0-ios", project.Descendants("TargetFramework").Single().Value);
        Assert.Contains(project.Descendants("ProjectReference"),
            reference => reference.Attribute("Include")?.Value
                == "../SentenceStudio.Native/SentenceStudio.Native.csproj");
        Assert.Contains(project.Descendants("ProjectReference"),
            reference => reference.Attribute("Include")?.Value
                == "../SentenceStudio.Shared/SentenceStudio.Shared.csproj");
        Assert.Contains(project.Descendants("PackageReference"),
            reference => reference.Attribute("Include")?.Value == "Microsoft.SwiftUI");
        Assert.Contains(project.Descendants("PackageReference"),
            reference => reference.Attribute("Include")?.Value == "Microsoft.Maui.Essentials");
        Assert.Equal("true", project.Descendants("UseMauiEssentials").Single().Value);
        // The head and the view tests draw through one bridge. Its version is written once, in
        // SwiftUIBridge.props beside the head's project file, and both project files take it
        // from there. The number is not repeated here: a test that named it fell behind the
        // project whenever a bridge change edited the project files and not this one
        // (issue 358). Neither is it written in the view tests' project file: the feedback
        // check's proof puts back only what lies outside the test projects, so a version
        // written there stayed at a fix's new bridge and the proof passed both ways
        // (issue 470).
        var bridgeProps = Path.Combine(HeadPath, BridgePropsFile);
        Assert.True(File.Exists(bridgeProps),
            $"{BridgePropsFile} is not beside SentenceStudio.Native.iOS.csproj: it is the one "
            + "place the version of Microsoft.SwiftUI is written.");
        var bridge = XDocument.Load(bridgeProps).Descendants("SwiftUIBridgeVersion").Single().Value;
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", bridge);
        var viewTests = XDocument.Load(Path.Combine(
            ViewTestsPath, "SentenceStudio.Native.SwiftUIViews.Tests.csproj"));
        foreach (var (name, file, import) in new[]
        {
            ("SentenceStudio.Native.iOS.csproj", project, BridgePropsFile),
            ("SentenceStudio.Native.SwiftUIViews.Tests.csproj", viewTests,
                "../../src/SentenceStudio.Native.iOS/" + BridgePropsFile),
        })
        {
            Assert.True(BridgeVersion(file) == "$(SwiftUIBridgeVersion)",
                $"{name} names Microsoft.SwiftUI {BridgeVersion(file)}: it must take the version "
                + $"from {BridgePropsFile} as $(SwiftUIBridgeVersion), so that the view tests "
                + "draw through the bridge the app ships and no version is written twice.");
            Assert.True(
                file.Descendants("Import").Count(item => item.Attribute("Project")?.Value == import) == 1,
                $"{name} must import {import} once, with no condition.");
            Assert.DoesNotContain(file.Descendants("Import"), item =>
                item.Attribute("Project")?.Value == import && item.Attribute("Condition") is not null);
            // No second definition that would win over the imported one.
            Assert.Empty(file.Descendants("SwiftUIBridgeVersion"));
        }
        Assert.DoesNotContain(project.Descendants("PackageReference"), reference =>
        {
            var packageId = reference.Attribute("Include")?.Value ?? string.Empty;
            return packageId.StartsWith("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("MauiReactor", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("Reactor.Maui", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("BlazorWebView", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("Comet", StringComparison.OrdinalIgnoreCase);
        });
        Assert.DoesNotContain(project.Descendants("ProjectReference"), reference =>
            (reference.Attribute("Include")?.Value ?? string.Empty).Contains(
                "MauiCompatibility", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(3, project.Descendants("ApplicationId").Count());
        Assert.All(project.Descendants("ApplicationId"), id =>
            Assert.Contains(".native.", id.Value, StringComparison.Ordinal));
        Assert.Contains(project.Descendants("ApplicationId"), id =>
            id.Attribute("Condition")?.Value.Contains("NativePreviewSurface",
                StringComparison.Ordinal) == true
            && id.Value.EndsWith(".fixture", StringComparison.Ordinal));
        Assert.Contains(project.Descendants("AssemblyAttribute"), item =>
            item.Attribute("Condition")?.Value.Contains("NativePreviewAppearance",
                StringComparison.Ordinal) == true
            && item.Elements("_Parameter1").Single().Value
                == "SentenceStudio.Native.PreviewAppearance");
    }

    [Fact]
    public void LauncherTitle_UsesDefaultAndAllowsPerBuildReviewLabelWithoutChangingIdentity()
    {
        var project = XDocument.Load(Path.Combine(
            HeadPath, "SentenceStudio.Native.iOS.csproj"));
        var manifest = XDocument.Load(Path.Combine(HeadPath, "Info.plist"));

        var titles = project.Descendants("ApplicationTitle").ToArray();
        Assert.Equal(2, titles.Length);
        Assert.Equal("SentenceStudio", titles[0].Value);
        Assert.Equal("SS Review", titles[1].Value);
        Assert.Equal(
            "'$(ApplicationId)' == 'com.simplyprofound.sentencestudio.native.pageui.kaylee'",
            titles[1].Attribute("Condition")?.Value);
        Assert.DoesNotContain(manifest.Descendants("key"),
            key => key.Value == "CFBundleDisplayName");
        Assert.Equal("com.simplyprofound.sentencestudio.native.debug",
            project.Descendants("ApplicationId").Single(id =>
                id.Attribute("Condition")?.Value
                    == "'$(Configuration)' == 'Debug'").Value);
        Assert.DoesNotContain("NativeApplicationTitle",
            File.ReadAllText(Path.Combine(HeadPath,
                "SentenceStudio.Native.iOS.csproj")));
    }

    [Fact]
    public void NativePreferences_UsesEssentialsWithoutChangingCredentialNamespaceOrAllowingBulkClear()
    {
        var preferences = File.ReadAllText(Path.Combine(
            HeadPath, "Platform", "NativePreferences.cs"));
        Assert.Contains("Preferences.Default.Get(key, defaultValue)", preferences);
        Assert.Contains("Preferences.Default.Set(key, value)", preferences);
        Assert.Contains("Preferences.Default.Remove(key)", preferences);
        Assert.DoesNotContain("Preferences.Default.Clear(", preferences);

        var program = File.ReadAllText(Path.Combine(HeadPath, "Program.cs"));
        Assert.Contains("SwiftUIApplication.Run(scene.Root, controller.OnScenePhaseChanged)", program);
        Assert.DoesNotContain("Platform.Init(", program);
        Assert.DoesNotContain("SceneDelegate", program);

        var services = File.ReadAllText(Path.Combine(HeadPath, "NativeServices.cs"));
        Assert.Contains("services.AddSingleton<IPreferencesService, NativePreferences>();", services);
        Assert.Contains("services.AddSingleton<ISecureStorageService, NativeKeychain>();", services);
        Assert.Contains("new IdentityAuthService(", services);
        Assert.Contains("services.AddSingleton<IAuthService, NativeProfileAuthService>();", services);
    }

    [Fact]
    public void CanonicalHead_UsesExistingCoreSyncAndGeneratesMissingPlanAfterOwnerBoundRestore()
    {
        var services = File.ReadAllText(Path.Combine(HeadPath, "NativeServices.cs"));
        var controller = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.cs"));

        Assert.Contains("services.AddSyncServices(database, endpoint, downloadOnlyProfile: true)", services);
        Assert.Contains("services.AddSingleton<ISyncService, SyncService>();", services);
        Assert.Contains("services.AddOwnerBoundNativeSyncReadiness();", services);
        Assert.DoesNotContain("services.AddSingleton<INativeSyncReadiness, NativeApiSyncReadiness>();",
            services);
        Assert.Contains("await _dashboard.LoadAsync(_lifetime.Token)", controller);
        Assert.Contains("await _dashboard.RefreshAsync(_lifetime.Token)", controller);
        Assert.Contains("services.AddSingleton<IAuthService, NativeProfileAuthService>();", services);
    }

    [Fact]
    public void AgentAndLocalNetworking_AreDebugOnlyAndReleaseHasNoReferences()
    {
        var project = XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        var agentReferences = project.Descendants("NativeReference").ToList();
        Assert.Equal(2, agentReferences.Count);
        Assert.All(agentReferences, reference =>
            Assert.Contains("'$(Configuration)' == 'Debug'",
                reference.Parent!.Attribute("Condition")!.Value, StringComparison.Ordinal));
        var debugNetworking = Assert.Single(project.Descendants("PartialAppManifest"));
        Assert.Contains("'$(Configuration)' == 'Debug'",
            debugNetworking.Attribute("Condition")!.Value, StringComparison.Ordinal);
        var shim = File.ReadAllText(Path.Combine(HeadPath, "Native", "AilohaDebugShim.swift"));
        Assert.Contains("portFallbackCount: 32", shim);
    }

    [Fact]
    public void NamedFeatureViews_AreMountedDirectlyUnderSwiftUIOwnedScene()
    {
        var scene = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationScene.cs"));
        var dashboard = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Dashboard", "DashboardView.cs"));
        var quiz = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizView.cs"));
        var controller = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.Quiz.cs"));

        Assert.Contains("Views.VStack(_app.RenderDashboardContent(_style))", scene);
        Assert.Contains("_app.RenderQuizContent(_style, out _quizPhotoCover)", scene);
        Assert.Contains("Views.VStack(_app.RenderResources", File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationScene.Library.cs")));
        Assert.Contains("Views.VStack(ResourceFormContent())", scene);
        Assert.Contains("SelectedAnswer = value", controller);
        Assert.Contains("WithAccessibilityIdentifier(NativeAccess.Plan)", dashboard);
        Assert.Contains("WithAccessibilityIdentifier(\"native.quiz.screen\")", quiz);
        Assert.DoesNotContain("SwiftUIHost.CreateController", scene);
        Assert.DoesNotContain("UIStackView", scene);
    }

    [Fact]
    public void SwiftUIStack_PushesQuizAndRoutesSystemBackThroughPresenterOnce()
    {
        var scene = File.ReadAllText(Path.Combine(HeadPath, "App/ApplicationScene.cs"));
        var controller = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.Quiz.cs"));
        var feature = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizView.cs"));

        Assert.Contains("Views.NavigationStack(_selectorSheet", scene);
        Assert.Contains("_dashboardStack.Push(\"quiz\", WithSamToolbar(_dashboardStack, \"quiz\", _quizSheet))", scene);
        Assert.Contains("_app.OnQuizPopped()", scene);
        Assert.Contains("OnActivityRoutesChanged(routes.Count) || routes.Count != 0", scene);
        Assert.Contains("if (_app.IsQuizOpen)", scene);
        Assert.Contains("if (_handlingNativePop || !_nativePopPending)", controller);
        Assert.Contains("await BackFromQuizAsync()", controller);
        Assert.Contains("_nativePopPending", controller);
        Assert.DoesNotContain("UINavigationController", scene);
        Assert.DoesNotContain("WithAccessibilityIdentifier(\"native.quiz.back\")", feature);
    }

    [Fact]
    public void QuizNextResults_AreDroppedWhenTheLearnerLeftTheQuizDuringTheAdvance()
    {
        var source = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.Quiz.cs"));

        // Committed advances run on the presenter lifetime, so NextAsync can
        // return normally after a cancel; the head must re-check afterwards.
        var auto = SourceSlice.FromTo(source, "private async Task RunAutoAdvanceAsync(",
            "private void CancelAutoAdvance()");
        var next = auto.IndexOf("await quiz.NextAsync(expectedTurnId", StringComparison.Ordinal);
        Assert.True(next >= 0);
        var guard = auto.IndexOf("if (_disposed || cancellation.IsCancellationRequested",
            next, StringComparison.Ordinal);
        Assert.True(guard > next);
        Assert.True(guard < auto.IndexOf("_quizState = state;", StringComparison.Ordinal));
        Assert.Contains("!ReferenceEquals(_quiz, quiz)", auto[guard..]);

        var manual = SourceSlice.FromTo(source, "private async Task AdvanceQuizAsync()",
            "private void PlayQuizAudio(");
        var awaited = manual.LastIndexOf("await quiz.NextAsync(", StringComparison.Ordinal);
        var manualGuard = manual.IndexOf(
            "if (_disposed || !IsQuizOpen || !ReferenceEquals(_quiz, quiz))",
            StringComparison.Ordinal);
        Assert.True(awaited >= 0 && manualGuard > awaited);
        Assert.True(manualGuard < manual.IndexOf("_quizState = state;", StringComparison.Ordinal));
        Assert.True(manualGuard < manual.IndexOf("_destination = NativeDestination.QuizSummary",
            StringComparison.Ordinal));
    }

    [Fact]
    public void QuizAudio_KeepsAClipOnlyWhenTheApiConfirmedTheRequestedVoice()
    {
        var media = File.ReadAllText(Path.Combine(HeadPath, "Platform/NativeQuizMedia.cs"));

        // The history row and file are written only inside the branch that checks the clip; a
        // substituted clip or one from an older server (no voice reported) plays but is not kept.
        var guard = media.IndexOf("SpeechClipStream.MustNotKeep(stream)", StringComparison.Ordinal);
        var save = media.IndexOf("SaveStreamHistoryAsync", StringComparison.Ordinal);
        var write = media.IndexOf("File.WriteAllBytesAsync(path, bytes", StringComparison.Ordinal);
        Assert.True(guard >= 0, "the cache write must check SpeechClipStream.MustNotKeep");
        Assert.True(save > guard && write > guard);
        Assert.Equal(1, media.Split("SaveStreamHistoryAsync").Length - 1);
    }

    [Fact]
    public void QuizPhotos_UseTheCredentialFreeRedirectBoundedLoader()
    {
        var media = File.ReadAllText(Path.Combine(
            HeadPath, "Platform/NativeQuizMedia.cs"));

        // Third-party photo URLs redirect; the shared loader follows HTTPS-only
        // hops with its own plain handler, never the owner-bound API client.
        Assert.Contains("private readonly NativeRemotePhotoLoader _photos = new(", media);
        Assert.Contains("await _photos.LoadAsync(uri, cancellationToken)", media);
        Assert.DoesNotContain("HttpClient", media);
        Assert.DoesNotContain("Authorization", media);
        Assert.DoesNotContain("OwnerBound", media);
    }

    [Fact]
    public void QuizCorrectionFocus_YieldsToAnOpenSam()
    {
        var source = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.Quiz.cs"));

        // Each Sam keystroke rebuilds the quiz; a correction that always requested focus
        // pulled the keyboard out of Sam's composer (Captain, 2026-11-17).
        Assert.Contains("private bool QuizAnswerShouldFocus => _quizInputFocused\n"
            + "        || (_quizState.RequiresCorrection && !IsSamPresented);",
            source.ReplaceLineEndings("\n"));
        // A sentence turn's one input is its editor, with a focus flag of its own (issue 444);
        // every other turn's field, a correction's among them, still asks through
        // QuizAnswerShouldFocus.
        var inputs = SourceSlice.FromTo(source, "private QuizViewInputs QuizInputs()",
            "internal SwiftView RenderQuiz(SourceUiStyle style)").ReplaceLineEndings("\n");
        Assert.Contains("var inputShouldFocus = _quizState.Sentence is not null\n"
            + "            ? _sentenceInputFocused : QuizAnswerShouldFocus;", inputs);
        Assert.Contains("canRetry, inputShouldFocus, _sentenceInput, _quizKeyboardVisible)",
            inputs);
        Assert.DoesNotContain("_quizState.RequiresCorrection || _quizInputFocused", source);
    }

    [Fact]
    public void TypedAnswer_IsClearedForEveryNewTurnOnManualNextAndAutoAdvance()
    {
        var source = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.Quiz.cs"));

        // The answer is scoped to the Ready turn it was typed for: a new turn
        // id clears the text, focus, and correction flag so Submit is disabled.
        var clear = SourceSlice.FromTo(source, "private void ClearQuizAnswerForNewTurn()",
            "private void AdvanceQuiz()");
        Assert.Contains("Phase: NativePhase.Ready, TurnId: { } turnId", clear);
        Assert.Contains("string.Equals(_quizAnswerTurnId, turnId", clear);
        Assert.Contains("_answer = string.Empty;", clear);
        Assert.Contains("_quizInputFocused = false;", clear);
        Assert.Contains("_quizCorrectionCompleted = false;", clear);

        // Auto-advance (the reported carry-over) clears before publishing.
        var auto = SourceSlice.FromTo(source, "private async Task RunAutoAdvanceAsync(",
            "private void CancelAutoAdvance()");
        var assigned = auto.LastIndexOf("_quizState = state;", StringComparison.Ordinal);
        var cleared = auto.IndexOf("ClearQuizAnswerForNewTurn();", assigned,
            StringComparison.Ordinal);
        Assert.True(assigned >= 0 && cleared > assigned);
        Assert.True(cleared < auto.IndexOf("Publish();", assigned, StringComparison.Ordinal));

        var manual = SourceSlice.FromTo(source, "private async Task AdvanceQuizAsync()",
            "private void PlayQuizAudio(");
        Assert.Contains("ClearQuizAnswerForNewTurn();", manual);

        // Every render re-checks, so resume/retry/continue paths cannot carry
        // a previous answer into a new turn either. The inputs are built in QuizInputs since
        // issue 431 (the scene asks for them before it decides to draw): it clears before it
        // reads the answer, and the page is built from what it returns.
        var inputs = SourceSlice.FromTo(source, "private QuizViewInputs QuizInputs()",
            "new QuizViewInputs(_answer");
        Assert.Contains("ClearQuizAnswerForNewTurn();", inputs);
        var render = SourceSlice.FromTo(source, "internal SwiftView RenderQuiz(SourceUiStyle style)",
            "return QuizView.Page(style, QuizViewState, inputs,");
        Assert.Contains("var inputs = QuizInputs();", render);
    }

    [Fact]
    public void ResumeChoiceBack_UsesOwnerCheckedPresenterWithoutUnopenedRoundSnapshot()
    {
        var source = File.ReadAllText(Path.Combine(
            HeadPath, "App/ApplicationController.Quiz.cs"));
        var back = SourceSlice.FromTo(source, "private async Task BackFromQuizAsync()",
            "private async Task RetryQuizAsync()");

        Assert.DoesNotContain("NativePhase.ResumeChoice", back);
        Assert.Equal(1, back.Split("await _quiz.BackAsync(",
            StringSplitOptions.None).Length - 1);
        Assert.Contains("await ReturnToDashboardAsync();", back);
        Assert.True(back.LastIndexOf("await _quiz.BackAsync(", StringComparison.Ordinal)
            < back.LastIndexOf("await ReturnToDashboardAsync()", StringComparison.Ordinal));
        Assert.DoesNotContain("SuspendAsync(", back);
        Assert.DoesNotContain("SaveSnapshotAsync(", back);
    }

    [Fact]
    public void QuizKeepsChoicesButShowsStatusAndAnswerBeforeThem()
    {
        var feature = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizQuestionView.cs"));
        var question = SourceSlice.Between(feature, "internal static void Add(",
            "private static SwiftView QuizChoice(");

        var term = question.IndexOf(
            "native.quiz.correct-answer", StringComparison.Ordinal);
        var feedback = question.IndexOf(
            "if (state.Phase == NativePhase.Feedback)", StringComparison.Ordinal);
        var choices = question.IndexOf(
            "if (state.Mode == \"MultipleChoice\")", StringComparison.Ordinal);
        Assert.True(feedback >= 0 && term > feedback && choices > term);
        Assert.Contains("QuizChoice(style, state, choice.Text,", question);
        // AF-Q03: audio letters follow CanSubmit only (no per-choice listen gate).
        Assert.Contains("&& !state.CanSubmit,", question);
        Assert.DoesNotContain("canSelectAudioChoice", question);
        Assert.Contains("else if (state.Mode == \"Text\")", question);
        Assert.Contains("state.SelectedAnswer ?? answer", question);
        Assert.Contains("NativeText.CorrectionRequired : NativeText.AnswerRequired",
            question);
        Assert.Contains("answerChanged(value);", question);
        Assert.Contains("!string.IsNullOrWhiteSpace(value)", question);
        Assert.Contains("|| string.IsNullOrWhiteSpace(_answer)",
            File.ReadAllText(Path.Combine(
                HeadPath, "App/ApplicationController.Quiz.cs")));
        var app = File.ReadAllText(Path.Combine(HeadPath, "App/ApplicationController.Quiz.cs"));
        var selectChoice = System.Text.RegularExpressions.Regex.Replace(
            SourceSlice.FromTo(app, "SelectChoice: value =>", "PlayPrompt:"), @"\s+", " ");
        Assert.Contains(
            "if (_busy || _quizState.Phase != NativePhase.Ready || !_quizState.CanSubmit) return;",
            selectChoice);
    }

    [Fact]
    public void QuizSummary_ProjectsWordMeaningAndLocalizedTextualResult()
    {
        var feature = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizSummaryView.cs"));
        var quiz = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizView.cs"));
        var feedback = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizFeedbackView.cs"));
        Assert.Contains("state.Results.IsDefault ? [] : state.Results", feature);
        Assert.Contains("case NativePhase.Error when state.Destination == NativeDestination.QuizSummary:",
            quiz);
        Assert.Contains("result.TargetLanguageTerm", feature);
        Assert.Contains("result.NativeLanguageTerm", feature);
        Assert.Contains("result.WasCorrect", feature);
        Assert.Contains("? result.ReadyToRotateOut", feature);
        Assert.Contains(": NativeText.QuizCorrect", feature);
        Assert.Contains(": NativeText.QuizIncorrect", feature);
        Assert.Contains("NativeAccess.QuizSummaryResult", feature);
        Assert.Contains("Views.Text(result.TargetLanguageTerm.Trim())", feature);
        Assert.Contains("text(NativeText.QuizOverride)", feedback);
        Assert.DoesNotContain("if (state.Prompt?.ShowPhoto == true)", feature);
    }

    [Fact]
    public void QuizPrompt_UsesSwiftUIDynamicTypeAndKeepsSourcePromptSemantics()
    {
        var reference = File.ReadAllText(Path.Combine(
            HeadPath, "..", "SentenceStudio.UI", "Pages", "VocabQuiz.razor"));
        var feature = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizQuestionView.cs"));
        var quiz = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Quiz", "QuizView.cs"));
        Assert.Contains("ss-display mb-2\" style=\"color: var(--bs-primary);\"",
            reference);
        Assert.Contains("WithAccessibilityIdentifier(NativeAccess.QuizQuestion)", feature);
        Assert.Contains("SourceTextRole.Display, SourceTextTone.Primary", feature);
        Assert.Contains("Views.BottomInset(page, footer)", quiz);
        Assert.DoesNotContain("UIFontMetrics", feature);
    }

    [Fact]
    public void SignInUsesSwiftUIFormAndSecureFieldWithoutUIKitKeyboardGuide()
    {
        var source = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Authentication", "SignInView.cs"));
        // Captain 2026-11-13 (the native form pattern): a grouped SwiftUI Form.
        Assert.Contains("NativeForm.Page(style, sections, screenId, screenId)", source);
        Assert.Contains("Views.SecureField(placeholder, value, changed)", source);
        Assert.Contains("NativeAccess.Email,", source);
        Assert.Contains("NativeAccess.Password, NativeAccess.PasswordVisibility", source);
        Assert.DoesNotContain("View.KeyboardLayoutGuide", source);
    }

    [Fact]
    public void LearningDetails_AreARealInformationSheetWithoutPlaceholderCaption()
    {
        Assert.DoesNotContain("\"mc-details\"", File.ReadAllText(Path.Combine(
            HeadPath, "Platform", "NativePreviewFixture.cs")));
        Assert.DoesNotContain("QuizDetailsLocalized",
            File.ReadAllText(Path.Combine(
                HeadPath, "Features", "Quiz", "QuizLearningDetailsView.cs")));
        Assert.DoesNotContain("native.quiz.details.unavailable",
            File.ReadAllText(Path.Combine(
                HeadPath, "Features", "Quiz", "QuizLearningDetailsView.cs")));
        Assert.Contains("_quiz.OpenDetails()",
            File.ReadAllText(Path.Combine(
                HeadPath, "App/ApplicationController.Quiz.cs")));
    }

    [Fact]
    public void NativeSignInControls_HaveRealVisibilityAndRememberBehavior()
    {
        var signIn = File.ReadAllText(Path.Combine(
            HeadPath, "Features", "Authentication", "SignInView.cs"));
        Assert.Contains("NativeAccess.PasswordVisibility", signIn);
        Assert.Contains("? Views.TextField(placeholder, value, changed)", signIn);
        Assert.Contains(": Views.SecureField(placeholder, value, changed)", signIn);
        Assert.Contains("NativeAccess.RememberMe", signIn);
        Assert.Contains("_email, password, _rememberMe, _lifetime.Token)",
            File.ReadAllText(Path.Combine(
                HeadPath, "App/ApplicationController.cs")));
    }

    [Fact]
    public void AuthenticatedSample_IsOptInAndDebugOnly()
    {
        var project = XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        var owner = Assert.Single(project.Descendants("AssemblyAttribute")
            .Where(item => item.Element("_Parameter1")?.Value
                == "SentenceStudio.Native.AuthenticatedSampleOwnerId"));
        Assert.Contains("'$(Configuration)' == 'Debug'",
            owner.Parent!.Attribute("Condition")!.Value, StringComparison.Ordinal);
        Assert.Contains("NativeAuthenticatedSampleOwnerId",
            owner.Parent.Attribute("Condition")!.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void SwiftUiPreview_UsesOnlyTheStandaloneLocalArtifactFeed()
    {
        var config = XDocument.Load(Path.Combine(HeadPath, "NuGet.Config"));
        var source = Assert.Single(config.Descendants("packageSources")
            .Descendants("add"));
        Assert.Equal("swiftui-preview", source.Attribute("key")?.Value);
        Assert.EndsWith("/Microsoft.SwiftUI/artifacts",
            source.Attribute("value")?.Value, StringComparison.Ordinal);

        var mapping = Assert.Single(config.Descendants("packageSource"));
        Assert.Equal("swiftui-preview", mapping.Attribute("key")?.Value);
        Assert.Equal("Microsoft.SwiftUI",
            Assert.Single(mapping.Descendants("package")).Attribute("pattern")?.Value);
    }

    [Fact]
    public void InfoPlist_EnablesFullScreenIphoneAndIpadOnIos26()
    {
        var manifest = XDocument.Load(Path.Combine(HeadPath, "Info.plist"));
        var fields = manifest.Descendants("key").Select(key => key.Value).ToArray();
        Assert.Contains("UILaunchScreen", fields);
        Assert.DoesNotContain("UIApplicationSceneManifest", fields);
        Assert.Contains("UIDeviceFamily", fields);
        Assert.Equal(["1", "2"], manifest.Descendants("integer").Select(element => element.Value));
        Assert.Equal("26.0", XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"))
            .Descendants("SupportedOSPlatformVersion").Single().Value);
    }

    private static string HeadPath => Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string ViewTestsPath => Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../SentenceStudio.Native.SwiftUIViews.Tests"));

    private const string BridgePropsFile = "SwiftUIBridge.props";

    // What a project file writes as the version of Microsoft.SwiftUI: the property, not a number.
    private static string BridgeVersion(XDocument project) =>
        project.Descendants("PackageVersion")
            .Single(item => item.Attribute("Include")?.Value == "Microsoft.SwiftUI")
            .Attribute("Version")?.Value ?? string.Empty;

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
