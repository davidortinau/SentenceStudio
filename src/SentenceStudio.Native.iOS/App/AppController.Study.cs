using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.App;

// Study (Today's plan) and the vocabulary quiz, driven by the shared presenters.
internal sealed partial class AppController
{
    private NativeDashboardPresenter? _dashboard;
    private string? _dashboardOwner;
    private NativeQuizPresenter? _quiz;
    private NativeQuizLaunch? _quizLaunch;
    private ActivityHost? _quizHost;
    private CancellationTokenSource? _autoAdvance;
    private CancellationTokenSource? _autoPlay;
    // A sample sentence arrived while a command was running (ApplySentenceHintIfPending).
    private bool _sentenceHintResultPending;
    private string? _autoPlayTurnId;
    private CancellationTokenSource? _choicesReveal;
    private string? _choicesRevealTurnId;
    private string? _photoShownTurn;
    private bool _leavePending;

    internal NativeDashboardState Dashboard { get; private set; } = new(NativePhase.Loading);
    internal NativeQuizState? Quiz { get; private set; }
    internal bool IsQuizOpen => Quiz is not null;
    internal string QuizAnswer { get; private set; } = string.Empty;
    internal string SentenceInput { get; private set; } = string.Empty;
    internal bool QuizCorrectionCompleted { get; private set; }

    // Loads Study once per signed-in owner; the presenter resolves the owner from the user scope.
    private async Task LoadDashboardIfNeededAsync()
    {
        if (!HasAuthenticatedShell || _services is null || _disposed)
            return;
        if (_dashboard is null)
        {
            _dashboard = _services.Provider.GetRequiredService<NativeDashboardPresenter>();
            // The Study screen shows Guided and Self study together.
            _dashboard.ShowsBothFocuses = true;
            _dashboard.StateChanged += OnDashboardChanged;
        }
        if (_dashboardOwner == Auth.UserId)
            return;
        _dashboardOwner = Auth.UserId;
        _dashboardPlanToast = null;
        Dashboard = new(NativePhase.Loading);
        Publish();
        Dashboard = await _dashboard.LoadAfterSignInAsync(_lifetime.Token);
        StartupClock.MarkOnce(_logger, $"Study loaded ({Dashboard.Phase})", 0);
        // Source ApplicationController.cs:332: Sam's availability and persona name after sign-in.
        RunSam(sam => sam.RefreshAvailabilityAsync(_lifetime.Token));
    }

    private void StartDashboardIfNeeded()
    {
        if (HasAuthenticatedShell && _dashboardOwner != Auth.UserId && !IsBusy)
            Run(LoadDashboardIfNeededAsync);
    }

    private void OnDashboardChanged(NativeDashboardState state)
    {
        Dashboard = state;
        Publish();
    }

    internal void GeneratePlan() => Run(async () =>
        Dashboard = await _dashboard!.GenerateAsync(_lifetime.Token));

    internal bool DashboardStarterBusy { get; private set; }
    internal string? DashboardStarterErrorKey { get; private set; }

    // Source ApplicationController.CreateDashboardStarterAsync: a new learner makes the owned
    // starter resource, and the Dashboard loads again.
    internal void CreateDashboardStarter()
    {
        if (_services is null || _dashboard is not { } dashboard || !Dashboard.IsNewUser
            || DashboardStarterBusy || IsBusy)
            return;
        DashboardStarterErrorKey = null;
        DashboardStarterBusy = true;
        Run(async () =>
        {
            try
            {
                // Something to study may have been added just now: then there is no starter to make.
                await Task.WhenAny(_leavingStart);
                if (!Dashboard.IsNewUser)
                    return;
                if (Auth.UserId is not { Length: > 0 } owner)
                {
                    DashboardStarterErrorKey = "Dashboard_StarterCreateFailed";
                    return;
                }
                var profile = await _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>()
                    .GetByIdAsync(owner, _lifetime.Token);
                if (profile is null)
                {
                    DashboardStarterErrorKey = "Dashboard_StarterCreateFailed";
                    return;
                }
                if (string.IsNullOrWhiteSpace(profile.TargetLanguage))
                {
                    // Source Index.razor:804-811: no target language sends the learner to onboarding.
                    if (!await RouteToOnboardingForMissingTargetLanguageAsync())
                        DashboardStarterErrorKey = "NativeResources_SetTargetLanguage";
                    return;
                }
                var created = await _services.Provider.GetRequiredService<NativeResourcePresenter>()
                    .CreateStarterAsync(_lifetime.Token);
                if (created.ErrorKey == "NativeResources_SetTargetLanguage"
                    && await RouteToOnboardingForMissingTargetLanguageAsync())
                    return;
                if (created.Result is NativeResourceMutationResult.Success
                    or NativeResourceMutationResult.AlreadyPresent)
                {
                    if (created.Result == NativeResourceMutationResult.Success)
                        await dashboard.EnsureStarterSkillAsync(_lifetime.Token);
                    Dashboard = await dashboard.LoadAsync(_lifetime.Token);
                }
                else
                    DashboardStarterErrorKey = created.ErrorKey switch
                    {
                        "Resources_SetNativeLanguage"
                            or "NativeResources_SetTargetLanguage"
                            or "NativeResources_SavedReloadError" => created.ErrorKey,
                        _ => "Dashboard_StarterCreateFailed"
                    };
            }
            catch (OperationCanceledException) when (_disposed)
            {
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Owned starter resource could not be opened.");
                DashboardStarterErrorKey = "Dashboard_StarterCreateFailed";
            }
            finally
            {
                DashboardStarterBusy = false;
            }
        });
    }

