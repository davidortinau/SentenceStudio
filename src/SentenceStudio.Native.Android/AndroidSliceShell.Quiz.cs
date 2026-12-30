using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Vocabulary Quiz commands of the Compose head that render existing shared
/// presenter state: lettered answer audio, learning details, sentence hints,
/// "Use in a sentence", photo show/hide and Hide Text, photo render reports,
/// and Retry routed to the command whose save failed.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private NativeQuizLaunch? _quizLaunch;
    private AndroidQuizFailedCommand _quizFailedCommand;
    private bool _quizMenuOpen;
    private string? _sentenceDraftTurnId;
    private FocusRequester? _correctionFocus;
    private FocusRequester? _detailsFocus;
    private string? _detailsFocusTurnId;
    private int _detailsFocusRestoreVersion;
    private CancellationTokenSource? _quizAutoPlay;
    private string? _quizAutoPlayTurnId;
    private string? _quizPromptShownTurnId;
    private CancellationTokenSource? _choicesReveal;
    private string? _choicesRevealTurnId;

    /// <summary>The "Use in a sentence" draft; a Compose TextFieldValue keeps Korean IME composition local.</summary>
    internal MutableState<TextFieldValue> SentenceDraft { get; } =
        new(ComposeExtensions.NewTextFieldValue(string.Empty));

    /// <summary>Head-only quiz state that must never cross an account or quiz boundary.</summary>
    private void ResetQuizHeadState()
    {
        _quizFailedCommand = AndroidQuizFailedCommand.None;
        _quizMenuOpen = false;
        CancelQuizAutoPlay();
        CancelChoicesReveal();
        _quizPromptShownTurnId = null;
        _sentenceDraftTurnId = null;
        _detailsFocusTurnId = null;
        SentenceDraft.Value = ComposeExtensions.NewTextFieldValue(string.Empty);
    }

    /// <summary>Remembers which command's save failed so Retry repeats exactly that command.</summary>
    private void NoteQuizResult(AndroidQuizFailedCommand command, NativeQuizState state)
    {
        if (state.Phase == NativePhase.Error && state.ErrorKey == NativeText.SaveFailed)
            _quizFailedCommand = command;
        else if (state.Phase != NativePhase.Error)
            _quizFailedCommand = AndroidQuizFailedCommand.None;
    }

    /// <summary>The active owner whose photos and turns this head may show.</summary>
    private string? QuizPhotoOwner()
    {
        if (_scope is null)
            return null;
        if (!_scope.ServiceProvider.GetRequiredService<DeviceUserScopeProvider>()
                .TryGetUserProfileId(out var active)
            || string.IsNullOrWhiteSpace(active))
            return null;
        return _preview || HasDashboardOwner(Auth.UserId) && Auth.UserId == active
            ? active : null;
    }

    /// <summary>
    /// The turn's question is on screen. When the presenter asks for its autoplay, the prompt
    /// plays once, beside the quiz rather than as a busy action, as the source starts
    /// PlayWordAudio without awaiting it (see the quiz, then hear it).
    /// The presenter's StateChanged publishes the heard prompt or its playback failure.
    /// </summary>
    private void OnQuizPromptShown(string turnId, bool autoPlay)
    {
        if (_disposed || _quiz is not { } quiz || Quiz.TurnId != turnId)
            return;
        if (!string.Equals(_quizPromptShownTurnId, turnId, StringComparison.Ordinal))
        {
            _quizPromptShownTurnId = turnId;
            global::Android.Util.Log.Info("SentenceStudio.Native", "Native Android quiz prompt on screen.");
        }
        // One request per turn; one still finishing for an earlier turn gives way.
        if (!autoPlay || string.Equals(_quizAutoPlayTurnId, turnId, StringComparison.Ordinal))
            return;
        CancelQuizAutoPlay();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _quizAutoPlay = cancellation;
        _quizAutoPlayTurnId = turnId;
        _ = RunQuizAutoPlayAsync(quiz, turnId, cancellation);
    }

    private async Task RunQuizAutoPlayAsync(
        NativeQuizPresenter quiz, string turnId, CancellationTokenSource cancellation)
    {
        try
        {
            await quiz.PlayAutoPromptAsync(turnId, cancellation.Token);
        }
        catch (OperationCanceledException) when (
            cancellation.IsCancellationRequested || _disposed || !ReferenceEquals(_quiz, quiz))
        {
        }
        catch (Exception ex)
        {
            if (!_disposed && ReferenceEquals(_quiz, quiz))
                ShowFailure(ex);
        }
        finally
        {
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _quizAutoPlay, null, cancellation),
                    cancellation))
                _quizAutoPlayTurnId = null;
            cancellation.Dispose();
        }
    }

    /// <summary>Back, the sentence shortcut and leaving the quiz stop the turn's autoplay.</summary>
    private void CancelQuizAutoPlay()
    {
        var current = Interlocked.Exchange(ref _quizAutoPlay, null);
        _quizAutoPlayTurnId = null;
        try
        {
            current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void PlayQuizChoice(int index) => Execute(async cancellationToken =>
    {
        if (_quiz is not { } quiz || Quiz.TurnId is not { } turnId
            || !AndroidQuizTurnPolicy.CanPlayChoice(Quiz, busy: false))
            return;
        await ApplyQuizStateAsync(
            await quiz.PlayAnswerChoiceAsync(index, turnId, cancellationToken),
            cancellationToken);
    });

    public void OpenQuizDetails()
    {
        if (_quiz is null || !AndroidQuizTurnPolicy.CanOpenDetails(Quiz, Busy.Value))
            return;
        var turnId = Quiz.TurnId;
        var state = _quiz.OpenDetails();
        if (state.Overlay == NativeQuizOverlay.LearningDetails)
            _detailsFocusTurnId = turnId;
        ApplyQuizState(state);
    }

    /// <summary>After the details sheet closes, focus returns to its info button.</summary>
    private void QueueDetailsFocusRestore()
    {
        var turn = _detailsFocusTurnId;
        _detailsFocusTurnId = null;
        if (turn is null)
            return;
        Publish(() =>
        {
            if (Destination == NativeDestination.VocabularyQuiz
                && Quiz.TurnId == turn
                && Quiz.Overlay == NativeQuizOverlay.None
                && Quiz.Phase is NativePhase.Ready or NativePhase.Feedback)
                _detailsFocusRestoreVersion++;
        });
    }

    public void ToggleQuizSentenceHints()
    {
        if (_quiz is not { } quiz
            || !AndroidQuizTurnPolicy.CanToggleSentenceHints(Quiz, Busy.Value))
            return;
        var state = quiz.ToggleSentenceHints();
        ApplyQuizState(state);
        // The word has no stored sentence: one is written beside the quiz, not as a busy
        // action, so the learner can answer meanwhile. The presenter's StateChanged publishes
        // the sentence or the failure.
        if (state is { SentenceHintWriting: true, TurnId: { } turnId })
            RunQuizSentenceHintAsync(quiz, turnId).Observe(ex =>
                global::Android.Util.Log.Error("SentenceStudio.Native",
                    $"Native Android quiz sample sentence request failed: {ex.GetType().Name}"));
    }

    private async Task RunQuizSentenceHintAsync(NativeQuizPresenter quiz, string turnId)
    {
        try
        {
            await quiz.WriteSentenceHintAsync(turnId, _lifetime.Token);
        }
        catch (OperationCanceledException) when (
            _lifetime.IsCancellationRequested || _disposed || !ReferenceEquals(_quiz, quiz))
        {
        }
    }

    /// <summary>Issue 757: Show answers, or a tap on a hidden option, shows the options.</summary>
    public void RevealQuizChoices()
    {
        if (_quiz is null || Busy.Value || !Quiz.ChoicesHidden)
            return;
        ApplyQuizState(_quiz.RevealChoices());
    }

    /// <summary>
    /// Issue 789, as iOS ScheduleChoicesReveal: a hidden question with a reveal delay shows its
    /// options by itself. One timer per turn; the learner showing them first, the next turn or
    /// leaving the quiz cancels it.
    /// </summary>
    private void ScheduleChoicesReveal(NativeQuizState state)
    {
        if (!state.ChoicesHidden || state.ChoicesRevealDelayMs <= 0
            || state.TurnId is not { } turn || _quiz is not { } quiz)
        {
            if (!state.ChoicesHidden)
                CancelChoicesReveal();
            return;
        }
        if (string.Equals(_choicesRevealTurnId, turn, StringComparison.Ordinal))
            return;
        CancelChoicesReveal();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _choicesReveal = cancellation;
        _choicesRevealTurnId = turn;
        _ = RunChoicesRevealAsync(quiz, turn, state.ChoicesRevealDelayMs, cancellation);
    }

    private async Task RunChoicesRevealAsync(
        NativeQuizPresenter quiz, string turn, int delayMs, CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(delayMs, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        Post(() =>
        {
            // The presenter's own state, not the drawn copy: it refuses a reveal for another
            // turn or phase with an error, which a late timer must never show.
            if (cancellation.IsCancellationRequested || !ReferenceEquals(_quiz, quiz)
                || quiz.State is not { ChoicesHidden: true, Phase: NativePhase.Ready } current
                || current.TurnId != turn)
                return;
            ApplyQuizState(quiz.RevealChoices(turn));
        });
    }

    private void CancelChoicesReveal()
    {
        var current = Interlocked.Exchange(ref _choicesReveal, null);
        _choicesRevealTurnId = null;
        try
        {
            current?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        current?.Dispose();
    }

    public void ToggleQuizPhotoVisible()
    {
        if (Busy.Value || !AndroidQuizPhotoPolicy.ShowsToggle(Quiz))
            return;
        SetPhotoVisible(Quiz.Prompt?.ShowPhoto != true);
    }

    public void ToggleQuizPhotoText() => Execute(async cancellationToken =>
    {
        Publish(() => _quizMenuOpen = false);
        if (_quiz is not { } quiz || Quiz.TurnId is not { } turnId
            || !AndroidQuizTurnPolicy.CanTogglePhotoText(Quiz, busy: false))
            return;
        await ApplyQuizStateAsync(await quiz.SetPhotoTextVisibleAsync(
            Quiz.Prompt?.ShowTextWithPhoto != true, turnId, cancellationToken),
            cancellationToken);
    });

    /// <summary>More's Mark Known: the word is marked and the quiz moves to the next one.</summary>
    public void MarkQuizWordKnown() => Execute(async cancellationToken =>
    {
        Publish(() => _quizMenuOpen = false);
        if (_quiz is not { } quiz || !Quiz.CanMarkKnown)
            return;
        CancelQuizAutoPlay();
        await ApplyQuizStateAsync(await quiz.MarkKnownAsync(cancellationToken), cancellationToken);
    });

    public void OpenQuizSentence()
    {
        Publish(() => _quizMenuOpen = false);
        if (_quiz is null || !AndroidQuizTurnPolicy.CanOpenSentence(Quiz, Busy.Value))
            return;
        CancelQuizAutoPlay();
        var state = _quiz.OpenSentenceShortcut();
        SentenceDraft.Value = ComposeExtensions.NewTextFieldValue(string.Empty);
        _sentenceDraftTurnId = state.Sentence is null ? null : state.TurnId;
        ApplyQuizState(state);
    }

    public void CancelQuizSentence()
    {
        if (_quiz is not { } quiz || Busy.Value || Quiz.Sentence is null
            || Quiz.IsSentenceSubmitting)
            return;
        var results = Quiz.SentenceResults;
        if (!results.IsDefaultOrEmpty)
        {
            // Issue 435, as iOS since issue 359: no sentence could be graded. Back to the
            // question, saved, so Resume opens the question too. A graded submission has
            // Continue instead.
            if (!results.All(result => result.GradeUnavailable))
                return;
            Execute(async cancellationToken =>
            {
                if (Quiz.Sentence is null)
                    return;
                // A failed save keeps the card, with what was typed, and its Retry.
                var returned = await quiz.CancelUngradedSentenceAsync(cancellationToken);
                if (returned.Sentence is null)
                    Post(ClearSentenceDraft);
                await ApplyQuizStateAsync(returned, cancellationToken);
            });
            return;
        }
        var state = quiz.CancelSentenceShortcut();
        // A refused cancel (a failed save left the card in its error) keeps what was typed.
        if (state.Sentence is null)
            ClearSentenceDraft();
        ApplyQuizState(state);
    }

    /// <summary>The question is back: what was typed for the sentence goes.</summary>
    private void ClearSentenceDraft()
    {
        SentenceDraft.Value = ComposeExtensions.NewTextFieldValue(string.Empty);
        _sentenceDraftTurnId = null;
    }

    public void SubmitQuizSentence() => Execute(async cancellationToken =>
    {
        var text = SentenceDraft.Value.Text ?? string.Empty;
        if (_quiz is not { } quiz || Quiz.Sentence is null
            || string.IsNullOrWhiteSpace(text))
            return;
        await ApplyQuizStateAsync(
            await quiz.SubmitSentenceAsync(text, cancellationToken), cancellationToken);
    });

    public void ContinueAfterQuizSentence() => Execute(async cancellationToken =>
    {
        if (_quiz is not { } quiz || Quiz.Sentence is null)
            return;
        var state = await quiz.ContinueSentenceShortcutAsync(cancellationToken);
        if (state.Sentence is null)
            Post(ClearSentenceDraft);
        await ApplyQuizStateAsync(state, cancellationToken);
    });

    /// <summary>
    /// A sentence turn restored from a saved session (from any client) shows its
    /// saved draft; a turn whose grading was unavailable shows its sentences again.
    /// </summary>
    private void RestoreSentenceDraft(NativeQuizState state)
    {
        if (state.Sentence is null)
        {
            _sentenceDraftTurnId = null;
            return;
        }
        if (state.TurnId is null || _sentenceDraftTurnId == state.TurnId)
            return;
        var results = state.SentenceResults;
        SentenceDraft.Value = ComposeExtensions.NewTextFieldValue(state.SentenceDraft
            ?? (!results.IsDefaultOrEmpty && results.All(result => result.GradeUnavailable)
                ? string.Join("\n", results.Select(result => result.Sentence))
                : string.Empty));
        _sentenceDraftTurnId = state.TurnId;
    }

    /// <summary>Retry repeats the failed command and keeps the graded turn (AF-Q16).</summary>
    public void RetryQuiz() => Execute(async cancellationToken =>
    {
        if (_quiz is not { } quiz)
            return;
        var route = AndroidQuizTurnPolicy.Route(
            Quiz, _quizFailedCommand, _quizLaunch is not null);
        var turnId = Quiz.TurnId;
        NativeQuizState state;
        switch (route)
        {
            case AndroidQuizRetry.Done:
                state = await quiz.DoneAsync(cancellationToken);
                break;
            case AndroidQuizRetry.Sentence:
                state = await quiz.RetryPendingSentenceAsync(cancellationToken);
                // Issue 435: the write retried may be the way back from an ungraded card.
                // Then the question is back, and what was typed goes, as after Cancel.
                if (state.Sentence is null)
                    Post(ClearSentenceDraft);
                break;
            case AndroidQuizRetry.Override:
                state = await quiz.OverrideAsCorrectAsync(cancellationToken);
                NoteQuizResult(AndroidQuizFailedCommand.Override, state);
                break;
            case AndroidQuizRetry.Correction:
                state = await quiz.SubmitCorrectionAsync(
                    Correction.Value.Text ?? string.Empty, cancellationToken);
                NoteQuizResult(AndroidQuizFailedCommand.Correction, state);
                break;
            case AndroidQuizRetry.PendingSave:
                state = await quiz.RetryPendingSaveAsync(cancellationToken);
                NoteQuizResult(_quizFailedCommand, state);
                break;
            case AndroidQuizRetry.Reopen when _quizLaunch is { } launch:
                await ApplyQuizStateAsync(await OpenQuizPageAsync(launch, cancellationToken), cancellationToken);
                return;
            default:
                return;
        }
        await ApplyQuizStateAsync(state, cancellationToken);
        if (!_preview && route is AndroidQuizRetry.Override or AndroidQuizRetry.Correction
                or AndroidQuizRetry.PendingSave
            && state is { Phase: NativePhase.Feedback, RequiresCorrection: false }
            && state.TurnId == turnId)
            _ = AutoAdvanceAsync(turnId);
    });

    /// <summary>
    /// Back from the quiz: closes an overlay first, saves the turn and returns to
    /// the Dashboard. When the presenter refuses to overwrite a newer committed
    /// turn it still routes to Today's Plan, so Back leaves (AF-Q16).
    /// </summary>
    private void BackFromQuiz() => Execute(async cancellationToken =>
    {
        CancelQuizAutoPlay();
        if (_quiz is null)
            return;
        var state = await _quiz.BackAsync(cancellationToken);
        if (AndroidQuizTurnPolicy.BackLeavesQuiz(state)
            && !(state is { Destination: NativeDestination.TodaysPlan,
                Phase: NativePhase.Ready }))
        {
            Publish(() =>
            {
                UpdateQuizState(state);
                Destination = NativeDestination.Dashboard;
            });
            await ReturnToStudyAsync(cancellationToken);
            return;
        }
        await ApplyQuizStateAsync(state, cancellationToken);
    });

    /// <summary>
    /// The presenter counts a photo as shown only after the head drew it. Compose
    /// composed the thumbnail from a decoded bitmap, so report it, without a busy
    /// flash, for exactly the owner, turn and photo that were drawn.
    /// </summary>
    private async Task ReportQuizPhotoRenderedAsync(
        string owner, string turnId, NativeQuizPhotoAsset asset)
    {
        if (_quiz is not { } quiz)
            return;
        try
        {
            await _actions.WaitAsync(_lifetime.Token);
            try
            {
                var current = quiz.State;
                if (_disposed || !ReferenceEquals(_quiz, quiz)
                    || QuizPhotoOwner() != owner
                    || current.TurnId != turnId
                    || !ReferenceEquals(current.Prompt?.Photo, asset)
                    || !AndroidQuizPhotoPolicy.NeedsRenderReport(current, owner)
                    || _media?.TryGetPhoto(asset, out _) != true)
                    return;
                ApplyQuizState(await quiz.PhotoRenderedAsync(turnId, _lifetime.Token));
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
}
