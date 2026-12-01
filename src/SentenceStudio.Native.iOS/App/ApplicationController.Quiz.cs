using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Data;
using SentenceStudio.Native.iOS.Features.Quiz;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.Progress;
using Views = Microsoft.SwiftUI.SwiftUI;

namespace SentenceStudio.Native.iOS.App;

internal sealed partial class ApplicationController
{
    private enum QuizAudioNavigation { None, Next, Back }

    private CancellationTokenSource? _quizAudioCancellation;
    private QuizAudioNavigation _quizNavigationAfterAudio;
    // Autoplay runs beside the quiz (not as a busy action), once per turn, after the
    // turn's prompt appears on screen.
    private CancellationTokenSource? _quizAutoPlayCancellation;
    private string? _quizAutoPlayTurnId;
    private string? _quizPromptShownTurnId;
    // The quiz is pushed with its loading state while the presenter opens the run. Back is
    // allowed then; the open finishes and the queued pop suspends or leaves the run.
    private bool _quizOpening;
    // The typed answer belongs to one turn. Every path that reaches a new
    // Ready turn (manual Next, auto-advance, resume, retry, continue round)
    // must start with an empty field and a disabled Submit.
    private string? _quizAnswerTurnId;

    internal bool CanNavigateBackDuringQuizAudio =>
        IsQuizOpen && (_quizAudioCancellation is not null || _quizOpening);

    internal NativeQuizState QuizViewState => _feedbackAutoAdvanceCanceled
        ? _quizState with { FeedbackStartedAt = null }
        : _autoAdvanceDisplayStartedAt is { } restart
            ? _quizState with { FeedbackStartedAt = restart }
            : _quizState;
    internal NativeQuizPhotoAsset? QuizPhotoAsset => _quizState.Prompt?.Photo;
    internal bool IsQuizPhotoPresented =>
        _quizState.Overlay == NativeQuizOverlay.FullscreenPhoto;
    internal string QuizPhotoAccessibilityLabel => Text("VocabQuiz_PhotoHint");
    internal string QuizPhotoCloseLabel => Text("Common_Close");
    internal bool CanOpenQuizSentence =>
        _quizState is { Phase: NativePhase.Ready, Sentence: null };
    internal bool CanToggleQuizPhotoText =>
        _quizState is { Phase: NativePhase.Ready,
            Prompt.CanTogglePhotoText: true, TurnId: not null };
    internal string QuizPhotoTextTitle => Text(_quizState.Prompt?.ShowTextWithPhoto == true
        ? "VocabQuiz_HideText" : "VocabQuiz_ShowText");

    internal void OpenQuizSentence()
    {
        if (_quiz is null || !CanOpenQuizSentence)
            return;
        CancelAutoAdvance();
        CancelQuizAutoPlay();
        _sentenceInput = string.Empty;
        _quizState = _quiz.OpenSentenceShortcut();
        _sentenceDraftRestoredTurn = _quizState.TurnId;
        Publish();
    }

    internal void ToggleQuizPhotoText()
    {
        if (_quiz is null || !CanToggleQuizPhotoText
            || _quizState.TurnId is not { } turnId)
            return;
        var next = !_quizState.Prompt!.ShowTextWithPhoto;
        Run(async () => _quizState = await _quiz.SetPhotoTextVisibleAsync(
            next, turnId, _lifetime.Token));
    }

    internal void ToggleQuizPhotoVisibility()
    {
        if (_quiz is null || _busy || _quizState.Prompt?.Photo is null
            || _quizState.TurnId is not { } turnId)
            return;
        var visible = !_quizState.Prompt.ShowPhoto;
        Run(async () => _quizState = await _quiz.SetPhotoVisibleAsync(
            visible, turnId, _lifetime.Token));
    }

    internal void OpenQuizPhoto()
    {
        if (_quiz is null || _busy || _quizState.Prompt?.Photo is null
            || _quizState.Prompt.ShowPhoto != true
            || _quizState.Phase is not (NativePhase.Ready or NativePhase.Feedback))
            return;
        _quizState = _quiz.OpenPhoto();
        Publish();
    }

    internal void DismissQuizPhoto()
    {
        if (_quiz is null
            || _quizState.Overlay != NativeQuizOverlay.FullscreenPhoto)
            return;
        _quizState = _quiz.DismissOverlay();
        Publish();
    }

    internal void OnQuizPhotoRendered(string turnId)
    {
        if (_quiz is null || _busy || _quizState.TurnId != turnId
            || _quizState.Prompt is not {
                PhotoRequested: true, ShowPhoto: false, Photo: not null }
            || _quizState.Overlay != NativeQuizOverlay.None)
            return;
        Run(async () => _quizState = await _quiz.PhotoRenderedAsync(
            turnId, _lifetime.Token));
    }

    internal void OnQuizPhotoFailed(string turnId, string code)
    {
        if (_quiz is null || _busy || _quizState.TurnId != turnId
            || _quizState.Prompt?.Photo is null)
            return;
        _logger?.LogWarning(
            "Native SwiftUI photo failed to render for this quiz turn ({FailureCode}).",
            code);
        Run(async () => _quizState = await _quiz.PhotoFailedAsync(
            turnId, _lifetime.Token));
    }

