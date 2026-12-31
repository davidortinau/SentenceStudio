using System.Collections.Immutable;
using System.Net.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public sealed partial class NativeQuizPresenter
{
    private async Task<NativeQuizState> StartNewAsync(CancellationToken cancellationToken)
    {
        if (_launch is null || !HasOwner(_launch.UserId) || _contextKey is null || _profile is null)
            return RefuseLaunch();

        var all = _launch.FocusVocabularyIds.IsDefaultOrEmpty
            ? _reachableWords.Where(FocusVocabularySelection.IsUsableVocabularyWord).ToList()
            : FocusVocabularySelection.SelectFocusWords(
                _reachableWords, _launch.FocusVocabularyIds);
        var progressByWord = (await progress.GetByWordIdsForUserAsync(
                all.Select(word => word.Id).ToList(), _launch.UserId))
            .ToDictionary(item => item.VocabularyWordId, StringComparer.Ordinal);
        _learningMode = await progress.GetLearningModeAsync(_launch.UserId);
        if (!HasOwner(_launch.UserId))
            return RefuseLaunch();

        var candidates = all.Select(word =>
        {
            var item = new VocabularyQuizItem
            {
                LearningMode = _learningMode,
                Word = word,
                Progress = progressByWord.GetValueOrDefault(word.Id)
                    ?? new VocabularyProgress { VocabularyWordId = word.Id, UserId = _launch.UserId },
                RequiresFullSessionDemonstration = !_launch.FocusVocabularyIds.IsDefaultOrEmpty,
                IsDueOnlySession = _launch.DueOnly
            };
            if (item.RequiresFullSessionDemonstration)
                item.CaptureKnownWordShortcutBaseline();
            return item;
        }).ToList();
        var noFreshWords = false;
        if (_launch.FocusVocabularyIds.IsDefaultOrEmpty)
        {
            // Fresh words (issue 432) are other words: the quizzes just finished are left out
            // before the selection, so a word that left one on its session answers but is not
            // Known yet is not asked again at once.
            var everyWord = candidates;
            if (_freshExclusions.Count > 0)
                candidates = everyWord.Where(item =>
                    !_freshExclusions.Contains(item.Word.Id)).ToList();
            var selected = await eligibility.SelectAsync(
                _launch.UserId, _launch.DueOnly, candidates, cancellationToken);
            if (!HasOwner(_launch.UserId))
                return RefuseLaunch();
            var reachableIds = candidates.Select(item => item.Word.Id)
                .ToHashSet(StringComparer.Ordinal);
            if (selected.Batch is null || selected.Batch.Count > BatchSize
                || selected.Batch.Any(item =>
                    item is null
                    || !reachableIds.Contains(item.Word.Id)
                    || item.Progress?.UserId != _launch.UserId)
                || selected.Batch.Select(item => item.Word.Id)
                    .Distinct(StringComparer.Ordinal).Count() != selected.Batch.Count
                || selected.AllMastered
                    && (selected.Batch.Count > 0
                        || candidates.Any(item => !item.IsKnown)))
                throw new NotSupportedException(
                    "Quiz eligibility returned an unowned, duplicated, or unsupported batch.");

            _batch = selected.Batch.ToList();
            _allMasteredAtLaunch = selected.AllMastered;
            if (_batch.Count == 0 && candidates.Count != everyWord.Count)
            {
                // Nothing but the words just finished is left. "Every word Known" is said only
                // when it is true of them too; mastery is never raised to make it so.
                noFreshWords = everyWord.Any(item => !item.IsKnown);
                _allMasteredAtLaunch = !noFreshWords;
            }
        }
        else
        {
            // Known words are never scheduled (docs/known-words-plan.md): a focus set drops the
            // words that are Known now (marked since the plan was built), unless none is left.
            var open = candidates.Where(item => !item.IsKnown).ToList();
            _batch = (open.Count > 0 ? open : candidates).Take(BatchSize).ToList();
            _allMasteredAtLaunch = false;
        }

        _sessionWordIds = _batch.Select(item => item.Word.Id).ToHashSet(StringComparer.Ordinal);
        _round = [];
        _roundArchive = [];
        _clock.Stop();
        _pending = null;
        _overrideRetryPending = false;
        _correctionRetryPending = false;
        _needsResumeAfterCommitFailure = false;
        _pendingSync = pendingWrites.IsPending(_launch.UserId);
        _turnIndex = 0;
        _roundCursor = 0;
        _roundsCompleted = 0;
        _wordsMastered = 0;
        _totalTurns = 0;
        _correctCount = 0;
        _requiresCorrection = false;
        ResetSentenceSubmission();

        if (_batch.Count == 0)
        {
            if (_allMasteredAtLaunch)
            {
                // Source all-mastered-at-launch has no ActivitySession or
                // timer; the assigned plan card is completed only on Done.
                _allMasteredAtLaunch = true;
                return SetState(SummaryState());
            }
            return SetState(new(NativePhase.Empty, NativeDestination.VocabularyQuiz,
                ErrorKey: noFreshWords ? NativeText.QuizNoFreshWords : NativeText.QuizEmpty));
        }

        await LoadSentenceHintsAsync(cancellationToken);
        if (!await EnsureAdHocRowAsync(cancellationToken))
            return RefuseLaunch();

        _clock.Start(_adHocPlanItemId ?? _launch.PlanItemId, TimeSpan.Zero);
        try
        {
            return await SetupRoundAsync(cancellationToken);
        }
        catch
        {
            _clock.Stop();
            throw;
        }
    }

    /// <summary>
    /// A quiz started outside the plan records its time on an ad-hoc plan row. Made at the first
    /// question, or when resuming a run another client saved without one this device has.
    /// </summary>
    private async Task<bool> EnsureAdHocRowAsync(CancellationToken cancellationToken)
    {
        if (_launch is null)
            return false;
        if (_launch.PlanItemId.Length > 0 || !string.IsNullOrWhiteSpace(_planItemRowId))
            return true;
        var adHoc = await planProgress.StartAdHocSessionAsync(
            _launch.UserId, PlanActivityType.VocabularyReview,
            !_launch.DueOnly && _launch.ResourceIds.Length == 1
                ? _launch.ResourceIds[0] : null,
            _launch.SkillId, _batch.Select(item => item.Word.Id).ToArray(),
            estimatedMinutes: 10, cancellationToken);
        if (string.IsNullOrWhiteSpace(adHoc) || !HasOwner(_launch.UserId))
            return false;
        var rowId = await quizQueries.FindAdHocRowIdAsync(
            _launch.UserId, _launch.PlanDate, adHoc, cancellationToken);
        if (rowId is null)
            return false;
        _adHocPlanItemId = adHoc;
        _planItemRowId = rowId;
        return true;
    }

    private async Task<NativeQuizState> SetupRoundAsync(CancellationToken cancellationToken)
    {
        _batch.RemoveAll(item => item.ReadyToRotateOut);
        if (_batch.Count == 0)
            return await CompleteAsync(cancellationToken);

        var (window, nextCursor) = RoundSampler.NextWindow(
            _batch, _roundCursor, TurnsPerRound);
        _roundCursor = nextCursor;
        _round = window.OrderBy(_ => Guid.NewGuid()).ToList();
        _roundArchive = _round.ToList();
        VocabQuizRound.Begin(_batch);
        _turnIndex = 0;
        _turnId = Guid.NewGuid().ToString("N");
        _turnScoredElsewhere = false;
        _pending = null;
        _requiresCorrection = false;
        _overrideRetryPending = false;
        _correctionRetryPending = false;
        _promptUsesNative = _displayDirection switch
        {
            "NativeToTarget" => true,
            "Mixed" => Random.Shared.Next(2) == 0,
            _ => false
        };
        _mode = _round[0].ChooseInteractionMode();
        var state = await PresentQuestionAsync(
            _promptUsesNative, _mode, graded: false, cancellationToken);
        if (state.Phase == NativePhase.Blocked)
        {
            _clock.Stop();
            return SetState(state);
        }
        await SaveSnapshotAsync(summaryVisible: false, cancellationToken);
        return SetState(state with { HasPendingSync = _pendingSync });
    }

    private async Task<NativeQuizState> PresentQuestionAsync(
        bool promptUsesNative, string mode, bool graded, CancellationToken cancellationToken)
    {
        if (_launch is null || _profile is null || _turnIndex >= _round.Count)
            return RefuseLaunch();
        var item = _round[_turnIndex];
        _promptUsesNative = promptUsesNative;
        _mode = mode;
        _audioHeard = false; // Restored turns must re-engage with audio before answering.
        _heardAnswerChoices.Clear();
        _choicesRevealed = false;
        StopActiveAudio();
        ResetSentenceHints(VocabQuizSentenceHintTransition.LoadCurrentItem);
        _feedbackStartedAt = null;

        var promptTerm = promptUsesNative
            ? item.Word.NativeLanguageTerm!
            : item.Word.TargetLanguageTerm!;
        var language = promptUsesNative
            ? _profile.NativeLanguage
            : item.Word.Language ?? _profile.TargetLanguage;
        var mediaError = false;
        try
        {
            _audioAvailable = quizPreferences.UseAudioPrompt
                && await media.CanPlayPromptAsync(promptTerm, language, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Quiz prompt audio is unavailable: {Failure}",
                ex.GetType().Name);
            _audioAvailable = false;
            mediaError = true;
        }
        _photoAsset = null;
        if (!string.IsNullOrWhiteSpace(item.Word.MnemonicImageUri)
            && (quizPreferences.UsePhotoPrompt || quizPreferences.ShowMnemonicImage))
        {
            try
            {
                _photoAsset = await media.LoadPhotoAsync(
                    item.Word.MnemonicImageUri, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException
                || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Quiz photo could not be loaded: {Failure}",
                    ex.GetType().Name);
                mediaError = true;
            }
        }
        _photoLoaded = _photoAsset is not null;
        _photoDesired = _photoLoaded && quizPreferences.UsePhotoPrompt;
        _photoVisible = false;
        if (graded && _pending is not null)
            ApplyFeedbackPhotoRule(_pending.WasCorrect);
        if (!HasOwner(_launch.UserId))
            return RefuseLaunch();
        if (!NativeQuizModality.CanPresent(
            promptUsesNative, mode, quizPreferences,
            !string.IsNullOrWhiteSpace(item.Word.MnemonicImageUri),
            _profile.VocabQuizShowTextWithPhoto,
            _audioAvailable, photoRendered: false))
            return BlockMediaTurn();

        if (mode == "MultipleChoice")
        {
            _choices = await choices.CreateAsync(
                _launch.UserId, item.Word, _reachableWords,
                promptUsesNative, cancellationToken);
            ValidateChoices(item.Word, promptUsesNative, _choices);
            _answerAudioAvailable = promptUsesNative
                && quizPreferences.UseAudioPrompt;
            if (_answerAudioAvailable)
            {
                foreach (var choice in _choices)
                {
                    bool canPlay;
                    try
                    {
                        canPlay = await media.CanPlayPromptAsync(
                            choice.Text, choice.AudioLanguage ?? _profile.TargetLanguage,
                            cancellationToken);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException
                        || ex is OperationCanceledException
                            && !cancellationToken.IsCancellationRequested)
                    {
                        logger.LogWarning("Quiz answer audio unavailable: {Failure}",
                            ex.GetType().Name);
                        canPlay = false;
                        mediaError = true;
                    }
                    if (!canPlay)
                    {
                        _answerAudioAvailable = false;
                        break;
                    }
                }
            }
        }
        else
        {
            _choices = [];
            _answerAudioAvailable = false;
        }
        if (!HasOwner(_launch.UserId))
            return RefuseLaunch();

        _questionStartedAt = _clock.Elapsed;
        // Source VocabQuiz.razor sets up the question and then starts PlayWordAudio without
        // awaiting it. Here the turn is returned (and saved) first; the head renders it and
        // then calls PlayAutoPromptAsync, so the learner sees the prompt before hearing it.
        _autoPlayTurnId = quizPreferences.AutoPlayVocabAudio && _audioAvailable
            ? _turnId : null;
        return QuestionState(graded, mediaError ? NativeText.ConnectionError : null);
    }

    private NativeQuizState QuestionState(bool graded, string? errorKey = null)
    {
        var word = _round[_turnIndex].Word;
        if (!NativeQuizModality.CanPresent(
            _promptUsesNative, _mode, quizPreferences,
            !string.IsNullOrWhiteSpace(word.MnemonicImageUri),
            _profile!.VocabQuizShowTextWithPhoto,
            _audioAvailable, _photoLoaded && _photoVisible))
            return BlockMediaTurn();

        // A native-language prompt is answered with target-language options: written, or
        // audio letters that may be picked at once, as in the source.
        // The target form is shown in feedback either way.
        var responseIsTarget = _mode == "Text"
            || _promptUsesNative && _choices.Length > 0;
        var correctFeedback = graded && _pending?.WasCorrect == true;
        var prompt = NativeQuizModality.Render(
            word, _promptUsesNative, quizPreferences,
            _profile!.VocabQuizShowTextWithPhoto,
            _audioAvailable, _audioHeard,
            _photoLoaded, _photoVisible,
            responseIsTarget, _profile.NativeLanguage,
            _profile.TargetLanguage,
            isAnswerFeedbackVisible: graded) with
        {
            Photo = _photoAsset,
            // The learner's show/hide choice is the only request; grading sets its starting
            // value (ApplyFeedbackPhotoRule), so Hide image on correct feedback stays hidden.
            PhotoRequested = _photoAsset is not null && _photoDesired,
            CanTogglePhoto = _photoAsset is not null
                && (quizPreferences.UsePhotoPrompt
                    || graded && quizPreferences.ShowMnemonicImage),
            CanTogglePhotoText = VocabQuizPhotoTextPolicy.IsTextToggleEligible(
                _photoAsset is not null, quizPreferences.UsePhotoPrompt, _promptUsesNative),
            ShowTextWithPhoto = _profile.VocabQuizShowTextWithPhoto
        };
        // After grading the image may be shown with the photo prompt off (mnemonic reveal or
        // the learner's Show image); before grading only the photo prompt shows it.
        if (graded && _photoAsset is not null && _photoVisible)
            prompt = prompt with {
                ShowPhoto = true,
                PhotoUri = word.MnemonicImageUri
            };

        var completeForm = correctFeedback && _mode == "Text"
            ? VocabQuizSourcePolicy.EvaluateAnswer(
                "Text", _pending!.UserInput ?? string.Empty,
                _pending.ExpectedAnswer ?? string.Empty, AnswerLanguage).CompleteForm
            : null;
        var hints = CurrentSentenceHints();
        return new NativeQuizState(
            graded ? NativePhase.Feedback : NativePhase.Ready,
            NativeDestination.VocabularyQuiz,
            prompt,
            // What the other choices are is part of the answer.
            graded ? _choices : _askedChoices = Kept(_askedChoices, _choices.Select(choice => choice with { Other = null })),
            _mode,
            graded ? _pending?.WasCorrect == true
                ? NativeText.QuizCorrect : NativeText.QuizIncorrect : null,
            graded ? _pending?.ExpectedAnswer : null,
            errorKey,
            RequiresCorrection: _requiresCorrection,
            CanSubmit: !graded && prompt.TargetLanguageEngaged,
            // A word that leaves the round (mastered or marked Known) still counts as asked:
            // the position counts up and the total is the round as it started (issue 920).
            CurrentTurn: RoundStartCount() - _round.Count + _turnIndex + 1,
            TurnsInRound: RoundStartCount(),
            TotalTurns: _totalTurns,
            CorrectCount: _correctCount,
            RoundsCompleted: _roundsCompleted,
            Elapsed: _clock.Elapsed,
            HasPendingSync: _pendingSync,
            TurnId: _turnId,
            SelectedAnswer: graded ? _pending?.UserInput : null,
            AnswerWasCorrect: graded ? _pending?.WasCorrect : null,
            CompleteForm: completeForm,
            FeedbackMnemonicText: correctFeedback && quizPreferences.ShowMnemonicImage
                && !string.IsNullOrWhiteSpace(word.MnemonicText)
                    ? word.MnemonicText : null,
            FeedbackPhotoCandidateUri: correctFeedback && quizPreferences.ShowMnemonicImage
                && _photoAsset is not null && !string.IsNullOrWhiteSpace(word.MnemonicImageUri)
                    ? word.MnemonicImageUri : null)
        {
            SentenceHints = _sentenceHintsExpanded ? hints : [],
            CanShowSentenceHints = VocabQuizSentenceHintPolicy.ShouldShowButton(_promptUsesNative),
            SentenceHintsExpanded = _sentenceHintsExpanded,
            CanPlayAnswerAudio = _answerAudioAvailable,
            HeardAnswerChoiceIndices =
                _heardAnswerChoices.Order().ToImmutableArray(),
            Marks = _marks = Kept(_marks, VocabQuizRound.Marks(_roundArchive, _round.Skip(_turnIndex).ToList(), graded)),
            WaitsForNext = graded && _pending is { } waiting && VocabQuizRound.WaitsForNext(_mode, waiting.WasCorrect),
            Asked = graded ? (_promptUsesNative ? word.NativeLanguageTerm : word.TargetLanguageTerm)?.Trim() : null,
            Example = correctFeedback && _sentenceHints.TryGetValue(word.Id, out var examples) && examples.Count > 0
                ? examples[0].TargetSentence : null,
            FeedbackStartedAt = graded && !_requiresCorrection
                && !(_pending is { } answered && VocabQuizRound.WaitsForNext(_mode, answered.WasCorrect))
                ? (_feedbackStartedAt ??= DateTimeOffset.UtcNow) : null,
            AutoAdvanceDurationMs = quizPreferences.AutoAdvanceDuration,
            ChoicesHidden = ChoicesHiddenFor(graded),
            ChoicesRevealDelayMs = ChoicesHiddenFor(graded)
                ? quizPreferences.HideChoicesRevealDelayMs : 0
        };
    }

    /// <summary>
    /// Source (VocabQuiz.razor, after grading): with a mnemonic image and Show mnemonic image on,
    /// the image toggle is offered and the image starts shown if the photo prompt is on or the
    /// answer was correct, hidden otherwise. With the setting off the learner's choice stands.
    /// </summary>
    private void ApplyFeedbackPhotoRule(bool correct)
    {
        if (_photoAsset is null || !quizPreferences.ShowMnemonicImage)
            return;
        _photoDesired = quizPreferences.UsePhotoPrompt || correct;
        if (!_photoDesired)
            _photoVisible = false;
    }

    private NativeQuizState BlockMediaTurn()
    {
        _choices = [];
        _photoLoaded = false;
        _photoDesired = false;
        _photoVisible = false;
        _clock.Stop();
        logger.LogWarning("Quiz turn was refused because no safe prompt or target-language response is available.");
        return new(NativePhase.Blocked, NativeDestination.VocabularyQuiz,
            ErrorKey: NativeText.QuizUnavailable, HasPendingSync: _pendingSync);
    }

    private NativeQuizState SummaryState()
    {
        if (_launch is null || !HasOwner(_launch.UserId))
            return new(NativePhase.Blocked, NativeDestination.VocabularyQuiz,
                ErrorKey: NativeText.QuizUnavailable);

        var reachable = _reachableWords.Select(word => word.Id)
            .ToHashSet(StringComparer.Ordinal);
        if (_roundArchive.Any(item =>
            item.Progress?.UserId != _launch.UserId
            || item.Progress.VocabularyWordId != item.Word.Id
            || !reachable.Contains(item.Word.Id)))
            return new(NativePhase.Blocked, NativeDestination.VocabularyQuiz,
                ErrorKey: NativeText.QuizUnavailable);

        var results = _roundArchive.Select(item => new NativeQuizResult(
            item.Word.Id, item.Word.TargetLanguageTerm!,
            item.Word.NativeLanguageTerm!, item.WasCorrectThisSession,
            item.ReadyToRotateOut, item.MarkedKnownByLearner))
            .ToImmutableArray();
        return new(
            NativePhase.Summary,
            NativeDestination.QuizSummary,
            CurrentTurn: _round.Count,
            TurnsInRound: _round.Count,
            TotalTurns: _totalTurns,
            CorrectCount: _correctCount,
            RoundsCompleted: _roundsCompleted,
            Elapsed: _clock.Elapsed,
            HasPendingSync: _pendingSync,
            WordsMastered: _wordsMastered,
            Results: results)
        {
            Words = [.. _roundArchive.Select(VocabQuizRound.Word)],
            MissesComeBack = _missesComeBack,
            AllWordsKnown = _allMasteredAtLaunch && results.IsEmpty,
            NoWordsLeft = !_allMasteredAtLaunch
                && _batch.All(item => item.ReadyToRotateOut)
        };
    }

    /// <summary>
    /// Daily Review takes the misses of the last day whose plan had a finished step. Finishing a quiz
    /// from the plan finishes one.
    /// </summary>
    private async Task FindWhetherMissesComeBackAsync(CancellationToken cancellationToken)
    {
        _missesComeBack = _launch is { PlanItemId.Length: > 0 };
        if (_missesComeBack || _launch is null)
            return;
        try
        {
            using var lease = plans.ForOwner(_launch.UserId);
            var plan = await lease.Service.GetTodayAsync(cancellationToken);
            _missesComeBack = plan?.GeneratedForDate == _launch.PlanDate && plan.Items.Any(item => item.IsCompleted);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Today's plan could not be read for the quiz summary.");
        }
    }

    private void ValidateChoices(
        VocabularyWord question, bool promptUsesNative,
        ImmutableArray<NativeQuizChoice> options)
    {
        var answer = promptUsesNative
            ? question.TargetLanguageTerm!
            : question.NativeLanguageTerm!;
        var reachableAnswers = _reachableWords.Select(word =>
                promptUsesNative ? word.TargetLanguageTerm : word.NativeLanguageTerm)
            .Where(term => !string.IsNullOrWhiteSpace(term))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (options.IsDefaultOrEmpty || options.Length is < 2 or > 4
            || options.Any(choice => !reachableAnswers.Contains(choice.Text))
            || options.Select(choice => choice.Text)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Length
            || options.Count(choice =>
                string.Equals(choice.Text, answer, StringComparison.OrdinalIgnoreCase)) != 1)
        {
            throw new NotSupportedException(
                "Quiz choices need at least two distinct owner-reachable answers, including exactly one correct answer.");
        }
    }

    private bool _missesComeBack;
    private ImmutableArray<NativeQuizChoice> _askedChoices = [];
    private ImmutableArray<VocabQuizMark> _marks = [];

    // The same list again when nothing in it changed, so a state equals the one on screen.
    private static ImmutableArray<T> Kept<T>(ImmutableArray<T> last, IEnumerable<T> next) =>
        next.ToImmutableArray() is var list && list.AsSpan().SequenceEqual(last.AsSpan()) ? last : list;

    /// <summary>The round's size as it started: the archive holds every word the round began with.</summary>
    private int RoundStartCount() => Math.Max(_roundArchive.Count, _round.Count);

    private async Task SaveSnapshotAsync(bool summaryVisible, CancellationToken cancellationToken)
    {
        if (_launch is null || _contextKey is null
            || string.IsNullOrWhiteSpace(_planItemRowId) || _batch.Count == 0
            || _round.Count == 0 || !HasOwner(_launch.UserId))
            throw new InvalidOperationException("A current owner and question are required to persist quiz state.");

        var snapshot = new VocabQuizSessionSnapshot
        {
            PlanItemId = _launch.PlanItemId,
            FocusVocabularyIds = _launch.FocusVocabularyIds.IsDefault
                ? [] : _launch.FocusVocabularyIds,
            ResourceIds = _launch.ResourceIds.IsDefault ? [] : _launch.ResourceIds,
            DueOnly = _launch.DueOnly,
            SkillId = _launch.SkillId,
            BatchPool = _batch.Select(ToBatchSnapshot).ToArray(),
            RoundWordOrder = _round.Select(item => item.Word.Id).ToArray(),
            RoundCursor = _roundCursor,
            CurrentTurnInRound = _turnIndex,
            RoundsCompleted = _roundsCompleted,
            WordsMastered = _wordsMastered,
            TotalTurns = _totalTurns,
            CorrectCount = _correctCount,
            SessionItemsWordIds = _roundArchive.Select(item => item.Word.Id).ToArray(),
            PromptUsesNativeLanguage = _promptUsesNative,
            UserMode = _mode
        };
        var stored = new VocabQuizSavedState
        {
            UserId = _launch.UserId,
            PlanDate = _launch.PlanDate,
            LaunchContextKey = _contextKey,
            PlanItemRowId = _planItemRowId,
            AdHocPlanItemId = _adHocPlanItemId,
            IsRepractice = _launch.IsRepractice,
            DisplayDirection = _displayDirection!,
            TurnId = _turnId,
            SavedBy = NativeInstallId.Get(preferences),
            TurnScoredElsewhere = _turnScoredElsewhere,
            Snapshot = snapshot,
            PendingAttempt = _pending,
            RequiresCorrection = _requiresCorrection,
            SummaryVisible = summaryVisible,
            ElapsedTicks = _clock.Elapsed.Ticks,
            SentenceSubmissionId = _sentenceSubmissionId,
            SentenceSourceInput = _sentenceInput,
            SentenceSubmittedOn = _sentenceSubmittedOn,
            SentenceResults = _sentenceResults,
            SentenceCreditApplied = _sentenceCreditApplied
        };
        var session = await sessions.SaveSnapshotAsync(
            _launch.UserId, ActivityType, _contextKey, stored.Serialize())
            ?? throw new InvalidOperationException("Quiz snapshot persistence returned no session.");
        if (!HasOwner(_launch.UserId))
            throw new UnauthorizedAccessException(
                "Quiz owner changed during persistence; further writes are refused.");
        _resumable = session;
        _stored = stored;
        _needsResumeAfterCommitFailure = false;
    }

    private static VocabQuizBatchItemSnapshot ToBatchSnapshot(VocabularyQuizItem item) => new()
    {
        WordId = item.Word.Id,
        SessionCorrectCount = item.SessionCorrectCount,
        SessionMCCorrect = item.SessionMCCorrect,
        SessionTextCorrect = item.SessionTextCorrect,
        PendingRecognitionCheck = item.PendingRecognitionCheck,
        LostKnownThisSession = item.LostKnownThisSession,
        WasCorrectThisSession = item.WasCorrectThisSession,
        IsDueOnlySession = item.IsDueOnlySession,
        RequiresFullSessionDemonstration = item.RequiresFullSessionDemonstration,
        UseKnownWordShortcut = item.UseKnownWordShortcut,
        RecognitionDemonstrationsBaseline = item.RecognitionDemonstrationsBaseline,
        ProductionDemonstrationsBaseline = item.ProductionDemonstrationsBaseline,
        WrongAnswer = item.WrongAnswer
    };
}
