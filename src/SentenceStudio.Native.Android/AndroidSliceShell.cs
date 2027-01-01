using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Native;
using SentenceStudio.Services.Theme;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

internal sealed partial class AndroidSliceShell(MainActivity activity) : IDisposable
{
    private enum AccountEntry { SignIn, Register, Recovery }

    private readonly SemaphoreSlim _actions = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly MutableState<int> _revision = new(0);
    private DevicePreferencesThemeStore _appearanceStore =
        new(new AndroidPreferences(activity));
    private AppearanceSelection? _appearance;
    private ComposeScrollState _signInScroll = null!;
    private ComposeScrollState _onboardingScroll = null!;
    private ComposeScrollState _dashboardScroll = null!;
    private ComposeScrollState _planExplanationScroll = null!;
    private ComposeScrollState _quizScroll = null!;
    private ComposeScrollState _detailsScroll = null!;
    private AccountEntry _accountEntry;
    private bool _registrationComplete;
    private bool _resetSent;
    private int _onboardingStep;
    private int _onboardingMinutes = 15;
    private string _onboardingCefr = "A2";
    private string[] _suggestedNames = [];
    private bool _loadingSuggestedNames;
    private AndroidServiceHost? _host;

    /// <summary>
    /// The shell's log, to logcat and the on-phone file; logcat alone before the service host
    /// exists. Failures name the exception type only: a provider's message can carry request details.
    /// </summary>
    private ILogger ShellLog => _host?.ShellLogger ?? LogcatOnly;

    private static readonly ILogger LogcatOnly =
        new AndroidLogProvider().CreateLogger(typeof(AndroidSliceShell).FullName!);
    private IServiceScope? _scope;
    private NativeAuthPresenter? _auth;
    private NativeDashboardPresenter? _dashboard;
    private NativeSyncMonitor? _syncMonitor;
    private NativeQuizPresenter? _quiz;
    private AndroidQuizMedia? _media;
    private AndroidQuizPhotoDialog? _photoDialog;
    private FocusRequester? _photoFocus;
    private string? _photoFocusTurnId;
    private int _photoFocusRestoreVersion;
    private string? _displayedQuizTurnId;
    private bool _preview;
    private bool _disposed;

    internal NativeDestination Destination { get; private set; } = NativeDestination.SignIn;
    internal NativeAuthState Auth { get; private set; } =
        new(NativePhase.Idle, NativeDestination.SignIn);
    internal NativeDashboardState Dashboard { get; private set; } =
        new(NativePhase.Idle);
    internal NativeQuizState Quiz { get; private set; } =
        new(NativePhase.Idle, NativeDestination.VocabularyQuiz);
    internal MutableState<string> Email { get; } = new(string.Empty);
    internal MutableState<TextFieldValue> DisplayName { get; } =
        new(ComposeExtensions.NewTextFieldValue(string.Empty));
    internal MutableState<TextFieldValue> OnboardingName { get; } =
        new(ComposeExtensions.NewTextFieldValue(string.Empty));
    internal MutableState<string> NativeLanguage { get; } = new("English");
    internal MutableState<string> TargetLanguage { get; } = new("Korean");
    internal MutableState<string> Password { get; } = new(string.Empty);
    internal MutableState<string> ConfirmPassword { get; } = new(string.Empty);
    internal MutableState<bool> Remember { get; } = new(false);
    internal MutableState<bool> ShowPassword { get; } = new(false);
    internal MutableState<bool> ShowConfirmPassword { get; } = new(false);
    // The quiz's two fields. Each question has its own: a keyboard ends an open Korean syllable after the
    // answer is sent, and that must not land in the next question's field.
    internal MutableState<TextFieldValue> Answer { get; private set; } =
        new(ComposeExtensions.NewTextFieldValue(string.Empty));
    internal MutableState<TextFieldValue> Correction { get; private set; } =
        new(ComposeExtensions.NewTextFieldValue(string.Empty));
    internal MutableState<string> Error { get; } = new(string.Empty);
    internal MutableState<bool> Busy { get; } = new(false);

    internal void RefreshForUiMode() => Post(() =>
    {
        ApplyAppearanceFontScale();
        _revision.Value = unchecked(_revision.Value + 1);
    });

    private AppearanceSelection CurrentAppearance =>
        _appearance ??= _appearanceStore.TryLoad(out var stored)
            ? stored : AppearanceSelection.Default;