    /// <summary>
    /// A correction draws the answer field's focus, but not while Sam is open: every Sam
    /// keystroke rebuilds the quiz, and a rebuilt field that requests focus takes the keyboard
    /// from Sam's composer. A field the learner focused keeps its focus, except across Sam
    /// opening (<see cref="YieldInputFocusToSam"/>): tapped again beside an open Sam, it keeps
    /// it. Closing Sam gives a pending correction its focus back.
    /// </summary>
    private bool QuizAnswerShouldFocus => _quizInputFocused
        || (_quizState.RequiresCorrection && !IsSamPresented);

    /// <summary>
    /// Sam opening takes the keyboard for his composer (issue 262). The answer field the
    /// learner was typing in stops asking for focus, so the quiz drawn under Sam in the same
    /// update does not take the keyboard back; what was typed stays in the field.
    /// </summary>
    internal void YieldInputFocusToSam()
    {
        _quizInputFocused = false;
        // Issue 444: the sentence editor too. The scene then draws a new page under Sam,
        // whose editor does not hold the keyboard, as it did before the mounted page was kept.
        _sentenceInputFocused = false;
    }

    /// <summary>
    /// What the quiz page is drawn from now. The scene compares it with the mounted page's
    /// (<see cref="QuizPageSource.KeepsMounted"/>, issue 431) before it draws another.
    /// </summary>
    internal QuizPageSource QuizPageSourceFor(SourceUiStyle style) =>
        new(style, style.ViewportWidth, style.DynamicType,
            System.Globalization.CultureInfo.CurrentUICulture.Name,
            QuizViewState, QuizInputs());

    /// <summary>
    /// The page's inputs, after a new turn has cleared the typed answer and a sentence turn
    /// has restored its draft. Both happen once per turn, so asking twice gives the same.
    /// </summary>
    private QuizViewInputs QuizInputs()
    {
        ClearQuizAnswerForNewTurn();
        if (_quizState.Sentence is not null
            && _sentenceDraftRestoredTurn != _quizState.TurnId)
        {
            var results = _quizState.SentenceResults;
            _sentenceInput = _quizState.SentenceDraft
                ?? (!results.IsDefaultOrEmpty
                    && results.All(result => result.GradeUnavailable)
                        ? string.Join("\n", results.Select(result => result.Sentence))
                        : string.Empty);
            _sentenceDraftRestoredTurn = _quizState.TurnId;
        }
        var canRetry = _quizState.Phase == NativePhase.Error
            && ((_quizState.Destination == NativeDestination.QuizSummary
                    && _quizState.ErrorKey == NativeText.SaveFailed)
                || (_quizState.Sentence is not null
                    && _quizState.ErrorKey == NativeText.SaveFailed)
                || (_quizState.Prompt is not null
                    && _quizState.ErrorKey == NativeText.SaveFailed)
                || (_quizState.CurrentTurn == 0
                    && _quizState.ErrorKey == NativeText.ConnectionError
                    && _quizLaunch is not null));
        // A sentence turn's one text input is its editor (issue 444).
        var inputShouldFocus = _quizState.Sentence is not null
            ? _sentenceInputFocused : QuizAnswerShouldFocus;
        return new QuizViewInputs(_answer, _quizCorrectionCompleted, _busy,
            canRetry, inputShouldFocus, _sentenceInput, _quizKeyboardVisible);
    }