    /// <summary>Loads Study again with a sync: the automatic reload after the app returns.</summary>
    internal void RefreshDashboard()
    {
        if (_disposed || IsBusy || _dashboard is null)
            return;
        Run(async () => Dashboard = await _dashboard.RefreshAsync(_lifetime.Token));
    }

    /// <summary>Source CanRegeneratePlan: Today's Plan, ready, and not busy.</summary>
    internal bool CanRegeneratePlan =>
        Dashboard.Mode == NativeDashboardMode.TodaysPlan && Dashboard.Phase == NativePhase.Ready && !IsBusy;

    // Kept apart from Dashboard: a reload after the regenerate (sync) replaces the state.
    private NativeMessage? _dashboardPlanToast;
    private long _dashboardPlanToastClosedId;

    /// <summary>What Regenerate Plan did (same plan, or a changed one), until its timer or a tap closes it.</summary>
    internal NativeMessage? DashboardPlanToast =>
        _dashboardPlanToast is { } toast && toast.Id > _dashboardPlanToastClosedId ? toast : null;

    internal void CloseDashboardPlanToast(long id)
    {
        if (id <= _dashboardPlanToastClosedId)
            return;
        _dashboardPlanToastClosedId = id;
        Publish();
    }

    internal void RegeneratePlan()
    {
        if (_dashboard is null)
            return;
        Run(async () =>
        {
            Dashboard = await _dashboard.RegenerateAsync(_lifetime.Token);
            _dashboardPlanToast = Dashboard.PlanNotice;
        });
    }

    internal void OpenPlanCard(string cardId)
    {
        if (_dashboard is null || IsQuizOpen || IsActivityOpen || IsStudyPairsOpen
            || Dashboard.Cards.IsDefaultOrEmpty
            || Dashboard.Cards.FirstOrDefault(card => card.Id == cardId) is not { } card)
            return;
        if (card.Activity != PlanActivityType.VocabularyReview)
        {
            if (ActivityPages.Supports(card.Activity))
            {
                Run(() => OpenActivityCardAsync(card));
            }
            return;
        }
        Run(async () =>
        {
            BeginVisit(card);
            var result = await _dashboard.OpenQuizCardAsync(card, OpenQuizPageAsync, () =>
            {
                CloseQuiz();
                Publish();
            }, _lifetime.Token);
            if (result.Recovered is { } recovered)
                Dashboard = recovered;
            else if (result.Opened is { } opened)
                SetQuiz(opened);
        });
    }

    private async Task StartQuizAsync(NativeQuizLaunch launch)
    {
        BeginVisit(null);
        SetQuiz(await OpenQuizPageAsync(launch));
    }

    /// <summary>Opens the quiz page and returns its first state; the caller decides whether to show it.</summary>
    private async Task<NativeQuizState> OpenQuizPageAsync(NativeQuizLaunch launch)
    {
        PrepareQuizPage(launch);
        return await _quiz!.OpenAsync(launch, _lifetime.Token);
    }

