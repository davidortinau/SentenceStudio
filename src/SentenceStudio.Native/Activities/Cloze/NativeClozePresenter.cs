using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>
/// Cloze (activities.md 4). Eight AI sentences
/// with the target word blanked and the native translation shown; the learner
/// types the missing word (lenient on Korean particles) or picks one of five
/// target-language choices. A right answer goes on after <see cref="AdvanceDelay"/>,
/// a wrong choice waits for Next, and a missed typed answer is typed again first. Only the
/// first answer to a sentence counts: it writes a Clozure UserActivity and, for a
/// linked word, a weight 1.2 Sentence attempt. Every read
/// and write is bound to the launch owner and refused when that owner is
/// absent or changed, and an AI failure is shown as an error, not an empty list.
/// </summary>
public sealed class NativeClozePresenter(
    NativeActivityOwner owner,
    NativeActivityTimer timer,
    NativeClozeSentenceSource sentences,
    INativeUserActivityWriter activities,
    VocabularyQuizPreferences quizPreferences,
    INativeShadowingSpeech speech,
    INativeShadowingPlayer player,
    IServiceScopeFactory scopes,
    NativePendingWrites pendingWrites,
    ILogger<NativeClozePresenter> logger) : IDisposable
{
    public const int SentenceCount = 8;
    public const string AttemptActivity = "Clozure";
    public const float DifficultyWeight = 1.2f;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly NativeActivityExit _exit = new();
    private readonly NativeActivityLoad _load = new();
    private List<NativeClozeChallenge> _sentences = [];
    private NativeActivityLaunch? _launch;
    private NativeClozeState _state = new(NativePhase.Idle);
    private string _mode = NativeClozeInputMode.Text;
    private int _index;
    private int _generation;
    private ImmutableArray<string> _options = [];
    private string _typed = string.Empty;
    private readonly List<ClozeAnswered> _results = [];
    private ClozeAnswered? _answered;
    private bool _mustRetype;
    private bool _wrongAgain;
    private DateTimeOffset? _feedbackStartedAt;
    private TimeSpan? _advanceDelay;
    private NativeClozeSound _sound;
    private long _soundRequest;
    private bool _hearsEnd;
    private NativeMessage? _notice;
    private string? _errorKey;
    private bool _disposed;
    private bool _exited;

    /// <summary>The Back/Exit fence (tests force continuation ordering through it).</summary>
    internal NativeActivityExit ExitFence => _exit;

    /// <summary>The quiz's delay, by the learner's own setting.</summary>
    public TimeSpan AdvanceDelay
    {
        get => _advanceDelay ?? TimeSpan.FromMilliseconds(quizPreferences.AutoAdvanceDuration);
        internal set => _advanceDelay = value;
    }

    public NativeClozeState State =>
        _launch is not null && !owner.IsActive(_launch.UserId)
            && _state.Destination != NativeDestination.TodaysPlan
            ? new(NativePhase.Blocked, ErrorKey: NativeClozeText.Unavailable)
            : _state;

    public event Action<NativeClozeState>? StateChanged;

    public async Task<NativeClozeState> OpenAsync(
        NativeActivityLaunch launch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(launch);
        NativeActivityLoadTicket ticket;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is not null || _exited)
                return State;
            _launch = launch;
            Publish(new(NativePhase.Loading));
            if (launch.Route != NativeActivityCatalog.Cloze
                || !owner.IsActive(launch.UserId)
                || !await timer.StartAsync(launch, cancellationToken))
                return Refuse();
            ticket = BeginLoadCore(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
        return await CompleteLoadAsync(ticket);
    }

    /// <summary>Typing does not publish; the value is kept for Go and cleared when the sentence changes.</summary>
    public void SetTypedAnswer(string? value)
    {
        if (_answered is not null && !_mustRetype)
            return;
        _typed = value ?? string.Empty;
        // State carries the text without a publish, so a page redrawn from State keeps it.
        if (_state.Phase == NativePhase.Ready)
            _state = _state with { TypedAnswer = _typed };
    }

    /// <summary>Checks what is typed: the answer, or after a miss the right word typed again.</summary>
    public Task<NativeClozeState> SubmitAsync(CancellationToken cancellationToken = default) =>
        AnswerAsync(null, cancellationToken);

    /// <summary>Tapping a choice answers with it.</summary>
    public Task<NativeClozeState> ChooseAsync(
        string option, CancellationToken cancellationToken = default) =>
        AnswerAsync(option ?? string.Empty, cancellationToken);

    /// <summary>Typing or choosing: not persisted, and settled once the sentence is answered.</summary>
    public Task<NativeClozeState> ToggleModeAsync(CancellationToken cancellationToken = default) =>
        WithGameAsync(() =>
        {
            if (_answered is not null)
                return State;
            _mode = _mode == NativeClozeInputMode.Text
                ? NativeClozeInputMode.MultipleChoice : NativeClozeInputMode.Text;
            return PublishGame();
        }, cancellationToken);

    /// <summary>The next sentence, or the end of the round; only from an answered sentence.</summary>
    public Task<NativeClozeState> NextAsync(CancellationToken cancellationToken = default) =>
        WithGameAsync(() => _answered is null || _mustRetype ? State : NextCore(), cancellationToken);

    /// <summary>
    /// Plays the whole sentence, or stops it. Only once it is answered. Hearing it takes the time it takes:
    /// the sentence then stays until Next.
    /// </summary>
    public async Task<NativeClozeState> HearAsync(CancellationToken cancellationToken = default)
    {
        string text, language, user;
        long request;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanHear)
                return State;
            var playing = _sound != NativeClozeSound.None;
            StopSound();
            if (playing)
                return PublishGame();
            (text, language, user, request) = (_answered!.Sentence.Text, _sentences[_index].Language, _launch!.UserId, _soundRequest);
            _sound = NativeClozeSound.Loading;
            _feedbackStartedAt = null;
            _notice = null;
            PublishGame();
        }
        finally
        {
            _gate.Release();
        }
        NativeSpeechClip clip;
        try
        {
            speech.TryServerAgain();
            clip = await speech.GetAsync(user, text, language, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return await _exit.StateAsync(_gate, () => State);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cloze could not get a sentence's audio.");
            clip = new(NativeSpeechClipStatus.Failed);
        }
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            if (!proceed || request != _soundRequest || !CanHear)
                return State;
            if (!_hearsEnd)
            {
                player.Ended += OnPlayerEnded;
                _hearsEnd = true;
            }
            _sound = clip.Audio is { } audio && player.Load(audio) && player.Play(1) ? NativeClozeSound.Playing : NativeClozeSound.None;
            if (_sound == NativeClozeSound.None)
                _notice = NativeMessage.Warning(clip.Status == NativeSpeechClipStatus.Offline ? "DailyReview_AudioOffline" : "DailyReview_AudioFailed");
            return PublishGame();
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool CanHear => !_exited && _answered is not null && _state.Phase == NativePhase.Ready
        && _state.Destination == NativeDestination.Activity && _launch is not null && owner.IsActive(_launch.UserId);

    private void OnPlayerEnded() => _ = EndSoundAsync(_soundRequest);

    private async Task EndSoundAsync(long request)
    {
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            if (!proceed || request != _soundRequest || _sound == NativeClozeSound.None || !CanHear)
                return;
            _sound = NativeClozeSound.None;
            PublishGame();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void StopSound()
    {
        _soundRequest++;
        if (_sound != NativeClozeSound.None)
            player.Stop();
        _sound = NativeClozeSound.None;
    }

    /// <summary>Another round: eight new sentences load; the timer keeps running.</summary>
    public async Task<NativeClozeState> ContinuePracticeAsync(
        CancellationToken cancellationToken = default)
    {
        NativeActivityLoadTicket ticket;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is null || !owner.IsActive(_launch.UserId))
                return Refuse();
            if (_exited || _state.Phase != NativePhase.Summary
                || _state.Destination != NativeDestination.Activity)
                return State;
            ticket = BeginLoadCore(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
        return await CompleteLoadAsync(ticket);
    }

    /// <summary>
    /// Back / Done / Go Back: stop and save the timer, then return to the
    /// Dashboard. A sentence load in flight is cancelled first and never holds
    /// the gate, so Back works at once even while the AI is slow or hung.
    /// </summary>
    public async Task<NativeClozeState> ExitAsync(CancellationToken cancellationToken = default)
    {
        var exited = false;
        _exit.Begin();
        try
        {
            _load.Cancel();
            await _exit.AfterCancelAsync();
            await _gate.WaitAsync(cancellationToken);
            try
            {
                _load.Cancel();
                _generation++;
                StopSound();
                _exited = exited = true;
                string? errorKey = null;
                try
                {
                    if (await timer.StopAsync(cancellationToken) == NativeActivityStop.Failed)
                        errorKey = NativeText.SaveFailed;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Cloze could not save its activity minutes.");
                    errorKey = NativeText.SaveFailed;
                }
                return Publish(new(NativePhase.Ready, NativeDestination.TodaysPlan,
                    ErrorKey: errorKey,
                    HasPendingSync: _launch is not null && pendingWrites.IsPending(_launch.UserId)));
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            _exit.End(exited);
        }
    }

    private async Task<NativeClozeState> WithGameAsync(
        Func<NativeClozeState> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is null || !owner.IsActive(_launch.UserId))
                return Refuse();
            if (_exited || _state.Phase != NativePhase.Ready
                || _state.Destination != NativeDestination.Activity
                || _sentences.Count == 0)
                return State;
            return action();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Under the gate: clear the round, publish Loading and start a cancellable load.</summary>
    private NativeActivityLoadTicket BeginLoadCore(CancellationToken cancellationToken)
    {
        _generation++;
        _sentences = [];
        _results.Clear();
        _index = 0;
        _errorKey = null;
        Publish(new(NativePhase.Loading, InputMode: _mode, Generation: _generation));
        return _load.Begin(cancellationToken);
    }

    /// <summary>Outside the gate: generate the sentences, then apply them only while the load is current.</summary>
    private async Task<NativeClozeState> CompleteLoadAsync(NativeActivityLoadTicket ticket)
    {
        var launch = _launch!;
        IReadOnlyList<NativeClozeChallenge> loaded = [];
        var refused = false;
        Exception? failure = null;
        try
        {
            loaded = await sentences.GetSentencesAsync(launch, SentenceCount, ticket.Token);
        }
        catch (OperationCanceledException) when (ticket.Token.IsCancellationRequested)
        {
            // Exit, disposal or a newer load superseded this one.
            return await _exit.StateAsync(_gate, () => State);
        }
        catch (UnauthorizedAccessException)
        {
            refused = true;
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            if (!proceed || _exited || !_load.IsCurrent(ticket))
                return State;
            if (refused || !owner.IsActive(launch.UserId))
                return Refuse();
            if (failure is not null)
            {
                logger.LogError(failure, "Cloze could not generate sentences.");
                return Publish(new(NativePhase.Error, InputMode: _mode,
                    ErrorKey: NativeClozeText.GenerationFailed, Generation: _generation));
            }
            if (loaded.Count == 0)
                return Publish(new(NativePhase.Empty, InputMode: _mode,
                    ErrorKey: NativeClozeText.NoSentences, Generation: _generation));
            _sentences = loaded.ToList();
            JumpTo(0);
            return PublishGame();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NativeClozeState> AnswerAsync(
        string? chosen, CancellationToken cancellationToken)
    {
        int advance;
        TimeSpan delay;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is null || !owner.IsActive(_launch.UserId))
                return Refuse();
            if (_exited || _state.Phase != NativePhase.Ready || _sentences.Count == 0
                || _state.Destination != NativeDestination.Activity)
                return State;
            var choosing = _mode == NativeClozeInputMode.MultipleChoice;
            var answer = chosen ?? _typed;
            if (string.IsNullOrWhiteSpace(answer))
                return State;
            if (_answered is null)
            {
                if (choosing != chosen is not null || chosen is not null && !_options.Contains(chosen))
                    return State;
                await GradeCoreAsync(_sentences[_index], answer, cancellationToken);
                if (_exited || _state.Destination != NativeDestination.Activity
                    || _state.Phase == NativePhase.Blocked || _answered is not { IsRight: true })
                    return State;
            }
            else
            {
                if (!_mustRetype || chosen is not null)
                    return State;
                _wrongAgain = !ClozeRound.IsRight(answer, _answered.Sentence.Word, typed: true);
                _mustRetype = _wrongAgain;
                // A sentence that is being heard stays until Next.
                _feedbackStartedAt = _wrongAgain || _sound != NativeClozeSound.None ? null : DateTimeOffset.UtcNow;
                PublishGame();
                if (_wrongAgain)
                    return State;
            }
            (advance, delay) = (_generation, AdvanceDelay);
        }
        finally
        {
            _gate.Release();
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _lifetime.Token);
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, linked.Token);
        }
        catch (OperationCanceledException)
        {
            // Disposal or a cancelled caller abandons only the auto-advance; the
            // answered sentence keeps its Next, so nothing stays locked.
            return await _exit.StateAsync(_gate, () => State);
        }
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            // Next, another round, leaving, or listening to the sentence during the delay supersedes the advance.
            if (!proceed || _exited || advance != _generation || _feedbackStartedAt is null || _state.Phase != NativePhase.Ready
                || _state.Destination != NativeDestination.Activity)
                return State;
            if (_launch is null || !owner.IsActive(_launch.UserId))
                return Refuse();
            return NextCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task GradeCoreAsync(
        NativeClozeChallenge current, string answer, CancellationToken cancellationToken)
    {
        var userId = _launch!.UserId;
        var typed = _mode == NativeClozeInputMode.Text;
        var correct = ClozeRound.IsRight(answer, current.Answer, typed);
        _answered = new(current.Sentence!, correct, answer.Trim(), typed);
        _results.Add(_answered);
        _mustRetype = typed && !correct;
        _wrongAgain = false;
        if (_mustRetype)
            _typed = string.Empty;
        _feedbackStartedAt = correct ? DateTimeOffset.UtcNow : null;
        _notice = null;
        _errorKey = null;
        PublishGame();

        try
        {
            var saved = await activities.SaveAsync(NativeUserActivity.Create(
                userId, Activity.Clozure, answer, correct ? 100 : 0));
            if (saved < 0)
                _errorKey = NativeText.SaveFailed;
            else
                pendingWrites.MarkPending(userId);

            if (current.Word is { } word && owner.IsActive(userId))
            {
                using var scope = scopes.CreateScope();
                var progress = scope.ServiceProvider.GetRequiredService<IVocabularyProgressService>();
                var updated = await progress.RecordAttemptAsync(new VocabularyAttempt
                {
                    VocabularyWordId = word.Id,
                    UserId = userId,
                    Activity = AttemptActivity,
                    InputMode = _mode,
                    WasCorrect = correct,
                    DifficultyWeight = DifficultyWeight,
                    ContextType = "Sentence",
                    UserInput = answer,
                    ExpectedAnswer = current.Answer
                });
                scope.ServiceProvider.GetService<ProgressCacheService>()?.InvalidateVocabSummary();
                pendingWrites.MarkPending(userId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Cloze could not record an answer.");
            _errorKey = NativeText.SaveFailed;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!owner.IsActive(userId))
        {
            Refuse();
            return;
        }
        PublishGame();
    }

    private NativeClozeState NextCore()
    {
        StopSound();
        if (_index >= _sentences.Count - 1)
        {
            _generation++;
            return Publish(new(NativePhase.Summary, InputMode: _mode,
                Index: _index, Total: _sentences.Count,
                ErrorKey: _errorKey,
                HasPendingSync: _launch is not null && pendingWrites.IsPending(_launch.UserId),
                Generation: _generation)
            {
                Results = [.. _results], Language = _sentences[_index].Language
            });
        }
        JumpTo(_index + 1);
        return PublishGame();
    }

    /// <summary>Reshuffles the choices and clears the answer and what was said of it.</summary>
    private void JumpTo(int index)
    {
        _index = index;
        _generation++;
        _options = _sentences[index].Options
            .Select(option => option.Trim())
            .Where(option => option.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(_ => Random.Shared.Next())
            .ToImmutableArray();
        _typed = string.Empty;
        _answered = null;
        _mustRetype = false;
        _wrongAgain = false;
        _feedbackStartedAt = null;
        _notice = null;
        _errorKey = null;
    }

    private NativeClozeState GameState()
    {
        var current = _sentences[_index];
        var sentence = current.Sentence!;
        return new(
            NativePhase.Ready,
            DisplaySentence: _answered is null ? sentence.Blanked : sentence.Text,
            Translation: sentence.Translation,
            Index: _index, Total: _sentences.Count, InputMode: _mode,
            Options: _options, TypedAnswer: _typed,
            Notice: _notice, ErrorKey: _errorKey,
            HasPendingSync: _launch is not null && pendingWrites.IsPending(_launch.UserId),
            Generation: _generation)
        {
            Answered = _answered,
            Around = sentence.Around,
            MustRetype = _mustRetype,
            IsWrongAgain = _wrongAgain,
            FeedbackStartedAt = _feedbackStartedAt,
            AutoAdvanceDurationMs = (int)AdvanceDelay.TotalMilliseconds,
            Sound = _sound,
            Marks = ClozeRound.Marks(_results, _index, _sentences.Count),
            Results = [.. _results],
            Language = current.Language
        };
    }

    private NativeClozeState PublishGame() => Publish(GameState());

    private NativeClozeState Refuse()
    {
        _generation++;
        return Publish(new(NativePhase.Blocked, InputMode: _mode,
            ErrorKey: NativeClozeText.Unavailable, Generation: _generation));
    }

    private NativeClozeState Publish(NativeClozeState state)
    {
        _state = state;
        StateChanged?.Invoke(State);
        return State;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _exit.Complete();
        _lifetime.Cancel();
        if (_hearsEnd)
            player.Ended -= OnPlayerEnded;
        player.Dispose();
        _load.Dispose();
        timer.Dispose();
    }
}