    internal SwiftView RenderQuiz(SourceUiStyle style)
    {
        if (_quiz is null)
            return Views.Text(Text(NativeText.QuizUnavailable));
        var inputs = QuizInputs();
        return QuizView.Page(style, QuizViewState, inputs,
            Text, new QuizActions(
            AnswerChanged: value => _answer = value,
            AnswerFocusChanged: focused => _quizInputFocused = focused,
            SelectChoice: value =>
            {
                // An audio answer letter can be picked at once, like the source
                // (Captain, 2026-11-03); the presenter accepts any shown option.
                if (_busy || _quizState.Phase != NativePhase.Ready
                    || !_quizState.CanSubmit)
                    return;
                _quizState = _quizState with { SelectedAnswer = value };
                Run(async () =>
                {
                    _quizState = await _quiz.AnswerAsync(value, _lifetime.Token);
                    ScheduleAutoAdvance();
                });
            },
            // Manual playback stops a running autoplay itself (presenter), and only when it runs.
            PlayPrompt: () => PlayQuizAudio(token => _quiz.PlayPromptAsync(token)),
            PlayChoiceAudio: index =>
            {
                if (_quizState.TurnId is not { } turnId)
                    return;
                PlayQuizAudio(token => _quiz.PlayAnswerChoiceAsync(
                    index, turnId, token));
            },
            SubmitText: () =>
            {
                if (_busy || _quizState.Phase != NativePhase.Ready
                    || !_quizState.CanSubmit || string.IsNullOrWhiteSpace(_answer))
                    return;
                Run(async () =>
                {
                    _quizState = await _quiz.AnswerAsync(_answer, _lifetime.Token);
                    _quizCorrectionCompleted = false;
                    if (_quizState.RequiresCorrection)
                    {
                        _answer = string.Empty;
                        _quizInputFocused = true;
                    }
                    else
                        _quizInputFocused = false;
                    ScheduleAutoAdvance();
                });
            },
            SubmitCorrection: () =>
            {
                if (_busy || !_quizState.RequiresCorrection
                    || string.IsNullOrWhiteSpace(_answer))
                    return;
                Run(async () =>
                {
                    _quizState = await _quiz.SubmitCorrectionAsync(
                        _answer, _lifetime.Token);
                    if (!_quizState.RequiresCorrection)
                    {
                        _quizCorrectionCompleted = _quizState.Phase ==
                            NativePhase.Feedback;
                        _quizInputFocused = false;
                    }
                    ScheduleAutoAdvance();
                });
            },
            OverrideAsCorrect: () =>
            {
                CancelAutoAdvance();
                Run(async () =>
                {
                    _quizState = await _quiz.OverrideAsCorrectAsync(_lifetime.Token);
                    ScheduleAutoAdvance();
                });
            },
            Next: AdvanceQuiz,
            Resume: () =>
            {
                CancelAutoAdvance();
                Run(async () => _quizState = await _quiz.ResumeAsync(_lifetime.Token));
            },
            StartFresh: () =>
            {
                CancelAutoAdvance();
                Run(async () => _quizState = await _quiz.StartFreshAsync(_lifetime.Token));
            },
            ContinueRound: () =>
            {
                CancelAutoAdvance();
                Run(async () =>
                {
                    _quizState = await _quiz.ContinueRoundAsync(_lifetime.Token);
                    // Issue 432: with no word left the presenter finishes the quiz and
                    // points at the plan. Drawing the quiz then showed a page with no
                    // question; a summary that could not be saved stays the summary.
                    if (_quizState is {
                        Destination: NativeDestination.TodaysPlan,
                        Phase: NativePhase.Ready })
                        await ReturnToDashboardAsync();
                    else if (_quizState.Destination != NativeDestination.QuizSummary)
                        _destination = NativeDestination.VocabularyQuiz;
                });
            },
            Done: () =>
            {
                CancelAutoAdvance();
                Run(ReturnFromQuizAsync);
            },
            Retry: () => Run(RetryQuizAsync),
            OpenDetails: OpenQuizDetails,
            ToggleSentenceHints: ToggleQuizSentenceHints,
            PhotoRendered: OnQuizPhotoRendered,
            PhotoFailed: OnQuizPhotoFailed,
            OpenPhoto: OpenQuizPhoto,
            TogglePhotoVisible: ToggleQuizPhotoVisibility,
            SentenceChanged: value => _sentenceInput = value,
            SubmitSentence: () =>
            {
                if (_busy || string.IsNullOrWhiteSpace(_sentenceInput)
                    || _quizState.Sentence is null)
                    return;
                Run(async () =>
                    _quizState = await _quiz.SubmitSentenceAsync(
                        _sentenceInput, _lifetime.Token));
            },
            CancelSentence: CancelQuizSentence,
            ContinueAfterSentence: () => Run(async () =>
            {
                _quizState = await _quiz.ContinueSentenceShortcutAsync(
                    _lifetime.Token);
                _sentenceInput = string.Empty;
                _sentenceDraftRestoredTurn = null;
                if (_quizState.Phase == NativePhase.Summary)
                    _destination = NativeDestination.QuizSummary;
            }),
            PromptAppeared: OnQuizPromptAppeared,
            // Kept for the next page, which opens without the counts footer while it is up.
            KeyboardVisibleChanged: visible => _quizKeyboardVisible = visible)
            {
                SentenceFocusChanged = focused => _sentenceInputFocused = focused,
                FreshWords = () =>
                {
                    CancelAutoAdvance();
                    Run(StartFreshWordsAsync);
                }
            });
    }

    /// <summary>
    /// Issue 432: the summary of a round that left no word offers fresh words. The presenter
    /// finishes this quiz as Done does and opens the next one; the head follows the state it
    /// returns: a completion that was not saved keeps the summary and its error, a quiz that
    /// opened starts with clean inputs, and a launch with nothing to ask shows its own state.
    /// </summary>
    private async Task StartFreshWordsAsync()
    {
        if (_quiz is null)
            return;
        var finished = _quizLaunch;
        _quizState = await _quiz.StartFreshWordsAsync(_lifetime.Token);
        if (_quizState is {
            Destination: NativeDestination.TodaysPlan,
            Phase: NativePhase.Ready })
        {
            await ReturnToDashboardAsync();
            return;
        }
        if (_quizState is {
            Destination: NativeDestination.QuizSummary, AllWordsKnown: false })
            return;
        if (finished is not null && _quizState.Phase != NativePhase.Blocked)
            _quizLaunch = NativeQuizPresenter.FreshWordsLaunch(finished);
        CancelQuizAutoPlay();
        _quizPromptShownTurnId = null;
        _feedbackAutoAdvanceCanceled = false;
        _answer = string.Empty;
        _quizAnswerTurnId = null;
        _quizInputFocused = false;
        _quizCorrectionCompleted = false;
        _sentenceInput = string.Empty;
        _sentenceDraftRestoredTurn = null;
        _destination = _quizState.Phase == NativePhase.Summary
            ? NativeDestination.QuizSummary : NativeDestination.VocabularyQuiz;
    }

    /// <summary>
    /// The turn's question is on screen (SwiftUI onAppear). The presenter decides whether the
    /// turn autoplays (<see cref="NativeQuizState.AutoPlayPending"/>: once, after a requested
    /// photo is drawn, with no overlay or sentence shortcut); the head only reports it, one
    /// request at a time, beside the quiz rather than as a busy action, as the source starts
    /// PlayWordAudio without awaiting it (Captain, 2026-11-06: see the quiz, then hear it).
    /// </summary>
    private void OnQuizPromptAppeared(string turnId)
    {
        if (_disposed || _nativePopPending || !IsQuizOpen || _quiz is not { } quiz
            || _quizState.TurnId != turnId)
            return;
        if (!string.Equals(_quizPromptShownTurnId, turnId, StringComparison.Ordinal))
        {
            _quizPromptShownTurnId = turnId;
            _logger?.LogInformation("Native iOS quiz prompt on screen.");
        }
        // One request per turn; one still finishing for an earlier turn gives way.
        if (!_quizState.AutoPlayPending
            || string.Equals(_quizAutoPlayTurnId, turnId, StringComparison.Ordinal))
            return;
        CancelQuizAutoPlay();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _quizAutoPlayCancellation = cancellation;
        _quizAutoPlayTurnId = turnId;
        _ = RunQuizAutoPlayAsync(quiz, turnId, cancellation);
    }