    private void UseAppearanceStore(bool preview)
    {
        _appearanceStore = new DevicePreferencesThemeStore(
            new AndroidPreferences(activity, preview));
        _appearance = null;
        ApplyAppearanceFontScale();
    }

    public void Start()
    {
        ApplyLaunchSystemBars();
        ApplyAppearanceFontScale();
        Execute(InitializeNormalAsync);
    }

    private async Task InitializeNormalAsync(CancellationToken cancellationToken)
    {
        try
        {
            _host = AndroidServiceHost.Create(activity);
            _scope = _host.CreateScope();
            // Before the session is restored, so the sync notice sees the owner arrive.
            StartNotices(_scope.ServiceProvider);
            // As iOS (AppController.StartSyncMonitor): the monitor syncs the writes the device
            // queues. Before the session is restored, so its confirmation sees the owner arrive.
            _syncMonitor = _scope.ServiceProvider.GetRequiredService<NativeSyncMonitor>();
            _syncMonitor.Changed += OnSyncStatusChanged;
            _media = _scope.ServiceProvider.GetRequiredService<AndroidQuizMedia>();
            _auth = _scope.ServiceProvider.GetRequiredService<NativeAuthPresenter>();
            _dashboard = _scope.ServiceProvider.GetRequiredService<NativeDashboardPresenter>();
            // The Study page shows Guided and Self study together, as on iOS.
            _dashboard.ShowsBothFocuses = true;
            _auth.StateChanged += OnAuthChanged;
            _dashboard.StateChanged += OnDashboardChanged;
            await HandleAuthAsync(await _auth.RestoreAsync(cancellationToken), cancellationToken);
        }
        finally
        {
            // A failed start shows Sign In with its error, never the launch look forever.
            Publish(EndLaunch);
        }
    }

    public bool HandleBack()
    {
        if (HandleNewWordBack())
            return true;
        if (HandleMoreBack())
            return true;
        if (HandleSettingsBack())
            return true;
        // Back closes the photo viewer or "How well you know this word" first:
        // that returns to the question.
        if (_photoDialog is not null
            || Destination == NativeDestination.VocabularyQuiz
                && Quiz.Overlay != NativeQuizOverlay.None)
        {
            DismissOverlay();
            return true;
        }
        if (HandleResourcesBack())
            return true;
        if (HandleTabRootBack())
            return true;
        if (Destination == NativeDestination.Onboarding
            && _onboardingStep > 0)
        {
            OnboardingPrevious();
            return true;
        }
        if (Destination == NativeDestination.SignIn
            && _accountEntry != AccountEntry.SignIn)
        {
            ReturnToSignIn();
            return true;
        }
        if (Destination == NativeDestination.Activity)
        {
            ExitActivity();
            return true;
        }
        if (!AndroidRoutePolicy.HandlesBack(Destination))
            return false;
        BackFromQuiz();
        return true;
    }

    internal bool HandlePhotoEscape()
    {
        if (_photoDialog is null
            || Quiz.Overlay != NativeQuizOverlay.FullscreenPhoto)
            return false;
        DismissOverlay();
        return true;
    }

    public void SignIn() => Execute(async cancellationToken =>
    {
        if (_auth is null)
            throw new InvalidOperationException("Authentication has not initialized.");
        Post(() => _accountDeletedNotice = false);
        var result = await _auth.SignInAsync(
            Email.Value.Trim(), Password.Value, rememberMe: Remember.Value,
            cancellationToken: cancellationToken);
        Post(() => Password.Value = string.Empty);
        await HandleAuthAsync(result, cancellationToken);
    });

    public void OpenRegistration() => Publish(() =>
    {
        _accountEntry = AccountEntry.Register;
        _registrationComplete = false;
        Password.Value = string.Empty;
        ConfirmPassword.Value = string.Empty;
        ShowPassword.Value = false;
        ShowConfirmPassword.Value = false;
        Error.Value = string.Empty;
    });

    public void OpenRecovery() => Publish(() =>
    {
        _accountEntry = AccountEntry.Recovery;
        _resetSent = false;
        Password.Value = string.Empty;
        Error.Value = string.Empty;
    });

    public void ReturnToSignIn() => Publish(() =>
    {
        _accountEntry = AccountEntry.SignIn;
        Password.Value = string.Empty;
        ConfirmPassword.Value = string.Empty;
        ShowPassword.Value = false;
        ShowConfirmPassword.Value = false;
        Error.Value = string.Empty;
    });

