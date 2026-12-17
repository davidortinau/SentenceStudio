using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public sealed partial class NativeQuizPresenter
{
    private IReadOnlyDictionary<string, IReadOnlyList<VocabQuizSentenceHint>> _sentenceHints =
        new Dictionary<string, IReadOnlyList<VocabQuizSentenceHint>>(StringComparer.Ordinal);
    private bool _sentenceHintsExpanded;
    // The turn whose sample sentence was asked for, whether the head has started that request,
    // and the turn whose request failed.
    private string? _sentenceHintWritingTurnId;
    private bool _sentenceHintWriteStarted;
    private string? _sentenceHintFailedTurnId;
    private NativeQuizPhotoAsset? _photoAsset;
    private bool _photoDesired;
    private bool _answerAudioAvailable;
    private readonly HashSet<int> _heardAnswerChoices = [];
    private DateTimeOffset? _feedbackStartedAt;
    private bool _choicesRevealed;

    private async Task LoadSentenceHintsAsync(CancellationToken cancellationToken)
    {
        _sentenceHints = new Dictionary<string, IReadOnlyList<VocabQuizSentenceHint>>(
            StringComparer.Ordinal);
        _sentenceHintsExpanded = false;
        _sentenceHintWritingTurnId = null;
        _sentenceHintWriteStarted = false;
        _sentenceHintFailedTurnId = null;
        if (_launch is null || _profile is null || !HasOwner(_launch.UserId)
            || _batch.Count == 0)
            return;
        try
        {
            using var hintScope = scopes.CreateScope();
            var hints = await hintScope.ServiceProvider
                .GetRequiredService<ExampleSentenceRepository>()
                .GetQuizHintsForWordsAsync(
                    _launch.UserId, _batch.Select(item => item.Word.Id),
                    _profile.TargetCEFRLevel,
                    VocabQuizSentenceHintPolicy.MaxHintsPerTurn,
                    cancellationToken);
            if (!HasOwner(_launch.UserId))
                return;
            _sentenceHints = hints.GroupBy(item => item.VocabularyWordId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key,
                    group => (IReadOnlyList<VocabQuizSentenceHint>)group
                        .Take(VocabQuizSentenceHintPolicy.MaxHintsPerTurn).ToArray(),
                    StringComparer.Ordinal);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Owner-scoped quiz sentence examples are unavailable.");
        }
    }

    private ImmutableArray<NativeQuizSentenceHint> CurrentSentenceHints()
    {
        if (_turnIndex >= _round.Count || _launch is null || !HasOwner(_launch.UserId))
            return [];
        _sentenceHints.TryGetValue(_round[_turnIndex].Word.Id, out var available);
        return VocabQuizSentenceHintPolicy.GetHintsForTurn(_promptUsesNative, available)
            .Select(item => new NativeQuizSentenceHint(
                item.ExampleSentenceId, item.TargetSentence))
            .ToImmutableArray();
    }

    /// <summary>
    /// Shows or hides the word's stored sample sentences. A word with none has one asked for:
    /// the state then carries <see cref="NativeQuizState.SentenceHintWriting"/> and the head
    /// calls <see cref="WriteSentenceHintAsync"/>. A failed request is asked again.
    /// </summary>
    public NativeQuizState ToggleSentenceHints()
    {
        if (_launch is null || !HasOwner(_launch.UserId)
            || State.Phase is not (NativePhase.Ready or NativePhase.Feedback)
            || State.Overlay != NativeQuizOverlay.None || State.Sentence is not null
            || _turnIndex >= _round.Count
            || !VocabQuizSentenceHintPolicy.ShouldShowButton(_promptUsesNative))
            return RefuseInvalidAction();
        var available = CurrentSentenceHints();
        if (available.IsDefaultOrEmpty)
        {
            if (_sentenceHintWritingTurnId == _turnId)
                return State;
            _sentenceHintWritingTurnId = _turnId;
            _sentenceHintWriteStarted = false;
            _sentenceHintFailedTurnId = null;
            return SetState(State);
        }
        _sentenceHintsExpanded = VocabQuizSentenceHintPolicy.GetExpandedState(
            _sentenceHintsExpanded, isEligible: true,
            VocabQuizSentenceHintTransition.Toggle);
        return SetState(State with
        {
            SentenceHintsExpanded = _sentenceHintsExpanded,
            SentenceHints = _sentenceHintsExpanded ? available : []
        });
    }

    /// <summary>
    /// Writes the sample sentence <see cref="ToggleSentenceHints"/> asked for: the word's stored
    /// sentences when a second read finds some, otherwise one AI sentence, saved on the word as
    /// a suggestion; then shown. The gate is held only
    /// to read the turn and to record the result, so the learner can answer meanwhile. A sentence
    /// that arrives after the quiz moved on is kept for the word's next turn.
    /// </summary>
    public async Task<NativeQuizState> WriteSentenceHintAsync(
        string turnId, CancellationToken cancellationToken = default)
    {
        NativeQuizLaunch launch;
        VocabularyWord word;
        string language;
        string? cefrLevel;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_disposed || _launch is null || !HasOwner(_launch.UserId) || _profile is null
                || _sentenceHintWritingTurnId != turnId || _sentenceHintWriteStarted
                || _turnId != turnId || _turnIndex >= _round.Count || _promptUsesNative)
                return State;
            _sentenceHintWriteStarted = true;
            launch = _launch;
            word = _round[_turnIndex].Word;
            language = word.Language ?? _profile.TargetLanguage;
            cefrLevel = _profile.TargetCEFRLevel;
        }
        finally
        {
            _gate.Release();
        }

        IReadOnlyList<VocabQuizSentenceHint> hints = [];
        try
        {
            using var writeScope = scopes.CreateScope();
            // Read again first: the batch load may have failed, or a sentence was added since,
            // and a new one is never written on top of sentences the word has.
            hints = await writeScope.ServiceProvider.GetRequiredService<ExampleSentenceRepository>()
                .GetQuizHintsForWordsAsync(
                    launch.UserId, [word.Id], cefrLevel,
                    VocabQuizSentenceHintPolicy.MaxHintsPerTurn, cancellationToken);
            if (hints.Count == 0)
                hints = [await writeScope.ServiceProvider.GetRequiredService<INativeResourceStore>()
                    .CreateOwnedQuizSentenceHintAsync(
                        launch.UserId, word.Id, language, cefrLevel, cancellationToken)];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ClearSentenceHintRequest(turnId);
            throw;
        }
        catch (Exception ex)
        {
            hints = [];
            logger.LogWarning(ex, "A quiz sample sentence could not be written.");
        }

        try
        {
            await _gate.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            ClearSentenceHintRequest(turnId);
            throw;
        }
        try
        {
            if (_disposed)
                throw new OperationCanceledException();
            if (!ReferenceEquals(_launch, launch))
                return State;
            if (!HasOwner(launch.UserId))
                return RefuseLaunch();
            if (hints.Count > 0)
                // Replaced, never changed in place: a batch load swaps this dictionary too.
                _sentenceHints = new Dictionary<string, IReadOnlyList<VocabQuizSentenceHint>>(
                    _sentenceHints, StringComparer.Ordinal) { [word.Id] = hints };
            // Another question asked for its own sentence meanwhile, or the batch was reloaded.
            if (_sentenceHintWritingTurnId != turnId)
                return State;
            ClearSentenceHintRequest(turnId);
            if (_turnId != turnId)
                return State;
            if (hints.Count == 0)
                _sentenceHintFailedTurnId = turnId;
            if (State.Phase is not (NativePhase.Ready or NativePhase.Feedback)
                || State.Sentence is not null)
                return State;
            if (hints.Count > 0 && State.Overlay == NativeQuizOverlay.None)
                _sentenceHintsExpanded = true;
            return SetState(State with
            {
                SentenceHintsExpanded = _sentenceHintsExpanded,
                SentenceHints = _sentenceHintsExpanded ? CurrentSentenceHints() : []
            });
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ClearSentenceHintRequest(string turnId)
    {
        if (_sentenceHintWritingTurnId != turnId)
            return;
        _sentenceHintWritingTurnId = null;
        _sentenceHintWriteStarted = false;
    }

    /// <summary>True while <paramref name="state"/> shows the question of <paramref name="markedTurnId"/>.</summary>
    private static bool SentenceHintMarks(NativeQuizState state, string? markedTurnId) =>
        markedTurnId is not null && state.TurnId == markedTurnId
        && state.Phase is NativePhase.Ready or NativePhase.Feedback
        && state.Sentence is null;

    private void ResetSentenceHints(VocabQuizSentenceHintTransition transition)
    {
        _sentenceHintsExpanded = VocabQuizSentenceHintPolicy.GetExpandedState(
            _sentenceHintsExpanded,
            !CurrentSentenceHints().IsDefaultOrEmpty,
            transition);
        // A failure is shown for the question it happened on, through its feedback.
        if (transition != VocabQuizSentenceHintTransition.AnswerFeedback)
            _sentenceHintFailedTurnId = null;
    }

    // Issue 757: with Hide answer choices on, a multiple-choice question opens with its options
    // hidden until the learner asks for them; grading always shows them.
    private bool ChoicesHiddenFor(bool graded) =>
        !graded && !_choicesRevealed && _mode == "MultipleChoice" && _choices.Length > 0
        && quizPreferences.HideChoicesUntilRevealed;

    /// <summary>
    /// Shows the hidden options. A timed reveal passes the turn it was started for and is
    /// refused when the quiz has moved on, so it never shows the next question's options early.
    /// </summary>
    public NativeQuizState RevealChoices(string? turnId = null)
    {
        if (_launch is null || !HasOwner(_launch.UserId) || !State.ChoicesHidden
            || State.Phase != NativePhase.Ready
            || turnId is not null && State.TurnId != turnId)
            return RefuseInvalidAction();
        _choicesRevealed = true;
        return SetState(State with { ChoicesHidden = false, ChoicesRevealDelayMs = 0 });
    }
}