    private void PrepareQuizPage(NativeQuizLaunch launch)
    {
        CancelQuizTimers();
        _quiz?.Dispose();
        _quiz = _services!.Provider.GetRequiredService<NativeQuizPresenter>();
        _quizLaunch = launch;
        ClearQuizInput();
        Quiz = new(NativePhase.Loading, NativeDestination.VocabularyQuiz);
        _logger?.LogInformation("NEXT_QUIZ opening.");
        Publish();
    }

    /// <summary>What the shared activity screens need of the app. The quiz runs in this controller, so it opens nothing.</summary>
    internal ActivityHost QuizHost => _quizHost ??= new(null!, Publish, FinishQuiz, null, _lifetime.Token, () => Style,
        () => IsHingePartlyOpen, () => null, _ => { });

    /// <summary>Takes what was typed; the line draws the screen again when it has to.</summary>
    internal bool TypeQuizAnswer(string value)
    {
        QuizAnswer = value;
        return false;
    }

    internal bool TypeSentence(string value)
    {
        SentenceInput = value;
        return false;
    }

    internal void SelectQuizChoice(string value)
    {
        if (_quiz is not { } quiz || Quiz is not { Phase: NativePhase.Ready, CanSubmit: true })
            return;
        Quiz = Quiz with { SelectedAnswer = value };
        Run(async () =>
        {
            SetQuiz(await quiz.AnswerAsync(value, _lifetime.Token));
            ScheduleAutoAdvance();
        });
    }

    internal void SubmitQuizText()
    {
        if (_quiz is not { } quiz || Quiz is not { Phase: NativePhase.Ready, CanSubmit: true }
            || string.IsNullOrWhiteSpace(QuizAnswer))
            return;
        Run(async () =>
        {
            SetQuiz(await quiz.AnswerAsync(QuizAnswer, _lifetime.Token));
            QuizCorrectionCompleted = false;
            if (Quiz!.RequiresCorrection)
                QuizAnswer = string.Empty;
            ScheduleAutoAdvance();
        });
    }

    internal void SubmitQuizCorrection()
    {
        if (_quiz is not { } quiz || Quiz is not { RequiresCorrection: true }
            || string.IsNullOrWhiteSpace(QuizAnswer))
            return;
        Run(async () =>
        {
            SetQuiz(await quiz.SubmitCorrectionAsync(QuizAnswer, _lifetime.Token));
            if (!Quiz!.RequiresCorrection)
                QuizCorrectionCompleted = Quiz.Phase == NativePhase.Feedback;
            ScheduleAutoAdvance();
        });
    }

    internal void OverrideQuizAsCorrect()
    {
        if (_quiz is not { } quiz)
            return;
        CancelAutoAdvance();
        Run(async () =>
        {
            SetQuiz(await quiz.OverrideAsCorrectAsync(_lifetime.Token));
            ScheduleAutoAdvance();
        });
    }

    internal void PlayQuizPrompt()
    {
        if (_quiz is not { } quiz)
            return;
        Run(async () => SetQuiz(await quiz.PlayPromptAsync(_lifetime.Token)));
    }

    internal void PlayQuizChoiceAudio(int index)
    {
        if (_quiz is not { } quiz || Quiz?.TurnId is not { } turn)
            return;
        Run(async () => SetQuiz(await quiz.PlayAnswerChoiceAsync(index, turn, _lifetime.Token)));
    }

    internal void RevealQuizChoices()
    {
        if (Quiz is not { ChoicesHidden: true })
            return;
        SetQuizOverlay(presenter => presenter.RevealChoices());
    }

    // Issue 789: a hidden question with a reveal delay shows its options by itself. One timer per
    // turn; the learner showing them first, the next turn or leaving the quiz cancels it.
    private void ScheduleChoicesReveal(NativeQuizState state)
    {
        if (!state.ChoicesHidden || state.ChoicesRevealDelayMs <= 0
            || state.TurnId is not { } turn)
        {
            if (!state.ChoicesHidden)
                CancelChoicesReveal();
            return;
        }
        if (_choicesRevealTurnId == turn)
            return;
        CancelChoicesReveal();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _choicesReveal = cancellation;
        _choicesRevealTurnId = turn;
        RunChoicesRevealAsync(turn, state.ChoicesRevealDelayMs, cancellation).Observe(error =>
            _logger?.LogError(error, "NEXT_QUIZ timed choices reveal failed."));
    }