    public void RetryAuth() => Execute(async cancellationToken =>
    {
        if (_auth is null)
            throw new InvalidOperationException("Authentication has not initialized.");
        var result = Auth.UserId is null
            ? await _auth.RestoreAsync(cancellationToken)
            : await _auth.RetryReadinessAsync(cancellationToken);
        await HandleAuthAsync(result, cancellationToken);
    });

    public void SignOut() => Execute(async cancellationToken =>
    {
        Post(() =>
        {
            Remember.Value = false;
            ShowPassword.Value = false;
            ShowConfirmPassword.Value = false;
            Password.Value = string.Empty;
            ConfirmPassword.Value = string.Empty;
            ResetStudyBoard();
            ResetMoreScreens();
            _chooseSelector.Value = (int)ChooseSelector.None;
            ResetResources();
            ClearSamForAccountBoundary();
        });
#if DEBUG
        if (_preview)
        {
            if (_dashboard is not null)
                _dashboard.StateChanged -= OnDashboardChanged;
            if (_quiz is not null)
            {
                _quiz.StateChanged -= OnQuizChanged;
                _quiz.Dispose();
                _quiz = null;
            }
            _scope?.Dispose();
            _host?.Dispose();
            _scope = null;
            _host = null;
            _dashboard = null;
            _preview = false;
            UseAppearanceStore(preview: false);
            Publish(() => Destination = NativeDestination.SignIn);
            await InitializeNormalAsync(cancellationToken);
            return;
        }
#endif
        if (_auth is null)
            throw new InvalidOperationException("Authentication has not initialized.");
        await HandleAuthAsync(await _auth.SignOutAsync(cancellationToken), cancellationToken);
        _media?.ClearForSignedOut();
    });

#if DEBUG
    public void OpenDebugPreview() => Execute(async cancellationToken =>
    {
        if (_preview)
            return;
        if (_auth is not null)
            _auth.StateChanged -= OnAuthChanged;
        if (_dashboard is not null)
            _dashboard.StateChanged -= OnDashboardChanged;
        if (_quiz is not null)
        {
            _quiz.StateChanged -= OnQuizChanged;
            _quiz.Dispose();
            _quiz = null;
        }
        Post(ResetResources);
        Post(ResetMoreScreens);
        Post(DetachSam);
        StopNotices();
        DetachSyncMonitor();
        _scope?.Dispose();
        _host?.Dispose();
        _auth = null;
        _host = AndroidServiceHost.CreatePreview(activity);
        _scope = _host.CreateScope();
        _media = _scope.ServiceProvider.GetRequiredService<AndroidQuizMedia>();
        await DebugPreviewFixture.PrepareAsync(_host, _scope, cancellationToken);
        _dashboard = _scope.ServiceProvider.GetRequiredService<NativeDashboardPresenter>();
        _dashboard.ShowsBothFocuses = true;
        _dashboard.StateChanged += OnDashboardChanged;
        _preview = true;
        UseAppearanceStore(preview: true);
        ResetStudyBoard();
        Publish(() => Destination = NativeDestination.Dashboard);
        await _dashboard.LoadAsync(cancellationToken);
    });
#endif

    public void LoadPlan() => Execute(async cancellationToken =>
    {
        if (_dashboard is null)
            throw new InvalidOperationException("Dashboard has not initialized.");
        await _dashboard.LoadAsync(cancellationToken);
    });

    public void GeneratePlan() => Execute(async cancellationToken =>
    {
        if (_dashboard is null)
            throw new InvalidOperationException("Dashboard has not initialized.");
        await _dashboard.GenerateAsync(cancellationToken);
    });

    public void RefreshPlan() => Execute(async cancellationToken =>
    {
        if (_dashboard is null)
            throw new InvalidOperationException("Dashboard has not initialized.");
        await _dashboard.RefreshAsync(cancellationToken);
    });

    public void RegeneratePlan() => Execute(async cancellationToken =>
    {
        if (_dashboard is null)
            throw new InvalidOperationException("Dashboard has not initialized.");
        await _dashboard.RegenerateAsync(cancellationToken);
    });