    private async Task RunQuizAutoPlayAsync(
        NativeQuizPresenter quiz, string turnId, CancellationTokenSource cancellation)
    {
        try
        {
            var state = await quiz.PlayAutoPromptAsync(turnId, cancellation.Token);
            // Applied only when it is the presenter's latest state, no action is in flight
            // (that action publishes its own result, and SelectChoice's highlight is kept), and
            // the quiz is not showing a failure the presenter does not know about.
            if (_disposed || cancellation.IsCancellationRequested || _busy
                || !ReferenceEquals(_quiz, quiz) || !IsQuizOpen || _nativePopPending
                || !ReferenceEquals(quiz.State, state) || ReferenceEquals(_quizState, state)
                || state.TurnId != turnId || ShowsHeadOnlyFailure(quiz))
                return;
            _quizState = state;
            PublishAfterAutoPlay();
        }
        catch (OperationCanceledException) when (
            cancellation.IsCancellationRequested || _disposed || !ReferenceEquals(_quiz, quiz))
        {
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Native iOS quiz prompt autoplay failed.");
            // Shown like any other failure on the quiz: the learner can still press Play.
            if (!_disposed && !_busy && ReferenceEquals(_quiz, quiz) && IsQuizOpen
                && quiz.State.TurnId == turnId && !ShowsHeadOnlyFailure(quiz))
            {
                _quizState = quiz.State with { ErrorKey = NativeText.UnexpectedError };
                PublishAfterAutoPlay();
            }
        }
        finally
        {
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _quizAutoPlayCancellation, null, cancellation),
                    cancellation))
                _quizAutoPlayTurnId = null;
            cancellation.Dispose();
        }
    }

    /// <summary>The quiz shows an error the presenter's state does not have (RunSafelyAsync).</summary>
    private bool ShowsHeadOnlyFailure(NativeQuizPresenter quiz) =>
        _quizState.Phase == NativePhase.Error && quiz.State.Phase != NativePhase.Error;

    /// <summary>A render failure after autoplay is logged as one, never as an autoplay failure.</summary>
    private void PublishAfterAutoPlay()
    {
        try
        {
            Publish();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Native iOS render after quiz autoplay failed.");
        }
    }

    private void CancelQuizAutoPlay()
    {
        var current = Interlocked.Exchange(ref _quizAutoPlayCancellation, null);
        _quizAutoPlayTurnId = null;
        try
        {
            current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    internal SwiftView RenderQuizContent(SourceUiStyle style, out SwiftView? photoCover) =>
        QuizView.WithToolbarAndPhoto(RenderQuiz(style), QuizViewState, QuizPhotoAsset,
            CanOpenQuizSentence, CanToggleQuizPhotoText, QuizPhotoTextTitle,
            QuizPhotoAccessibilityLabel, QuizPhotoCloseLabel,
            IsQuizPhotoPresented, Text,
            OpenQuizSentence, ToggleQuizPhotoText, DismissQuizPhoto,
            OnQuizPhotoFailed, out photoCover, MarkQuizWordKnown);

    /// <summary>The toolbar's Mark Known: the word is marked and the quiz moves to the next one.</summary>
    private void MarkQuizWordKnown()
    {
        if (_quiz is not { } quiz || !IsQuizOpen || !_quizState.CanMarkKnown)
            return;
        CancelAutoAdvance();
        CancelQuizAutoPlay();
        Run(async () =>
        {
            var turn = _quizState.TurnId;
            var state = await quiz.MarkKnownAsync(_lifetime.Token);
            if (_disposed || !IsQuizOpen || !ReferenceEquals(_quiz, quiz))
                return;
            _quizState = state;
            // The question stays (and keeps what was typed) when the mark was refused.
            if (state.TurnId == turn && state.Phase != NativePhase.Summary)
                return;
            _answer = string.Empty;
            _quizInputFocused = false;
            _quizCorrectionCompleted = false;
            ClearQuizAnswerForNewTurn();
            if (_quizState.Phase == NativePhase.Summary)
                _destination = NativeDestination.QuizSummary;
        });
    }

    private void ToggleQuizSentenceHints()
    {
        if (_quiz is null || !_quizState.CanShowSentenceHints)
            return;
        _quizState = _quiz.ToggleSentenceHints();
        Publish();
    }

    private void CancelQuizSentence()
    {
        if (_quiz is null || _quizState.Sentence is null
            || _quizState.IsSentenceSubmitting)
            return;
        var results = _quizState.SentenceResults;
        if (!results.IsDefaultOrEmpty)
        {
            // Issue 359: no sentence could be graded. Back to the question, saved, so
            // Resume opens the question too. A graded submission has Continue instead.
            if (!results.All(result => result.GradeUnavailable))
                return;
            Run(async () =>
            {
                _quizState = await _quiz.CancelUngradedSentenceAsync(_lifetime.Token);
                if (_quizState.Sentence is not null)
                    return;
                _sentenceInput = string.Empty;
                _sentenceDraftRestoredTurn = null;
            });
            return;
        }
        _quizState = _quiz.CancelSentenceShortcut();
        _sentenceInput = string.Empty;
        _sentenceDraftRestoredTurn = null;
        Publish();
    }

    internal void OnQuizPopped()
    {
        if (!IsQuizOpen || _nativePopPending)
            return;
        CancelAutoAdvance();
        CancelQuizAutoPlay();
        _nativePopPending = true;
        if (!_busy)
            HandlePoppedQuiz();
        else
            CancelQuizAudioPlayback();
    }

    private void HandlePoppedQuiz()
    {
        if (_handlingNativePop || !_nativePopPending)
            return;
        _handlingNativePop = true;
        Run(async () =>
        {
            try
            {
                await BackFromQuizAsync();
            }
            finally
            {
                _handlingNativePop = false;
                _nativePopPending = false;
            }
        });
    }

    internal void BackFromQuiz()
    {
        CancelAutoAdvance();
        CancelQuizAutoPlay();
        if (QueueQuizAudioNavigation(QuizAudioNavigation.Back))
            return;
        Run(BackFromQuizAsync);
    }

    private void ClearQuizAnswerForNewTurn()
    {
        if (_quizState is not { Phase: NativePhase.Ready, TurnId: { } turnId }
            || string.Equals(_quizAnswerTurnId, turnId, StringComparison.Ordinal))
            return;
        _quizAnswerTurnId = turnId;
        _answer = string.Empty;
        _quizInputFocused = false;
        _quizCorrectionCompleted = false;
    }

    private void AdvanceQuiz()
    {
        CancelAutoAdvance();
        if (QueueQuizAudioNavigation(QuizAudioNavigation.Next))
            return;
        Run(AdvanceQuizAsync);
    }

    private async Task AdvanceQuizAsync()
    {
        if (_quiz is not { } quiz || !IsQuizOpen)
            return;
        // Scope Next to the displayed feedback turn so a tap that races the
        // auto-advance is ignored instead of refused against the next turn.
        var state = _quizState.TurnId is { } displayedTurn
            ? await quiz.NextAsync(displayedTurn, _lifetime.Token)
            : await quiz.NextAsync(_lifetime.Token);
        // Leaving the quiz while Next completes must not reopen its summary.
        if (_disposed || !IsQuizOpen || !ReferenceEquals(_quiz, quiz))
            return;
        _quizState = state;
        _answer = string.Empty;
        _quizInputFocused = false;
        _quizCorrectionCompleted = false;
        ClearQuizAnswerForNewTurn();
        if (_quizState.Phase == NativePhase.Summary)
            _destination = NativeDestination.QuizSummary;
    }

    private void PlayQuizAudio(Func<CancellationToken, Task<NativeQuizState>> play)
    {
        if (_disposed || _busy || _nativePopPending || !IsQuizOpen || _quiz is null)
            return;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetime.Token);
        _quizAudioCancellation = cancellation;
        Run(async () =>
        {
            try
            {
                _quizState = await play(cancellation.Token);
            }
            catch (OperationCanceledException) when (
                cancellation.IsCancellationRequested || _disposed)
            {
            }
            finally
            {
                if (ReferenceEquals(_quizAudioCancellation, cancellation))
                    _quizAudioCancellation = null;
                cancellation.Dispose();
            }
        });
    }

    private bool QueueQuizAudioNavigation(QuizAudioNavigation navigation)
    {
        if (_nativePopPending)
            return true;
        if (!_busy || _quizAudioCancellation is null)
            return false;
        if (navigation == QuizAudioNavigation.Back
            || _quizNavigationAfterAudio != QuizAudioNavigation.Back)
            _quizNavigationAfterAudio = navigation;
        CancelQuizAudioPlayback();
        return true;
    }

    private void CancelQuizAudioPlayback()
    {
        try
        {
            _quizAudioCancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OpenQuizDetails()
    {
        if (_quiz is null || !IsQuizOpen
            || _quizState.Phase is not (NativePhase.Ready or NativePhase.Feedback))
            return;
        _quizState = _quiz.OpenDetails();
        Publish();
    }

    internal SwiftView RenderQuizDetails(SourceUiStyle style) =>
        _quizState.Details is { } details
            ? QuizLearningDetailsView.Page(details, style, Text, DismissQuizDetails)
            : Views.Text(Text("Common_Loading"));

    internal void DismissQuizDetails()
    {
        if (_quiz is not null
            && _quizState.Overlay == NativeQuizOverlay.LearningDetails)
            _quizState = _quiz.DismissOverlay();
        Publish();
    }

    private async Task OpenAssignedQuizAsync(string cardId)
    {
        if (_dashboard is null || _services is null)
            throw new InvalidOperationException("The native dashboard is not available.");
        if (_dashboardState.Cards.IsDefaultOrEmpty
            || _dashboardState.Cards.FirstOrDefault(card => card.Id == cardId)
                is not { Activity: PlanActivityType.VocabularyReview })
            return;
        var launch = await _dashboard
            .SelectAssignedQuizAsync(cardId, _lifetime.Token);
        if (launch is null)
        {
            _dashboardState = _dashboardState with {
                Phase = NativePhase.Error, ErrorKey = NativeText.QuizUnavailable };
            return;
        }
        await StartQuizAsync(launch);
    }

    private async Task OpenChooseOwnQuizAsync()
    {
        if (_dashboard is null || _services is null
            || _dashboardState.Mode != NativeDashboardMode.ChooseOwn)
            return;
        var selection = await _dashboard.SelectChooseOwnQuizAsync(_lifetime.Token);
        _dashboardState = _dashboard.State;
        if (selection is null)
            return;
        var launch = await _services.Provider
            .GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(selection.UserId, selection.ResourceIds,
                selection.SkillId, selection.DueOnly,
                selection.FocusVocabularyIds, _lifetime.Token);
        if (launch is null)
        {
            _dashboardState = _dashboardState with {
                ChooseOwn = _dashboardState.ChooseOwn is { } choice
                    ? choice with {
                        ErrorKey = "NativeDashboard_SelectionUnavailable"
                    } : null
            };
            return;
        }
        await StartQuizAsync(launch);
    }

    private async Task StartQuizAsync(NativeQuizLaunch launch)
    {
        if (_services is null)
            return;
        CancelAutoAdvance();
        CancelQuizAutoPlay();
        _quizPromptShownTurnId = null;
        _feedbackAutoAdvanceCanceled = false;
        _quiz?.Dispose();
        _quiz = _services.Provider.GetRequiredService<NativeQuizPresenter>();
        _quizLaunch = launch;
        _answer = string.Empty;
        _quizAnswerTurnId = null;
        _quizInputFocused = false;
        _quizCorrectionCompleted = false;
        _sentenceInput = string.Empty;
        _sentenceDraftRestoredTurn = null;
        _destination = NativeDestination.VocabularyQuiz;
        // Push the quiz at once with its loading state; the first question replaces it when
        // the presenter has it, instead of holding the Study tab disabled meanwhile.
        _quizState = new(NativePhase.Loading, NativeDestination.VocabularyQuiz);
        _logger?.LogInformation("Native iOS quiz opening.");
        _quizOpening = true;
        Publish();
        try
        {
            // Not cancelled by Back: an open stopped midway could leave an ad-hoc plan row with
            // no run. A Back during loading is queued and suspends or leaves the opened run.
            _quizState = await _quiz.OpenAsync(launch, _lifetime.Token);
        }
        finally
        {
            _quizOpening = false;
        }
        if (_quizState.Phase == NativePhase.Summary)
            _destination = NativeDestination.QuizSummary;
    }

    private async Task ReturnFromQuizAsync()
    {
        if (_quiz is null)
            return;
        CancelAutoAdvance();
        _quizState = await _quiz.DoneAsync(_lifetime.Token);
        if (_quizState.Destination == NativeDestination.TodaysPlan)
            await ReturnToDashboardAsync();
    }

    private async Task BackFromQuizAsync()
    {
        if (_quiz is null)
            return;
        CancelAutoAdvance();
        _logger?.LogInformation(
            "Native iOS quiz Back invoked in {Phase} at turn {Turn}.",
            _quizState.Phase, _quizState.CurrentTurn);
        if (_quizState.CurrentTurn == 0
            && _quizState.Phase is (NativePhase.Empty
                or NativePhase.Error or NativePhase.Blocked)
            && _quizState.Destination != NativeDestination.QuizSummary)
        {
            await ReturnToDashboardAsync();
            return;
        }
        _quizState = await _quiz.BackAsync(_lifetime.Token);
        // Ready: suspended and saved. Error: the answer was scored but the next snapshot was
        // not saved; the presenter leaves the saved run as is and its receipt restores it on
        // the next launch (AF-Q16), so Back still leaves the quiz.
        if (_quizState is {
            Destination: NativeDestination.TodaysPlan,
            Phase: NativePhase.Ready or NativePhase.Error })
            await ReturnToDashboardAsync();
    }

    private async Task RetryQuizAsync()
    {
        if (_quiz is null || _quizState.Phase != NativePhase.Error)
            return;
        if (_quizState is {
            Destination: NativeDestination.QuizSummary,
            ErrorKey: NativeText.SaveFailed })
            await ReturnFromQuizAsync();
        else if (_quizState.Sentence is not null
            && _quizState.ErrorKey == NativeText.SaveFailed)
        {
            _quizState = await _quiz.RetryPendingSentenceAsync(_lifetime.Token);
            // Issue 359: the write retried was the way back from an ungraded card. The
            // question is back, so what was typed for the sentence goes, as after Cancel.
            if (_quizState.Sentence is null)
            {
                _sentenceInput = string.Empty;
                _sentenceDraftRestoredTurn = null;
            }
        }
        else if (_quizState.Prompt is not null
            && _quizState.ErrorKey == NativeText.SaveFailed)
        {
            // One Retry for every pending save (answer, override, correction, or the next
            // question after a scored answer); the presenter repeats only the failed write.
            var wasCorrecting = _quizState.RequiresCorrection;
            _quizState = await _quiz.RetryPendingSaveAsync(_lifetime.Token);
            if (wasCorrecting && _quizState is {
                Phase: NativePhase.Feedback, RequiresCorrection: false })
            {
                _quizCorrectionCompleted = true;
                _quizInputFocused = false;
            }
            if (_quizState.Phase == NativePhase.Summary)
                _destination = NativeDestination.QuizSummary;
            else if (_quizState.Phase == NativePhase.Feedback)
                ScheduleAutoAdvance(restarted: true);
        }
        else if (_quizState.CurrentTurn == 0
            && _quizState.ErrorKey == NativeText.ConnectionError
            && _quizLaunch is not null)
            _quizState = await _quiz.OpenAsync(_quizLaunch, _lifetime.Token);
    }

    private async Task ReturnToDashboardAsync()
    {
        CancelAutoAdvance();
        CancelQuizAutoPlay();
        _quizPromptShownTurnId = null;
        _feedbackAutoAdvanceCanceled = false;
        _autoAdvanceDisplayStartedAt = null;
        _destination = NativeDestination.Dashboard;
        if (_dashboard is not null)
            _dashboardState = _preview || _authenticatedSample
                ? await _dashboard.LoadAsync(_lifetime.Token)
                : await _dashboard.RefreshAsync(_lifetime.Token);
        _quiz?.Dispose();
        _quiz = null;
        _quizLaunch = null;
        _answer = string.Empty;
        _quizAnswerTurnId = null;
        _quizInputFocused = false;
        _quizCorrectionCompleted = false;
        _sentenceInput = string.Empty;
        _sentenceDraftRestoredTurn = null;
    }

    private void ScheduleAutoAdvance(bool restarted = false)
    {
        CancelAutoAdvance();
        _feedbackAutoAdvanceCanceled = false;
        _autoAdvanceDisplayStartedAt =
            restarted ? DateTimeOffset.UtcNow : null;
        if (_quiz is not { } quiz || _quizState.Phase != NativePhase.Feedback
            || _quizState.RequiresCorrection)
            return;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetime.Token);
        _autoAdvanceCancellation = cancellation;
        _ = RunAutoAdvanceAsync(quiz, cancellation);
    }

    private async Task RunAutoAdvanceAsync(
        NativeQuizPresenter quiz, CancellationTokenSource cancellation)
    {
        try
        {
            var expectedTurnId = _quizState.TurnId;
            var state = await quiz.AutoAdvanceAsync(cancellation.Token);
            if (_disposed || cancellation.IsCancellationRequested
                || !ReferenceEquals(_quiz, quiz))
                return;
            if (expectedTurnId is not null && state is {
                    Phase: NativePhase.Feedback, Overlay: not NativeQuizOverlay.None }
                && state.TurnId == expectedTurnId)
            {
                var current = quiz.State;
                if (current.Phase == NativePhase.Feedback
                    && current.TurnId == expectedTurnId
                    && current.Overlay != NativeQuizOverlay.None)
                    quiz.DismissOverlay();
                current = quiz.State;
                if (cancellation.IsCancellationRequested
                    || current.TurnId != expectedTurnId)
                    return;
                state = current is {
                    Phase: NativePhase.Feedback, Overlay: NativeQuizOverlay.None }
                    ? await quiz.NextAsync(expectedTurnId, cancellation.Token) : current;
                // The committed advance runs on the presenter lifetime, so Next
                // can return normally after the learner left the quiz.
                if (_disposed || cancellation.IsCancellationRequested
                    || !ReferenceEquals(_quiz, quiz))
                    return;
            }
            _quizState = state;
            ClearQuizAnswerForNewTurn();
            if (state.Phase == NativePhase.Summary)
                _destination = NativeDestination.QuizSummary;
            Publish();
        }
        catch (OperationCanceledException) when (
            cancellation.IsCancellationRequested || _disposed)
        {
        }
        catch (Exception ex)
        {
            if (cancellation.IsCancellationRequested || _disposed)
                return;
            _logger?.LogError(ex, "Native iOS quiz auto-advance failed.");
            _quizState = _quizState with {
                Phase = NativePhase.Error, ErrorKey = NativeText.SaveFailed };
            Publish();
        }
        finally
        {
            Interlocked.CompareExchange(
                ref _autoAdvanceCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    private void CancelAutoAdvance()
    {
        _feedbackAutoAdvanceCanceled = true;
        _autoAdvanceDisplayStartedAt = null;
        var current = Interlocked.Exchange(
            ref _autoAdvanceCancellation, null);
        try
        {
            current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

#if DEBUG
    private async Task RunPreviewJourneyAsync(
        NativePreviewFixture fixture, bool authenticated = false)
    {
        var provider = _services!.Provider;
        if (fixture.Surface is "signin-loading" or "signin-error")
        {
            _preview = true;
            ClearSamForAccountBoundary();
            _destination = NativeDestination.SignIn;
            _auth = provider.GetRequiredService<NativeAuthPresenter>();
            _authState = fixture.Surface == "signin-loading"
                ? new(NativePhase.Loading, NativeDestination.SignIn)
                : new(NativePhase.Error, NativeDestination.SignIn,
                    ErrorKey: NativeText.InvalidCredentials);
            return;
        }

        await fixture.SeedAsync(provider);
        _preview = !authenticated;
        _authenticatedSample = authenticated;
        if (fixture.Surface is "onboarding" or "onboarding-preferences")
        {
            _authState = new(NativePhase.Ready, NativeDestination.Onboarding,
                fixture.Owner);
            _onboardingOwner = fixture.Owner;
            _onboardingDraft = new NativeOnboardingDraft(
                "", "English", "Korean");
            _onboardingStep = fixture.Surface == "onboarding-preferences" ? 4 : 0;
            _destination = NativeDestination.Onboarding;
            return;
        }

        _destination = NativeDestination.Dashboard;
        _dashboard = provider.GetRequiredService<NativeDashboardPresenter>();
        EnsureResources();
        _dashboardState = await _dashboard.LoadAsync(_lifetime.Token);
        if (_dashboardState.Phase != NativePhase.Ready)
            throw new InvalidOperationException(
                "The preview plan did not load through the shared presenter.");
        if (fixture.Surface == "starter-loading")
        {
            await _resources!.BeginControlledStarterPreviewAsync(_lifetime.Token);
            _selectedTab = NativeTabs.Library;
            _ = ReleaseControlledStarterPreviewAsync();
            return;
        }
        if (fixture.Surface == "dashboard")
            return;

        var card = fixture.SelectAssignedQuizCard(_dashboardState);
        if (card is null)
            return;
        await OpenAssignedQuizAsync(card.Id);
        if (_quiz is null)
            throw new InvalidOperationException(
                "The preview quiz launch context is invalid.");
        if (_quizState.Phase == NativePhase.ResumeChoice)
        {
            if (fixture.Surface is "resume" or "mc-resume")
                return;
            _quizState = await _quiz.ResumeAsync(_lifetime.Token);
        }
        else if (fixture.Surface is "resume" or "mc-resume")
            throw new InvalidOperationException(
                "A preview resume choice needs a saved quiz session.");

        if (fixture.ShouldShowRestoredSummary(_quizState))
        {
            _destination = NativeDestination.QuizSummary;
            return;
        }
        if (fixture.Surface is "back" or "mc-back")
        {
            _quizState = await _quiz.BackAsync(_lifetime.Token);
            if (_quizState.Destination != NativeDestination.TodaysPlan)
                throw new InvalidOperationException(
                    "The preview back action did not preserve the plan.");
            await ReturnToDashboardAsync();
            return;
        }
        if (fixture.Surface == "mc")
        {
            if (_quizState is not {
                Phase: NativePhase.Ready, Mode: "MultipleChoice" })
                throw new InvalidOperationException(
                    "The preview MC question did not use shared quiz choices.");
            return;
        }
        if (fixture.Surface == "mc-feedback")
        {
            if (_quizState is not {
                Phase: NativePhase.Feedback, Mode: "MultipleChoice",
                RequiresCorrection: false })
                throw new InvalidOperationException(
                    "The preview MC Next needs existing non-correction feedback.");
            return;
        }
        if (fixture.Surface is "mc-style-feedback-correct"
            or "mc-style-feedback-wrong")
        {
            if (_quizState is { Phase: NativePhase.Ready, Mode: "MultipleChoice" })
                await AnswerPreviewQuestionAsync(provider,
                    incorrect: fixture.Surface == "mc-style-feedback-wrong");
            if (_quizState is not { Phase: NativePhase.Feedback, Mode: "MultipleChoice" })
                throw new InvalidOperationException(
                    "The real multiple-choice answer did not retain feedback.");
            return;
        }
        if (fixture.Surface is "question" or "quiz")
        {
            if (_quizState.Phase is not
                (NativePhase.Ready or NativePhase.Feedback))
                throw new InvalidOperationException(
                    "The preview question could not be restored.");
            return;
        }
        if (fixture.Surface == "feedback"
            && _quizState.Phase == NativePhase.Ready)
            await AnswerPreviewQuestionAsync(provider);
        if (fixture.Surface == "feedback")
        {
            if (_quizState.Phase != NativePhase.Feedback)
                throw new InvalidOperationException(
                    "The real quiz did not persist feedback.");
            return;
        }

        for (var step = 0;
             step < 20 && _quizState.Phase != NativePhase.Summary; step++)
        {
            if (_quizState.Phase == NativePhase.Ready)
                await AnswerPreviewQuestionAsync(provider);
            if (_quizState.Phase != NativePhase.Feedback
                || _quizState.RequiresCorrection)
                throw new InvalidOperationException(
                    "The real quiz could not grade a preview turn.");
            _quizState = await _quiz.NextAsync(_lifetime.Token);
        }
        if (_quizState.Phase != NativePhase.Summary)
            throw new InvalidOperationException(
                "The real quiz did not reach its persisted round summary.");
        _destination = NativeDestination.QuizSummary;
        if (fixture.Surface != "complete")
            return;
        _quizState = await _quiz.DoneAsync(_lifetime.Token);
        if (_quizState.Destination != NativeDestination.TodaysPlan)
            throw new InvalidOperationException(
                "The real quiz did not complete its assigned plan item.");
        await ReturnToDashboardAsync();
        if (!_dashboardState.Cards.Any(item =>
                item.Id == card.Id && item.IsCompleted))
            throw new InvalidOperationException(
                "The completed quiz card was not persisted.");
    }

    private async Task ReleaseControlledStarterPreviewAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), _lifetime.Token);
            if (!_disposed)
                _resources?.EndControlledStarterPreview();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
    }

    private async Task AnswerPreviewQuestionAsync(
        IServiceProvider provider, bool incorrect = false)
    {
        var prompt = _quizState.Prompt
            ?? throw new InvalidOperationException(
                "A visible quiz question is required.");
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var word = await db.VocabularyWords.AsNoTracking()
            .SingleAsync(item => item.Id == prompt.WordId, _lifetime.Token);
        var answer = prompt.IsTargetLanguagePrompt
            ? word.NativeLanguageTerm
            : word.TargetLanguageTerm;
        if (incorrect)
            answer = _quizState.Choices.Select(choice => choice.Text)
                .FirstOrDefault(choice =>
                    !string.Equals(choice, answer, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(answer))
            throw new InvalidOperationException(
                "A preview answer needs a stored vocabulary term.");
        _quizState = await _quiz!.AnswerAsync(answer, _lifetime.Token);
    }
#endif
}