    private async Task RunChoicesRevealAsync(
        string turn, int delayMs, CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(delayMs, cancellation.Token);
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (_disposed || cancellation.IsCancellationRequested || _quiz is not { } quiz
                    || Quiz is not { ChoicesHidden: true } current || current.TurnId != turn)
                    return;
                SetQuiz(quiz.RevealChoices(turn));
                Publish();
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    private void CancelChoicesReveal()
    {
        _choicesReveal?.Cancel();
        _choicesReveal = null;
        _choicesRevealTurnId = null;
    }

    internal void ToggleQuizSentenceHints()
    {
        if (_quiz is not { } quiz || Quiz is not { CanShowSentenceHints: true })
            return;
        var wasWriting = Quiz.SentenceHintWriting;
        SetQuizOverlay(presenter => presenter.ToggleSentenceHints());
        // The word has no stored sentence: one is written beside the quiz, not as a busy
        // action, so the learner can answer meanwhile.
        if (!wasWriting && Quiz is { SentenceHintWriting: true, TurnId: { } turn })
            RunSentenceHintAsync(quiz, turn).Observe(error =>
                _logger?.LogError(error, "NEXT_QUIZ sample sentence request failed."));
    }

    private async Task RunSentenceHintAsync(NativeQuizPresenter quiz, string turnId)
    {
        try
        {
            var state = await quiz.WriteSentenceHintAsync(turnId, _lifetime.Token);
            if (_disposed || !ReferenceEquals(_quiz, quiz))
                return;
            if (IsBusy)
            {
                // The command running now may hand back a state from before this result.
                _sentenceHintResultPending = true;
                return;
            }
            if (!ReferenceEquals(quiz.State, state))
                return;
            Quiz = state;
            Publish();
        }
        catch (OperationCanceledException) when (
            _lifetime.IsCancellationRequested || _disposed || !ReferenceEquals(_quiz, quiz))
        {
        }
    }

    /// <summary>
    /// After a command: the sample sentence that arrived while it ran, for the question still
    /// on screen. Only the sentence fields are taken from the presenter.
    /// </summary>
    private void ApplySentenceHintIfPending()
    {
        if (!_sentenceHintResultPending)
            return;
        _sentenceHintResultPending = false;
        if (_quiz?.State is not { } current || Quiz is not { } shown
            || current.TurnId != shown.TurnId || current.Phase != shown.Phase)
            return;
        Quiz = shown with
        {
            SentenceHints = current.SentenceHints,
            SentenceHintsExpanded = current.SentenceHintsExpanded,
            SentenceHintWriting = current.SentenceHintWriting,
            SentenceHintFailed = current.SentenceHintFailed,
        };
    }

    internal void NextQuizTurn()
    {
        if (_quiz is not { } quiz)
            return;
        CancelAutoAdvance();
        Run(async () =>
        {
            var state = Quiz?.TurnId is { } turn
                ? await quiz.NextAsync(turn, _lifetime.Token)
                : await quiz.NextAsync(_lifetime.Token);
            if (!ReferenceEquals(_quiz, quiz))
                return;
            ClearQuizInput();
            SetQuiz(state);
        });
    }

    internal void OpenQuizDetails() => SetQuizOverlay(quiz => quiz.OpenDetails());

    internal void OpenQuizPhoto() => SetQuizOverlay(quiz => quiz.OpenPhoto());

    // A swipe on the sheet or cover closes the presenter state too. After a C# close, Dismissed
    // comes late: it must not close an overlay that opened since.
    internal void DismissQuizOverlay(NativeQuizOverlay overlay, string reason)
    {
        if (DismissReason.ByApp(reason) || Quiz?.Overlay != overlay)
            return;
        CloseQuizOverlay();
    }

    internal void CloseQuizOverlay()
    {
        if (Quiz?.Overlay is null or NativeQuizOverlay.None)
            return;
        SetQuizOverlay(quiz => quiz.DismissOverlay());
    }

    internal void ToggleQuizPhoto()
    {
        if (_quiz is not { } quiz || Quiz is not { TurnId: { } turn, Prompt: { } prompt })
            return;
        var visible = !prompt.PhotoRequested;
        _photoShownTurn = null;
        Run(async () => SetQuiz(await quiz.SetPhotoVisibleAsync(visible, turn, _lifetime.Token)));
    }

    internal void ToggleQuizPhotoText()
    {
        if (_quiz is not { } quiz || Quiz is not { TurnId: { } turn, Prompt: { } prompt })
            return;
        var show = !prompt.ShowTextWithPhoto;
        Run(async () => SetQuiz(await quiz.SetPhotoTextVisibleAsync(show, turn, _lifetime.Token)));
    }

    // Waits for Next runtime: ByteImage has no rendered or failed callback (.6 too), so the photo
    // counts as drawn once its node is in the tree; a decode failure is not reported.
    internal void QuizPhotoShown(string turnId)
    {
        if (_quiz is not { } quiz || Quiz?.TurnId != turnId || _photoShownTurn == turnId)
            return;
        _photoShownTurn = turnId;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (_disposed || !ReferenceEquals(_quiz, quiz) || Quiz?.TurnId != turnId)
                return;
            Run(async () => SetQuiz(await quiz.PhotoRenderedAsync(turnId, _lifetime.Token)));
        });
    }

    // The fraction of the auto-advance delay that is left, for the countdown bar.
    internal double QuizCountdownElapsedMs(NativeQuizState state) =>
        state.FeedbackStartedAt is { } started
            ? Math.Clamp((DateTimeOffset.UtcNow - started).TotalMilliseconds, 0,
                state.AutoAdvanceDurationMs)
            : 0;

    private void SetQuizOverlay(Func<NativeQuizPresenter, NativeQuizState> command)
    {
        if (_quiz is not { } quiz)
            return;
        SetQuiz(command(quiz));
        Publish();
    }

    internal void ResumeQuiz() => QuizCommand(quiz => quiz.ResumeAsync(_lifetime.Token));

    internal void StartFreshQuiz() => QuizCommand(quiz => quiz.StartFreshAsync(_lifetime.Token));

    internal void StartFreshWords() =>
        QuizCommand(quiz => quiz.StartFreshWordsAsync(_lifetime.Token));

    internal void MarkQuizWordKnown() => QuizCommand(quiz => quiz.MarkKnownAsync(_lifetime.Token));

    internal void ContinueQuizRound()
    {
        if (_quiz is not { } quiz)
            return;
        CancelAutoAdvance();
        Run(async () =>
        {
            SetQuiz(await quiz.ContinueRoundAsync(_lifetime.Token));
            // With no word left the presenter finishes the quiz and points at the plan.
            if (Quiz is { Destination: NativeDestination.TodaysPlan, Phase: NativePhase.Ready })
                await ReturnToDashboardAsync();
        });
    }

    internal void FinishQuiz()
    {
        if (_quiz is not { } quiz)
            return;
        CancelAutoAdvance();
        Run(async () =>
        {
            SetQuiz(await quiz.DoneAsync(_lifetime.Token));
            if (Quiz?.Destination == NativeDestination.TodaysPlan)
                await ReturnToDashboardAsync();
        });
    }

    internal void RetryQuiz()
    {
        if (_quiz is not { } quiz || Quiz is not { Phase: NativePhase.Error } state)
            return;
        Run(async () =>
        {
            if (state is { Destination: NativeDestination.QuizSummary, ErrorKey: NativeText.SaveFailed })
            {
                SetQuiz(await quiz.DoneAsync(_lifetime.Token));
                if (Quiz?.Destination == NativeDestination.TodaysPlan)
                    await ReturnToDashboardAsync();
            }
            else if (state.Sentence is not null && state.ErrorKey == NativeText.SaveFailed)
                SetQuiz(await quiz.RetryPendingSentenceAsync(_lifetime.Token));
            else if (state.Prompt is not null && state.ErrorKey == NativeText.SaveFailed)
            {
                SetQuiz(await quiz.RetryPendingSaveAsync(_lifetime.Token));
                if (Quiz?.Phase == NativePhase.Feedback)
                    ScheduleAutoAdvance();
            }
            else if (state.CurrentTurn == 0 && state.ErrorKey == NativeText.ConnectionError
                && _quizLaunch is not null)
                SetQuiz(await quiz.OpenAsync(_quizLaunch, _lifetime.Token));
        });
    }

    internal void OpenSentenceShortcut()
    {
        if (_quiz is not { } quiz)
            return;
        CancelAutoAdvance();
        SetQuiz(quiz.OpenSentenceShortcut());
        Publish();
    }

    internal void SubmitSentence()
    {
        if (_quiz is not { } quiz || Quiz?.Sentence is null
            || string.IsNullOrWhiteSpace(SentenceInput))
            return;
        Run(async () => SetQuiz(await quiz.SubmitSentenceAsync(SentenceInput, _lifetime.Token)));
    }

    internal void CancelSentence()
    {
        if (_quiz is not { } quiz || Quiz is not { Sentence: not null } state
            || state.IsSentenceSubmitting)
            return;
        var results = state.SentenceResults;
        if (!results.IsDefaultOrEmpty)
        {
            // No sentence could be graded: back to the question, saved. A graded
            // submission has Continue instead.
            if (!results.All(result => result.GradeUnavailable))
                return;
            Run(async () =>
            {
                SetQuiz(await quiz.CancelUngradedSentenceAsync(_lifetime.Token));
                if (Quiz?.Sentence is null)
                    SentenceInput = string.Empty;
            });
            return;
        }
        SetQuiz(quiz.CancelSentenceShortcut());
        SentenceInput = string.Empty;
        Publish();
    }

    internal void ContinueAfterSentence()
    {
        if (_quiz is not { } quiz)
            return;
        Run(async () =>
        {
            SetQuiz(await quiz.ContinueSentenceShortcutAsync(_lifetime.Token));
            SentenceInput = string.Empty;
        });
    }

    // The quiz page left the stack (Back or the swipe). The presenter suspends and saves the run.
    // As in the old head, only a result that returns to Today's plan closes the quiz; a save
    // failure keeps the quiz open (the destination shows it again) so that Retry stays available.
    internal void LeaveQuiz()
    {
        if (_quiz is not { } quiz || Quiz is not { } state)
            return;
        CancelAutoAdvance();
        if (IsBusy)
        {
            // An action is in flight; leave when it ends.
            _leavePending = true;
            return;
        }
        _logger?.LogInformation("NEXT_QUIZ back in {Phase} at turn {Turn}.",
            state.Phase, state.CurrentTurn);
        Run(async () =>
        {
            if (state.CurrentTurn == 0
                && state.Phase is NativePhase.Empty or NativePhase.Error or NativePhase.Blocked
                && state.Destination != NativeDestination.QuizSummary)
            {
                await ReturnToDashboardAsync();
                return;
            }
            NativeQuizState result;
            // Back leaves the quiz, also from what is open over the question.
            if (state.Overlay != NativeQuizOverlay.None)
                quiz.DismissOverlay();
            try
            {
                result = await quiz.BackAsync(_lifetime.Token);
            }
            catch
            {
                // The page is gone; close the quiz so the failure shows on the dashboard.
                CloseQuiz();
                ReturnFromQuizToMountain();
                throw;
            }
            if (result is {
                Destination: NativeDestination.TodaysPlan,
                Phase: NativePhase.Ready or NativePhase.Error })
                await ReturnToDashboardAsync();
            else
                SetQuiz(result);
        });
    }

    private void LeaveQuizIfPending()
    {
        if (!_leavePending)
            return;
        _leavePending = false;
        LeaveQuiz();
    }

    private void QuizCommand(Func<NativeQuizPresenter, Task<NativeQuizState>> command)
    {
        if (_quiz is not { } quiz)
            return;
        CancelAutoAdvance();
        Run(async () =>
        {
            ClearQuizInput();
            SetQuiz(await command(quiz));
        });
    }

    private async Task ReturnToDashboardAsync()
    {
        CloseQuiz();
        ReturnFromQuizToMountain();
        Publish();
        if (_dashboard is not null)
            Dashboard = await _dashboard.RefreshAsync(_lifetime.Token);
        await StudyLongerIfAcceptedAsync();
        ShowStudyTimeOffer();
    }

    private void SetQuiz(NativeQuizState state)
    {
        Quiz = state;
        NoteQuiz(state);
        ScheduleChoicesReveal(state);
        if (state.AutoPlayPending && state.TurnId is { } turn && _autoPlayTurnId != turn)
            // After the render that shows the prompt, as the old head waited for onAppear.
            DispatchQueue.MainQueue.DispatchAsync(() => StartAutoPlay(turn));
    }

    private void StartAutoPlay(string turnId)
    {
        if (_disposed || _quiz is not { } quiz || Quiz?.TurnId != turnId
            || _autoPlayTurnId == turnId)
            return;
        _autoPlay?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _autoPlay = cancellation;
        _autoPlayTurnId = turnId;
        RunAutoPlayAsync(quiz, turnId, cancellation).Observe(error =>
            _logger?.LogError(error, "NEXT_QUIZ prompt autoplay failed."));
    }

    private async Task RunAutoPlayAsync(
        NativeQuizPresenter quiz, string turnId, CancellationTokenSource cancellation)
    {
        try
        {
            var state = await quiz.PlayAutoPromptAsync(turnId, cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || IsBusy
                || !ReferenceEquals(_quiz, quiz) || !ReferenceEquals(quiz.State, state)
                || state.TurnId != turnId)
                return;
            Quiz = state;
            Publish();
        }
        catch (OperationCanceledException) when (
            cancellation.IsCancellationRequested || _disposed || !ReferenceEquals(_quiz, quiz))
        {
        }
    }

    private void ScheduleAutoAdvance()
    {
        CancelAutoAdvance();
        if (_quiz is not { } quiz || Quiz is not { Phase: NativePhase.Feedback, RequiresCorrection: false, WaitsForNext: false })
            return;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _autoAdvance = cancellation;
        RunAutoAdvanceAsync(quiz, cancellation).Observe(ReportFailure);
        TickCountdownAsync(quiz, cancellation.Token).Observe(ReportFailure);
    }

    // The released footer shows the auto-advance delay as a filling bar; C# drives its value.
    private async Task TickCountdownAsync(NativeQuizPresenter quiz, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(100, token);
                DispatchQueue.MainQueue.DispatchAsync(() =>
                {
                    if (!_disposed && !token.IsCancellationRequested && ReferenceEquals(_quiz, quiz)
                        && Quiz is { Phase: NativePhase.Feedback })
                        Publish();
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunAutoAdvanceAsync(
        NativeQuizPresenter quiz, CancellationTokenSource cancellation)
    {
        try
        {
            var state = await quiz.AutoAdvanceAsync(cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested || !ReferenceEquals(_quiz, quiz))
                return;
            ClearQuizInput();
            SetQuiz(state);
            Publish();
        }
        catch (OperationCanceledException) when (
            cancellation.IsCancellationRequested || _disposed || !ReferenceEquals(_quiz, quiz))
        {
        }
    }

    private void CancelAutoAdvance()
    {
        _autoAdvance?.Cancel();
        _autoAdvance = null;
    }

    private void CancelQuizTimers()
    {
        CancelAutoAdvance();
        CancelChoicesReveal();
        _autoPlay?.Cancel();
        _autoPlay = null;
        _autoPlayTurnId = null;
        // A resumed turn keeps its saved turn id, so the id of a photo reported before the quiz
        // was left must not make the head skip the report on the way back in.
        _photoShownTurn = null;
    }

    private void ClearQuizInput()
    {
        QuizAnswer = string.Empty;
        QuizCorrectionCompleted = false;
    }

    private void CloseQuiz()
    {
        _leavePending = false;
        CancelQuizTimers();
        _quiz?.Dispose();
        _quiz = null;
        _quizLaunch = null;
        Quiz = null;
        ClearQuizInput();
        SentenceInput = string.Empty;
    }

    private async Task SaveOpenStudyAsync()
    {
        await SaveStudyPairsAsync();
        if (_activity is { } screen)
        {
            try
            {
                await screen.ExitAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !_lifetime.IsCancellationRequested)
            {
                _logger?.LogError(ex, "Next activity {Title} save before sign-out failed.", screen.TitleKey);
            }
            finally
            {
                ReleaseActivity();
            }
        }
        if (_quiz is { } quiz && Quiz is { CurrentTurn: > 0 })
        {
            CancelAutoAdvance();
            try
            {
                await quiz.BackAsync(_lifetime.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !_lifetime.IsCancellationRequested)
            {
                _logger?.LogError(ex, "Next quiz save before sign-out failed.");
            }
            finally
            {
                CloseQuiz();
            }
        }
    }

    private void CloseStudy()
    {
        SelectedTab = StudyTab;
        _studyReloadArmed = false;
        _studyReloadsLeft = 0;
        ReleaseActivity();
        ReleaseActivityLog();
        CloseQuiz();
        ReleaseStudyMountain();
        _dashboardOwner = null;
        DashboardStarterErrorKey = null;
        Dashboard = new(NativePhase.Loading);
    }
}