    /// <summary>
    /// A Vocabulary Review plan card. A refused selection, or a quiz that opens as unavailable
    /// (the card's skill was archived, its row changed), goes back to the reloaded plan with the
    /// card named, as iOS OpenPlanCard does through the shared OpenQuizCardAsync.
    /// </summary>
    private void OpenQuizCard(NativePlanCard card) => Execute(async cancellationToken =>
    {
        if (_dashboard is null || _scope is null)
            throw new InvalidOperationException("The assigned plan is not available.");
        Publish(() => BeginVisit(card));
        var result = await _dashboard.OpenQuizCardAsync(card,
            launch => OpenQuizPageAsync(launch, cancellationToken),
            () => Publish(() =>
            {
                Quiz = new(NativePhase.Idle, NativeDestination.VocabularyQuiz);
                _displayedQuizTurnId = null;
                ResetQuizHeadState();
                Destination = NativeDestination.Dashboard;
            }), cancellationToken);
        if (result.Opened is { } opened)
            await ApplyQuizStateAsync(opened, cancellationToken);
    });

    public void OpenChooseOwnQuiz() => Execute(async cancellationToken =>
    {
        if (_dashboard is null || _scope is null
            || Dashboard.Mode != NativeDashboardMode.ChooseOwn)
            return;
        var selection = await _dashboard.SelectChooseOwnQuizAsync(cancellationToken);
        if (selection is null)
            return;
        var launch = await _scope.ServiceProvider
            .GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(selection.UserId, selection.ResourceIds,
                selection.SkillId, selection.DueOnly,
                selection.FocusVocabularyIds, cancellationToken);
        if (launch is null)
        {
            ShowError(Localize("NativeDashboard_SelectionUnavailable"));
            return;
        }
        // The combination enters Recent on every client (StudyDayData).
        await _dashboard.RecordSelfStudyAsync(selection, cancellationToken);
        await StartQuizAsync(launch, cancellationToken);
    });

    private async Task StartQuizAsync(NativeQuizLaunch launch, CancellationToken cancellationToken)
    {
        Publish(() => BeginVisit(null));
        await ApplyQuizStateAsync(await OpenQuizPageAsync(launch, cancellationToken), cancellationToken);
    }

    /// <summary>Opens the quiz page and returns its first state; the caller decides whether to show it.</summary>
    private Task<NativeQuizState> OpenQuizPageAsync(NativeQuizLaunch launch, CancellationToken cancellationToken)
    {
        if (_scope is null)
            throw new InvalidOperationException("The quiz services are not available.");
        global::Android.Util.Log.Info("SentenceStudio.Native", "Native Android quiz opening.");
        if (_quiz is null)
        {
            _quiz = _scope.ServiceProvider.GetRequiredService<NativeQuizPresenter>();
            _quiz.StateChanged += OnQuizChanged;
        }
        _quizLaunch = launch;
        Publish(() =>
        {
            Answer = new(ComposeExtensions.NewTextFieldValue(string.Empty));
            Correction = new(ComposeExtensions.NewTextFieldValue(string.Empty));
            ResetQuizHeadState();
            Quiz = new(NativePhase.Loading, NativeDestination.VocabularyQuiz);
            Destination = NativeDestination.VocabularyQuiz;
        });
        return _quiz.OpenAsync(launch, cancellationToken);
    }

    public void ResumeQuiz() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(
            await RequiredQuiz().ResumeAsync(cancellationToken), cancellationToken));

    public void StartFreshQuiz() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(
            await RequiredQuiz().StartFreshAsync(cancellationToken), cancellationToken));

    public void AnswerQuiz(string response)
    {
        var turnId = Quiz.TurnId;
        Execute(cancellationToken => AnswerQuizAsync(response, turnId, cancellationToken));
    }

    private async Task AnswerQuizAsync(string response, string? turnId, CancellationToken cancellationToken)
    {
        // A second tap or Return waits behind the first and then finds the question answered.
        if (RequiredQuiz().State is not { Phase: NativePhase.Ready } current || current.TurnId != turnId)
            return;
        if (Quiz is { Phase: NativePhase.Ready, Mode: "MultipleChoice" })
            Publish(() => Quiz = Quiz with { SelectedAnswer = response });
        var state = await RequiredQuiz().AnswerAsync(response, cancellationToken);
        NoteQuizResult(AndroidQuizFailedCommand.Answer, state);
        await ApplyQuizStateAsync(state, cancellationToken);
        AdvanceAfter(state, turnId);
    }

    public void SubmitTextAnswer()
    {
        if (!Busy.Value && Quiz is { Phase: NativePhase.Ready, CanSubmit: true } && !string.IsNullOrWhiteSpace(Answer.Value.Text))
            AnswerQuiz(Answer.Value.Text);
    }

    // Scoped to the displayed feedback turn: a repeated Next is ignored instead of stopping
    // the next turn's audio and being refused.
    public void NextQuestion() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(Quiz.TurnId is { } displayed
            ? await RequiredQuiz().NextAsync(displayed, cancellationToken)
            : await RequiredQuiz().NextAsync(cancellationToken), cancellationToken));

    public void SubmitCorrection()
    {
        if (Busy.Value || !Quiz.RequiresCorrection || string.IsNullOrWhiteSpace(Correction.Value.Text))
            return;
        var turnId = Quiz.TurnId;
        Execute(async cancellationToken =>
        {
            if (RequiredQuiz().State is not { RequiresCorrection: true } current || current.TurnId != turnId)
                return;
            var state = await RequiredQuiz().SubmitCorrectionAsync(Correction.Value.Text ?? string.Empty, cancellationToken);
            NoteQuizResult(AndroidQuizFailedCommand.Correction, state);
            await ApplyQuizStateAsync(state, cancellationToken);
            AdvanceAfter(state, turnId);
        });
    }

    public void OverrideQuiz() => Execute(async cancellationToken =>
    {
        var turnId = Quiz.TurnId;
        var state = await RequiredQuiz().OverrideAsCorrectAsync(cancellationToken);
        NoteQuizResult(AndroidQuizFailedCommand.Override, state);
        await ApplyQuizStateAsync(state, cancellationToken);
        AdvanceAfter(state, turnId);
    });

    public void ContinueRound() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(
            await RequiredQuiz().ContinueRoundAsync(cancellationToken), cancellationToken));

    // Finishes the quiz as Done does and opens one of fresh words (issue 530).
    public void FreshWordsQuiz() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(
            await RequiredQuiz().StartFreshWordsAsync(cancellationToken), cancellationToken));

    public void DoneQuiz() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(
            await RequiredQuiz().DoneAsync(cancellationToken), cancellationToken));

    public void OpenPhoto()
    {
        if (Busy.Value || !AndroidQuizPhotoPolicy.CanOpenFullScreen(Quiz)
            || !_preview && !HasDashboardOwner(Auth.UserId))
            return;
        var state = RequiredQuiz().OpenPhoto();
        if (state.Overlay != NativeQuizOverlay.FullscreenPhoto)
        {
            ApplyQuizState(state);
            return;
        }
        if (state.Prompt?.PhotoUri is not { } uri || _media is null
            || !_media.TryGetPhoto(state.Prompt.Photo, out var bitmap) || bitmap is null)
        {
            ApplyQuizState(RequiredQuiz().DismissOverlay());
            ShowError(Localize(NativeText.QuizUnavailable));
            return;
        }
        if (ShowPhotoDialog(bitmap, state.TurnId, uri, state.Phase))
            ApplyQuizState(state);
        else
            ApplyQuizState(RequiredQuiz().DismissOverlay());
    }

    private bool ShowPhotoDialog(
        global::Android.Graphics.Bitmap bitmap, string? turnId, string photoUri,
        NativePhase openedPhase)
    {
        var ownerId = Auth.UserId;
        if (string.IsNullOrWhiteSpace(turnId)
            || string.IsNullOrWhiteSpace(ownerId))
            return false;
        AndroidQuizPhotoDialog? viewer = null;
        try
        {
            viewer = new AndroidQuizPhotoDialog(
                activity, bitmap, ownerId, turnId, photoUri, openedPhase,
                Localize("Common_Close"), Localize(NativeText.QuizPhoto),
                Localize("VocabQuiz_FullscreenPhoto"),
                () => OnPhotoDismissed(viewer!));
            _photoDialog?.Dispose();
            _photoDialog = viewer;
            _photoFocusTurnId = turnId;
            return true;
        }
        catch (Exception ex)
        {
            viewer?.Dispose();
            _photoDialog = null;
            _photoFocusTurnId = null;
            ShowFailure(ex);
            return false;
        }
    }

    private void OnPhotoDismissed(AndroidQuizPhotoDialog viewer)
    {
        if (!ReferenceEquals(_photoDialog, viewer))
            return;
        _photoDialog = null;
        viewer.Dispose();
        if (_quiz?.State.Overlay == NativeQuizOverlay.FullscreenPhoto)
            ApplyQuizState(_quiz.DismissOverlay());
        QueuePhotoFocusRestore();
    }

    public void DismissOverlay()
    {
        var viewer = _photoDialog;
        _photoDialog = null;
        viewer?.Dispose();
        var details = _quiz?.State.Overlay == NativeQuizOverlay.LearningDetails;
        if (_quiz?.State.Overlay is not (null or NativeQuizOverlay.None))
            ApplyQuizState(_quiz.DismissOverlay());
        if (viewer is not null)
            QueuePhotoFocusRestore();
        if (details)
            QueueDetailsFocusRestore();
    }

    private void ClosePhotoDialogWithoutRestore()
    {
        var viewer = _photoDialog;
        _photoDialog = null;
        _photoFocusTurnId = null;
        viewer?.Dispose();
    }

    private void QueuePhotoFocusRestore()
    {
        var turn = _photoFocusTurnId;
        _photoFocusTurnId = null;
        if (turn is null)
            return;
        Publish(() =>
        {
            if (Destination == NativeDestination.VocabularyQuiz
                && HasDashboardOwner(Auth.UserId)
                && Quiz.TurnId == turn
                && AndroidQuizPhotoPolicy.CanOpenFullScreen(Quiz))
                _photoFocusRestoreVersion++;
        });
    }

    // Manual playback stops a running autoplay itself (presenter), and only when it runs.
    public void PlayPrompt() => Execute(async cancellationToken =>
        await ApplyQuizStateAsync(
            await RequiredQuiz().PlayPromptAsync(cancellationToken), cancellationToken));

    public void SetPhotoVisible(bool visible) => Execute(async cancellationToken =>
    {
        var turnId = Quiz.TurnId;
        if (turnId is not null)
            await ApplyQuizStateAsync(
                await RequiredQuiz().SetPhotoVisibleAsync(
                    visible, turnId, cancellationToken), cancellationToken);
    });

    /// <summary>Goes on by itself after a right answer. A wrong choice waits for Next.</summary>
    private void AdvanceAfter(NativeQuizState state, string? turnId)
    {
        if (!_preview && state is { Phase: NativePhase.Feedback, RequiresCorrection: false, WaitsForNext: false } && state.TurnId == turnId)
            _ = AutoAdvanceAsync(turnId);
    }

    private async Task AutoAdvanceAsync(string? turnId)
    {
        if (turnId is null || _quiz is null)
            return;
        var quiz = _quiz;
        var owner = Auth.UserId;
        try
        {
            var state = await quiz.AutoAdvanceAsync(_lifetime.Token);
            await _actions.WaitAsync(_lifetime.Token);
            try
            {
                // Source and iOS: the advance closes what is open over the question.
                if (!_disposed && ReferenceEquals(_quiz, quiz)
                    && Auth.UserId == owner
                    && AndroidRoutePolicy.HandlesBack(Destination)
                    && state is { Phase: NativePhase.Feedback,
                        Overlay: not NativeQuizOverlay.None }
                    && state.TurnId == turnId)
                {
                    ClosePhotoDialogWithoutRestore();
                    _detailsFocusTurnId = null;
                    if (quiz.State is { Phase: NativePhase.Feedback,
                            Overlay: not NativeQuizOverlay.None }
                        && quiz.State.TurnId == turnId)
                        quiz.DismissOverlay();
                    state = quiz.State is { Phase: NativePhase.Feedback,
                            Overlay: NativeQuizOverlay.None }
                        && quiz.State.TurnId == turnId
                            ? await quiz.NextAsync(turnId, _lifetime.Token)
                            : quiz.State;
                }
                if (!_disposed && ReferenceEquals(_quiz, quiz)
                    && Auth.UserId == owner
                    && AndroidRoutePolicy.HandlesBack(Destination))
                    await ApplyQuizStateAsync(state, _lifetime.Token);
            }
            finally
            {
                _actions.Release();
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    private NativeQuizPresenter RequiredQuiz() => _quiz
        ?? throw new InvalidOperationException("No assigned quiz has been opened.");

    private async Task HandleAuthAsync(
        NativeAuthState state, CancellationToken cancellationToken)
    {
        Publish(() =>
        {
            if (Auth.UserId != state.UserId)
            {
                ClosePhotoDialogWithoutRestore();
                _media?.ClearForSignedOut();
                Dashboard = new(NativePhase.Loading);
                Quiz = new(NativePhase.Idle, NativeDestination.VocabularyQuiz);
                _displayedQuizTurnId = null;
                ResetQuizHeadState();
                ResetStudyBoard();
                ResetMoreScreens();
                _chooseSelector.Value = (int)ChooseSelector.None;
                ResetResources();
                ClearSamForAccountBoundary();
                ReleaseActivity();
                // A reload armed on the return to the app was for the last account's Study.
                _studyReload.Disarm();
            }
            Auth = state;
            Destination = AndroidRoutePolicy.AfterAuth(state);
            // Sign-in is resolved: Study shows at once (its plan loads in place), or Sign In.
            EndLaunch();
            if (Destination != NativeDestination.SignIn)
            {
                _accountEntry = AccountEntry.SignIn;
                Password.Value = string.Empty;
                ConfirmPassword.Value = string.Empty;
            }
        });
        if (state.Phase == NativePhase.Ready
            && state.Destination == NativeDestination.Dashboard)
        {
            if (_dashboard is not null)
                await _dashboard.LoadAfterSignInAsync(cancellationToken);
            Post(RefreshSamAvailability);
            // So that the Library opens with its counts and its mountain, not on a wait for them.
            Post(RefreshLibrary);
            // The owner's display language applies at sign-in and restore (issue 855).
            await RefreshProfileSummaryAsync();
        }
        else if (state.Phase == NativePhase.Ready
            && state.Destination == NativeDestination.Onboarding)
            await LoadOnboardingAsync(state.UserId, cancellationToken);
    }

    private async Task ApplyQuizStateAsync(
        NativeQuizState state, CancellationToken cancellationToken)
    {
        // A requested photo this head cannot draw is reported, so the presenter
        // falls back to the configured text or audio prompt.
        if (AndroidQuizPhotoPolicy.ShowsThumbnail(state)
            && state.TurnId is { } turnId
            && (_media is null || !_media.TryGetPhoto(state.Prompt!.Photo, out _)))
            state = await RequiredQuiz().PhotoFailedAsync(turnId, cancellationToken);
        ApplyQuizState(state);
        if (state.Destination == NativeDestination.TodaysPlan
            && state.Phase == NativePhase.Ready)
            await ReturnToStudyAsync(cancellationToken);
    }

    private void ApplyQuizState(NativeQuizState state)
    {
        Publish(() =>
        {
            UpdateQuizState(state);
            Destination = AndroidRoutePolicy.AfterQuiz(state);
        });
    }

    private void OnAuthChanged(NativeAuthState state) => Publish(() =>
    {
        if (Auth.UserId != state.UserId)
        {
            ClosePhotoDialogWithoutRestore();
            _media?.ClearForSignedOut();
            Dashboard = new(NativePhase.Loading);
            _dashboardToasts?.Reset();
            Quiz = new(NativePhase.Idle, NativeDestination.VocabularyQuiz);
            _displayedQuizTurnId = null;
            ResetQuizHeadState();
            ResetStudyBoard();
            ResetMoreScreens();
            _chooseSelector.Value = (int)ChooseSelector.None;
            ResetResources();
            ClearSamForAccountBoundary();
            ReleaseActivity();
            _studyReload.Disarm();
        }
        Auth = state;
    });
    private void OnDashboardChanged(NativeDashboardState state) =>
        Publish(() =>
        {
            var language = Dashboard.TargetLanguage;
            Dashboard = _preview || HasDashboardOwner(Auth.UserId)
                ? _dashboard?.State ?? state
                : new(NativePhase.Blocked, ErrorKey: NativeText.PlanError);
            FollowMountainLanguage(language, Dashboard.TargetLanguage);
            FollowStudyMountain();
        });
    private void OnQuizChanged(NativeQuizState state) =>
        Publish(() => UpdateQuizState(_preview || HasDashboardOwner(Auth.UserId)
            ? _quiz?.State ?? state
            : new(NativePhase.Blocked, NativeDestination.VocabularyQuiz,
                ErrorKey: NativeText.QuizUnavailable)));

    private void UpdateQuizState(NativeQuizState state)
    {
        if (_photoDialog is { } viewer
            && !AndroidQuizPhotoPresentationPolicy.CanPresent(
                state, Auth.UserId, viewer.OwnerId, viewer.TurnId,
                viewer.PhotoUri, viewer.OpenedPhase))
            ClosePhotoDialogWithoutRestore();
        RestoreSentenceDraft(state);
        if (AndroidQuizInputPolicy.ShouldClearForNewTurn(_displayedQuizTurnId, state))
        {
            Answer = new(ComposeExtensions.NewTextFieldValue(string.Empty));
            Correction = new(ComposeExtensions.NewTextFieldValue(string.Empty));
            _displayedQuizTurnId = state.TurnId;
        }
        else if (state.Phase is NativePhase.ResumeChoice or NativePhase.Summary
            || state.Destination == NativeDestination.TodaysPlan)
        {
            _displayedQuizTurnId = null;
        }
        Quiz = state;
        ScheduleChoicesReveal(state);
        NoteQuizPicture(state);
        NoteQuiz(state);
    }

    private void Execute(Func<CancellationToken, Task> action) => _ = ExecuteAsync(action);

    private async Task ExecuteAsync(Func<CancellationToken, Task> action)
    {
        var entered = false;
        try
        {
            await _actions.WaitAsync(_lifetime.Token);
            entered = true;
            Post(() =>
            {
                Busy.Value = true;
                Error.Value = string.Empty;
            });
            await action(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
        finally
        {
            if (entered)
            {
                Post(() =>
                {
                    Busy.Value = false;
                    ReloadStudyIfDue();
                });
                _actions.Release();
            }
        }
    }

    private void ShowFailure(Exception ex)
    {
        if (ex is InvalidOperationException
            && ex.Message.Contains("pending migrations", StringComparison.OrdinalIgnoreCase))
            global::Android.Util.Log.Error("SentenceStudio.Native",
                "Android SQLite migration preflight refused startup; existing data was not reset.");
        else
            global::Android.Util.Log.Error(
                "SentenceStudio.Native", $"Android journey failed ({ex.GetType().Name}).");
        ShowError(Localize(NativeText.UnexpectedError));
    }

    private void ShowError(string message) => Post(() => Error.Value = message);

    private void Publish(Action update) => Post(() =>
    {
        update();
        ApplyPublishedState();
    });

    private void ApplyPublishedState()
    {
        if (_photoDialog is not null
            && Destination != NativeDestination.VocabularyQuiz)
            ClosePhotoDialogWithoutRestore();
        NoteActivityPractice();
        FollowLibrary();
        activity.UpdateBackHandling(IsMoreScreenOpen
            || IsNewWordShown
            || IsSortingShown
            || HandlesTabRootBack
            || AndroidRoutePolicy.HandlesBack(Destination)
            || Destination == NativeDestination.Activity
            || _photoDialog is not null
            || IsResourceFormOpen
            || Destination == NativeDestination.Resources
            || Destination == NativeDestination.Onboarding
                && _onboardingStep > 0
            || Destination == NativeDestination.SignIn
                && _accountEntry != AccountEntry.SignIn);
        _revision.Value = unchecked(_revision.Value + 1);
        RunPendingSamPlanRefresh();
    }

    private void Post(Action update)
    {
        if (!_disposed)
            activity.RunOnUiThread(() =>
            {
                if (!_disposed)
                    update();
            });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        if (_auth is not null)
            _auth.StateChanged -= OnAuthChanged;
        if (_dashboard is not null)
            _dashboard.StateChanged -= OnDashboardChanged;
        if (_quiz is not null)
        {
            _quiz.StateChanged -= OnQuizChanged;
            _quiz.Dispose();
        }
        ClosePhotoDialogWithoutRestore();
        ReleaseActivity();
        _activityToasts?.Dispose();
        _importToasts?.Dispose();
        _channelToasts?.Dispose();
        ResetResources();
        ResetMoreScreens();
        DetachSam();
        StopNotices();
        _noticeToasts?.Dispose();
        DetachSyncMonitor();
        _scope?.Dispose();
        _host?.Dispose();
        _lifetime.Dispose();
    }

    /// <summary>
    /// The monitor reports a sync's outcome on its own thread: the Study caption ("Sync is
    /// pending") follows the owner's pending writes on the UI thread, without reloading Study.
    /// </summary>
    private void OnSyncStatusChanged(string owner, NativeSyncStatus status) =>
        Post(() =>
        {
            _dashboard?.RefreshPendingSync();
            // What came from another device is in the Library and on the mountain at once.
            if (_tab == ShellTab.Library && !IsRunOpen)
                RefreshLibrary();
            else if (_tab == ShellTab.Study && !IsRunOpen)
                FollowStudyMountain();
        });

    private void DetachSyncMonitor()
    {
        if (_syncMonitor is not null)
            _syncMonitor.Changed -= OnSyncStatusChanged;
        _syncMonitor = null;
    }
}
