using System.Buffers.Binary;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native;

/// <summary>
/// Daily Review, its quick pass, and Conjugation (docs/daily-review-plan.md). The rules and the saving
/// are <see cref="DailyReviewRunner"/>'s; this adds the lock, the timer, audio, recording and leaving.
/// Grading, a phrase and audio run off the gate, so Back always works. Nothing here writes a score.
/// </summary>
public sealed class NativeDailyReviewPresenter(
    NativeActivityOwner owner,
    NativeActivityTimer timer,
    IDailyReviewStore store,
    IDailyReviewLanguageHelp help,
    IPlanDateContext date,
    INativeShadowingSpeech speech,
    INativeShadowingPlayer player,
    INativeVoiceAudio microphone,
    NativePendingWrites pendingWrites,
    ILogger<NativeDailyReviewPresenter> logger) : IDisposable
{
    /// <summary>What <see cref="INativeVoiceAudio"/> records: 16-bit mono PCM.</summary>
    public const int RecordingRate = 24000;
    private const int LongestRecordingBytes = RecordingRate * 2 * 30;

    /// <summary>
    /// The head's own lookup of texts: the start and finish screens are made with it. A head that sets
    /// none has neither, and nothing is asked of AI for it.
    /// </summary>
    public DailyReviewText? Text { get; set; }

    /// <summary>The finish screen is there at once; its lines about today are waited for this long.</summary>
    internal TimeSpan NoteLimit { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>After this the learner is not kept waiting: the sentence goes ungraded, or the form alone is said.</summary>
    internal TimeSpan HelpLimit { get; set; } = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly NativeActivityExit _exit = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Stopwatch _onStep = new();
    private readonly HashSet<string> _phrasesTried = new(StringComparer.Ordinal);
    private readonly object _recordingLock = new();
    /// <summary>Typing changes the state without the gate, so it and a publish take turns here.</summary>
    private readonly object _stateLock = new();
    private DailyReviewRunner? _runner;
    private NativeActivityLaunch? _launch;
    private NativeDailyReviewState _state = new(NativePhase.Idle);
    private DailyReviewMode _mode;
    private MemoryStream? _capture;
    private byte[]? _recording;
    private string? _phraseWriting;
    private int? _translating;
    private Exception? _againFailure;
    private string? _shownStep;
    private NativeMessage? _notice;
    private NativeDailyReviewSound _sound;
    private long _soundRequest;
    private bool _recordingOn;
    private bool _grading;
    private bool _notInThere;
    private bool _disposed;
    private bool _resuming;
    private long _mineAfter = -1;
    private DailyReviewSession? _finished;
    private DailyReviewFinish? _finish;
    private string? _note;

    public NativeDailyReviewState State =>
        _launch is not null && !owner.IsActive(_launch.UserId) && _state.Destination == NativeDestination.Activity
            ? new(NativePhase.Blocked, Mode: _mode, ErrorKey: Unavailable) : _state;

    public event Action<NativeDailyReviewState>? StateChanged;

    private const string Unavailable = "DailyReview_Unavailable";

    public async Task<NativeDailyReviewState> OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(launch);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is not null || _exit.HasBegun)
                return State;
            _launch = launch;
            _mode = launch.Route == NativeActivityCatalog.Conjugation ? DailyReviewMode.Conjugation
                : launch.QuickPass ? DailyReviewMode.QuickPass : DailyReviewMode.Session;
            Publish(new(NativePhase.Loading, Mode: _mode));
            if (launch.Route is not (NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation)
                || !owner.IsActive(launch.UserId) || !await timer.StartAsync(launch, cancellationToken))
                return Publish(new(NativePhase.Blocked, Mode: _mode, ErrorKey: Unavailable));
            player.Ended += OnPlayerEnded;
            _runner = new(store, help, date, launch.UserId, _mode);
            return await LoadAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the day again after it could not be read.</summary>
    public Task<NativeDailyReviewState> RetryAsync(CancellationToken cancellationToken = default) => RunAsync(async runner =>
    {
        if (_state.Phase == NativePhase.Error)
            await LoadAsync(cancellationToken);
        else
            await runner.RetryAsync(cancellationToken);
    }, cancellationToken);

    /// <summary>Works on another candidate instead of the planned pick, until its first question is answered.</summary>
    public Task<NativeDailyReviewState> SwapAsync(string wordId, CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Swap(wordId), cancellationToken);

    public Task<NativeDailyReviewState> BeginAsync(CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Begin(), cancellationToken);

    /// <summary>Goes on with a session begun before, from its own start screen.</summary>
    public Task<NativeDailyReviewState> ContinueAsync(CancellationToken cancellationToken = default) => RunAsync(_ =>
    {
        _resuming = false;
        _onStep.Restart();
        return Task.CompletedTask;
    }, cancellationToken);

    /// <summary>What is typed so far. Not published, so a redraw never interrupts composing Korean.</summary>
    public void SetDraft(string? text)
    {
        if (_grading || _runner?.Session is not { } session)
            return;
        session.SetDraft(text);
        lock (_stateLock)
        {
            _notInThere = false;
            _state = _state with { Review = session.State, NotInThere = false };
        }
    }

    public Task<NativeDailyReviewState> ChooseAsync(int option, CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Choose(option, Elapsed, _runner!.UtcNow), cancellationToken);

    public Task<NativeDailyReviewState> ToggleAsync(int option, CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Toggle(option), cancellationToken);

    public Task<NativeDailyReviewState> DontKnowAsync(CancellationToken cancellationToken = default) => _grading
        ? Task.FromResult(State) : ApplyAsync(session => session.DontKnow(Elapsed, _runner!.UtcNow), cancellationToken);

    public Task<NativeDailyReviewState> OverrideAsync(CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Override(), cancellationToken);

    /// <summary>Works on one more word now, from the offer.</summary>
    public Task<NativeDailyReviewState> AddAsync(string wordId, CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Add(wordId), cancellationToken);

    /// <summary>Check: a typed word or form, the chosen form tiles, or a sentence.</summary>
    public async Task<NativeDailyReviewState> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (_state.Step is not { Kind: DailyReviewStepKind.Sentence })
            return await ApplyAsync(session => session.Current?.Kind == DailyReviewStepKind.SpotForms
                ? session.CheckForms(Elapsed, _runner!.UtcNow) : session.Type(session.Answer.Draft, Elapsed, _runner!.UtcNow), cancellationToken);

        DailyReviewStep step;
        DailyReviewRunner runner;
        string sentence;
        int elapsed;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _grading || _runner is not { Session.Current: { Kind: DailyReviewStepKind.Sentence } current } active
                || active.Session.Answer is not { Verdict: DailyReviewVerdict.None } answer || string.IsNullOrWhiteSpace(answer.Draft))
                return State;
            (step, runner, sentence, elapsed) = (current, active, answer.Draft.Trim(), Elapsed);
            _notInThere = runner.SendsBack(step, sentence);
            if (_notInThere)
                return PublishReview();
            _grading = true;
            PublishReview();
        }
        finally
        {
            _gate.Release();
        }

        DailyReviewSentenceGrade? grade = null;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token))
        {
            limit.CancelAfter(HelpLimit);
            try
            {
                // WaitAsync: a grader that ignores its token still cannot keep the learner here.
                grade = await runner.GradeAsync(step, sentence, limit.Token).WaitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                if (!_lifetime.IsCancellationRequested)
                    grade = DailyReviewSentenceGrade.Unavailable;
            }
        }
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            _grading = false;
            if (!proceed || grade is null || !Owned)
                return State;
            _notInThere = runner.SendsBack(grade, sentence);
            if (_notInThere)
                return PublishReview();
            if (grade.UsedRight is null)
                logger.LogWarning(runner.GradeFailure, "A Daily Review sentence could not be graded.");
            await runner.ApplyGradeAsync(step.Id, sentence, grade, elapsed, _lifetime.Token);
            Saved();
            return PublishReview();
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<NativeDailyReviewState> NextAsync(CancellationToken cancellationToken = default) =>
        RunAsync(async runner => { if (!_grading && await runner.NextAsync(cancellationToken)) Saved(); }, cancellationToken);

    /// <summary>"Later" on "You again".</summary>
    public Task<NativeDailyReviewState> LaterAsync(CancellationToken cancellationToken = default) =>
        RunAsync(async runner => { if (await runner.LaterAsync(cancellationToken)) Saved(); }, cancellationToken);

    /// <summary>"Use it in a sentence": the places give way to the field, and the writing is timed from here.</summary>
    public Task<NativeDailyReviewState> UseInSentenceAsync(CancellationToken cancellationToken = default) => ApplyAsync(session =>
    {
        if (!session.UseInSentence())
            return false;
        StopSound();
        _onStep.Restart();
        return true;
    }, cancellationToken);

    /// <summary>What a place's sentence means, when it is asked for. One at a time; the rest of the screen stays usable.</summary>
    public async Task<NativeDailyReviewState> TranslatePlaceAsync(int place, CancellationToken cancellationToken = default)
    {
        DailyReviewStep step;
        DailyReviewRunner runner;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _translating is not null || _runner is not { Session: { ShowsPlaces: true, Current: { } current } } active
                || place < 0 || place >= current.Places.Length || current.Places[place].Meaning is not null)
                return State;
            (step, runner, _translating, _notice) = (current, active, place, null);
            PublishReview();
        }
        finally
        {
            _gate.Release();
        }
        string? meaning = null;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token))
        {
            limit.CancelAfter(HelpLimit);
            try
            {
                meaning = await runner.TranslatePlaceAsync(step, place, limit.Token).WaitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                // Left, or it took too long.
            }
        }
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            _translating = null;
            if (!proceed || !CanAct)
                return State;
            if (meaning is null && runner.Session?.Current?.Id == step.Id)
            {
                logger.LogWarning(runner.GradeFailure, "A sentence of \"You again\" could not be translated.");
                _notice = NativeMessage.Error("DailyReview_TranslateFailed");
            }
            else if (await runner.ApplyAsync(session => session.SetPlaceMeaning(step.Id, place, meaning), _lifetime.Token))
                Saved();
            return PublishReview();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Another Conjugation round after one is finished.</summary>
    public Task<NativeDailyReviewState> MoreAsync(CancellationToken cancellationToken = default) =>
        RunAsync(runner => { runner.NextRound(); return Task.CompletedTask; }, cancellationToken);

    /// <summary>Plays what is on screen in the language being learned, exactly as it is shown, or stops it.</summary>
    public Task<NativeDailyReviewState> HearAsync(CancellationToken cancellationToken = default) => HearAsync(thenMine: false, cancellationToken);

    private async Task<NativeDailyReviewState> HearAsync(bool thenMine, CancellationToken cancellationToken)
    {
        string text;
        string language;
        string user;
        long request;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _state.Audible is not { } audible || _recordingOn)
                return State;
            var playing = _sound is NativeDailyReviewSound.Example or NativeDailyReviewSound.Loading;
            StopSound();
            if (playing)
                return PublishReview();
            (text, language, user, request) = (audible, _state.Language, _launch!.UserId, _soundRequest);
            // A stop or another sound changes the request, so mine then does not follow.
            _mineAfter = thenMine ? request : -1;
            _sound = NativeDailyReviewSound.Loading;
            _notice = null;
            PublishReview();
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
            logger.LogError(ex, "Daily Review could not get its audio.");
            clip = new(NativeSpeechClipStatus.Failed);
        }
        return await PlayAsync(request, clip.Audio, NativeDailyReviewSound.Example,
            clip.Status == NativeSpeechClipStatus.Offline ? "DailyReview_AudioOffline" : "DailyReview_AudioFailed");
    }

    public async Task<NativeDailyReviewState> PlayMineAsync(CancellationToken cancellationToken = default)
    {
        byte[] audio;
        long request;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _recording is not { } mine || _recordingOn)
                return State;
            var playing = _sound == NativeDailyReviewSound.Mine;
            StopSound();
            if (playing)
                return PublishReview();
            (audio, request) = (mine, _soundRequest);
        }
        finally
        {
            _gate.Release();
        }
        return await PlayAsync(request, audio, NativeDailyReviewSound.Mine, "DailyReview_AudioFailed");
    }

    /// <summary>The example and then the learner's own recording, or stops them.</summary>
    public async Task<NativeDailyReviewState> PlayBothAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _recording is null || _recordingOn)
                return State;
            if (_sound != NativeDailyReviewSound.None)
            {
                StopSound();
                return PublishReview();
            }
        }
        finally
        {
            _gate.Release();
        }
        await HearAsync(thenMine: true, cancellationToken);
        // Without the example (offline) the learner still hears their own.
        return _mineAfter == _soundRequest && _sound == NativeDailyReviewSound.None ? await PlayMineAsync(cancellationToken) : State;
    }

    /// <summary>Starts recording, or stops it and keeps what was said, in memory only, until the next step.</summary>
    public async Task<NativeDailyReviewState> RecordAsync(CancellationToken cancellationToken = default)
    {
        string step;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _state.Step is not { Kind: DailyReviewStepKind.Say } say)
                return State;
            if (_recordingOn)
            {
                StopRecording(keep: true);
                return PublishReview();
            }
            StopSound();
            _notice = null;
            step = say.Id;
            PublishReview();
        }
        finally
        {
            _gate.Release();
        }
        var allowed = false;
        try
        {
            // The question the system asks can wait on the learner for as long as they like.
            allowed = await microphone.RequestMicrophoneAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return await _exit.StateAsync(_gate, () => State);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Daily Review could not ask for the microphone.");
        }
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            if (!proceed || !CanAct || _recordingOn || _state.Step?.Id != step)
                return State;
            if (!allowed)
            {
                _notice = NativeMessage.Warning("DailyReview_MicDenied");
                return PublishReview();
            }
            // The example may have been started while the system was asking.
            StopSound();
            var capture = new MemoryStream();
            lock (_recordingLock)
                _capture = capture;
            try
            {
                await microphone.StartAsync(bytes => Captured(capture, bytes), _ => { }, () => { });
                _recordingOn = true;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Daily Review could not record.");
                StopRecording(keep: false);
                microphone.Stop();
                _notice = NativeMessage.Warning("DailyReview_RecordFailed");
            }
            return PublishReview();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Stops sound and recording when the app leaves the screen; nothing answered is touched.</summary>
    public Task<NativeDailyReviewState> SuspendAsync(CancellationToken cancellationToken = default) => RunAsync(async runner =>
    {
        StopSound();
        if (_recordingOn)
            StopRecording(keep: true);
        await KeepDraftAsync(runner, cancellationToken);
    }, cancellationToken);

    public async Task<NativeDailyReviewState> ExitAsync(CancellationToken cancellationToken = default)
    {
        var exited = false;
        _exit.Begin();
        try
        {
            _lifetime.Cancel();
            await _exit.AfterCancelAsync();
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (_state.Destination != NativeDestination.Activity)
                {
                    exited = true;
                    return State;
                }
                StopSound();
                StopRecording(keep: false);
                string? error = null;
                try
                {
                    if (Owned && _runner is { } runner)
                    {
                        await KeepDraftAsync(runner, cancellationToken);
                        if (runner.HasUnsaved)
                        {
                            logger.LogError(runner.SaveFailure, "Daily Review was left with an answer that could not be saved.");
                            error = NativeText.SaveFailed;
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Daily Review could not keep its place.");
                    error = NativeText.SaveFailed;
                }
                try
                {
                    if (await timer.StopAsync(cancellationToken) == NativeActivityStop.Failed)
                        error = NativeText.SaveFailed;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Daily Review could not save its minutes.");
                    error = NativeText.SaveFailed;
                }
                exited = true;
                return Publish(new(NativePhase.Ready, NativeDestination.TodaysPlan, _mode, ErrorKey: error));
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

    private int Elapsed => (int)Math.Min(int.MaxValue, _onStep.ElapsedMilliseconds);
    private bool Owned => _launch is not null && owner.IsActive(_launch.UserId);
    private bool CanAct => !_exit.HasBegun && !_disposed && _state.Phase is NativePhase.Ready or NativePhase.Error && Owned;

    private Task<NativeDailyReviewState> ApplyAsync(Func<DailyReviewSession, bool> change, CancellationToken cancellationToken) =>
        RunAsync(async runner => { if (await runner.ApplyAsync(change, cancellationToken)) Saved(); }, cancellationToken);

    private async Task<NativeDailyReviewState> RunAsync(Func<DailyReviewRunner, Task> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanAct || _runner is not { } runner)
                return State;
            _notice = null;
            await action(runner);
            return _state.Phase == NativePhase.Error ? State : PublishReview();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NativeDailyReviewState> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!await _runner!.LoadAsync(cancellationToken) || !Owned)
                return Publish(new(NativePhase.Blocked, Mode: _mode, ErrorKey: Unavailable));
            Saved();
            _resuming = _mode == DailyReviewMode.Session && _runner.Session is { State: { Started: true, Finished: false } begun }
                && (begun.Index > 0 || begun.Answer != new DailyReviewAnswerState());
            return PublishReview();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Daily Review could not read its day.");
            return Publish(new(NativePhase.Error, Mode: _mode, ErrorKey: "DailyReview_LoadFailed"));
        }
    }

    private async Task KeepDraftAsync(DailyReviewRunner runner, CancellationToken cancellationToken)
    {
        await runner.KeepAsync(cancellationToken);
        Saved();
    }

    private void Saved()
    {
        if (_mode != DailyReviewMode.Conjugation && _runner is { HasUnsaved: false } && _launch is { } launch)
            pendingWrites.MarkPending(launch.UserId);
    }

    private NativeDailyReviewState PublishReview()
    {
        var day = _runner?.Day;
        var session = _runner?.Session;
        if (day is null || session is null || session.State is { Started: false } && !day.Material.HasWork
            || session.State is { IsQuickPass: true, Steps.IsEmpty: true })
            return Publish(new(NativePhase.Empty, Mode: _mode, Language: day?.Material.Language ?? string.Empty));
        var step = session.Current;
        if (step?.Id != _shownStep)
        {
            _shownStep = step?.Id;
            _onStep.Restart();
            _notInThere = false;
            StopSound();
            StopRecording(keep: false);
        }
        WritePhraseAhead(session);
        MakeFinish(session);
        if (_runner!.AgainFailure is { } failure && !ReferenceEquals(failure, _againFailure))
            logger.LogWarning(_againFailure = failure, "\"You again\" could not look through the learner's texts.");
        var phraseLoading = step is not null && step.Id == _phraseWriting;
        return Publish(new(NativePhase.Ready, Mode: _mode, Review: session.State, Step: step, Progress: session.Progress,
            Language: day.Material.Language, Minutes: day.EstimatedMinutes,
            PickMisses: session.State.Candidates.FirstOrDefault(word => word.WordId == session.State.PickWordId)?.Misses ?? 0,
            CanAdd: session.CanAdd, CanGoOn: session.CanGoOn && !_grading, CanOverride: session.CanOverride, IsGrading: _grading,
            NotInThere: _notInThere && session.Answer.Verdict == DailyReviewVerdict.None, PhraseLoading: phraseLoading,
            Audible: phraseLoading ? null : AudibleText(step, session.Answer), Sound: _sound, IsRecording: _recordingOn,
            HasRecording: _recording is not null, SaveFailed: _runner!.HasUnsaved, Notice: _notice,
            Start: Text is { } words && (_resuming || !session.State.Started) ? words.Start(session, day.EstimatedMinutes, LanguageName(day.Material.Language), _resuming) : null,
            IsResuming: _resuming, CanSwap: session.CanSwap && !_resuming, Finish: _finish, Note: _note,
            ShowsPlaces: session.ShowsPlaces, TranslatingPlace: _translating));
    }

    /// <summary>What may be heard: the prompt in the language being learned, or the word once it is answered.</summary>
    private static string? AudibleText(DailyReviewStep? step, DailyReviewAnswerState answer) => step switch
    {
        null or { Kind: DailyReviewStepKind.Offer } => null,
        { PromptIsTarget: true } => step.Prompt,
        _ when answer.Verdict == DailyReviewVerdict.None => null,
        { Kind: DailyReviewStepKind.TypeForm } => step.Answers[0],
        _ => step.Word,
    };

    /// <summary>
    /// A word with no saved example gets a phrase written around the form the rules made. It is
    /// asked for as soon as the session holds the step, so it is usually there when the learner is.
    /// </summary>
    private void WritePhraseAhead(DailyReviewSession session)
    {
        if (_phraseWriting is not null || _exit.HasBegun)
            return;
        var step = session.State.Steps.Skip(session.State.Index).FirstOrDefault(step =>
            step is { Kind: DailyReviewStepKind.Say, Answers.IsEmpty: false } && !_phrasesTried.Contains(step.Id));
        if (step is null || session.State.Finished)
            return;
        _phraseWriting = step.Id;
        _phrasesTried.Add(step.Id);
        _ = WritePhraseAsync(_runner!, step);
    }

    /// <summary>How the learner's language is named on screen; the head's text knows it.</summary>
    public Func<string, string> LanguageName { get; set; } = language => language;

    // Once for each finished session (Conjugation has one a round): its words at once, its note when there is one.
    private void MakeFinish(DailyReviewSession session)
    {
        if (!session.State.Finished)
        {
            (_finished, _finish, _note) = (null, null, null);
            return;
        }
        if (ReferenceEquals(_finished, session) || _exit.HasBegun || Text is not { } text)
            return;
        (_finished, _finish, _note) = (session, null, null);
        _ = FinishAsync(_runner!, session, text);
    }

    private async Task FinishAsync(DailyReviewRunner runner, DailyReviewSession session, DailyReviewText text)
    {
        DailyReviewFinish? finish = null;
        try
        {
            finish = await Task.Run(() => runner.FinishAsync(text, _lifetime.Token), _lifetime.Token);
            await ShowAsync(() => _finish = finish);
            if (finish is null)
                return;
            var note = finish.Feedback;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                limit.CancelAfter(NoteLimit);
                note = await Task.Run(() => runner.WriteNoteAsync(finish, text, limit.Token), limit.Token).WaitAsync(limit.Token);
                if (note == finish.Feedback)
                    logger.LogInformation(runner.GradeFailure, "Daily Review's finish has the rules' own words only.");
            }
            catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
            {
                // It took too long: the rules' own words stand.
            }
            await ShowAsync(() => _note = note ?? string.Empty);
            // Kept under the gate, where nothing else is saving.
            await ShowAfterAsync(async () => { if (await runner.KeepNoteAsync(finish, note, _lifetime.Token)) Saved(); });
        }
        catch (OperationCanceledException)
        {
            // Left.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Daily Review could not make its finish screen.");
            await ShowAsync(() => _note ??= finish?.Feedback ?? string.Empty);
        }

        Task ShowAsync(Action change) => ShowAfterAsync(() => { change(); return Task.CompletedTask; });

        async Task ShowAfterAsync(Func<Task> change)
        {
            var proceed = await _exit.EnterAsync(_gate);
            try
            {
                if (!proceed || !CanAct || !ReferenceEquals(_finished, session))
                    return;
                await change();
                PublishReview();
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private async Task WritePhraseAsync(DailyReviewRunner runner, DailyReviewStep step)
    {
        (string Phrase, string? Meaning)? written = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            limit.CancelAfter(HelpLimit);
            written = await Task.Run(() => runner.WritePhraseAsync(step, limit.Token), limit.Token).WaitAsync(limit.Token);
            if (written is null)
                logger.LogInformation(runner.GradeFailure, "Daily Review says the form alone: no usable phrase was written.");
        }
        catch (OperationCanceledException)
        {
            // Left, or it took too long: the form alone stands.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Daily Review could not have a phrase written.");
        }
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            _phraseWriting = null;
            if (!proceed || !CanAct)
                return;
            if (written is { } phrase && await runner.ApplyAsync(session => session.SetPhrase(step.Id, phrase.Phrase, phrase.Meaning), CancellationToken.None))
                Saved();
            PublishReview();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Daily Review could not keep a phrase.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NativeDailyReviewState> PlayAsync(long request, byte[]? audio, NativeDailyReviewSound sound, string failedKey)
    {
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            // Another sound, a recording or the next step came first.
            if (!proceed || request != _soundRequest || !CanAct)
                return State;
            _sound = NativeDailyReviewSound.None;
            if (audio is not null && player.Load(audio) && player.Play(1))
                _sound = sound;
            else
                _notice = NativeMessage.Warning(failedKey);
            return PublishReview();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void OnPlayerEnded() => _ = EndSoundAsync(_soundRequest);

    private async Task EndSoundAsync(long request)
    {
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            if (!proceed || request != _soundRequest || _sound == NativeDailyReviewSound.None || !CanAct)
                return;
            _sound = NativeDailyReviewSound.None;
            PublishReview();
        }
        finally
        {
            _gate.Release();
        }
        if (request == _mineAfter)
        {
            _mineAfter = -1;
            await PlayMineAsync();
        }
    }

    private void StopSound()
    {
        _soundRequest++;
        if (_sound != NativeDailyReviewSound.None)
            player.Stop();
        _sound = NativeDailyReviewSound.None;
    }

    private void Captured(MemoryStream capture, byte[] bytes)
    {
        lock (_recordingLock)
        {
            if (!ReferenceEquals(_capture, capture))
                return;
            capture.Write(bytes);
            if (capture.Length < LongestRecordingBytes)
                return;
        }
        // The microphone's own thread must not wait on the gate.
        _ = Task.Run(async () =>
        {
            var proceed = await _exit.EnterAsync(_gate);
            try
            {
                if (!proceed || !_recordingOn || !ReferenceEquals(_capture, capture))
                    return;
                StopRecording(keep: true);
                PublishReview();
            }
            finally
            {
                _gate.Release();
            }
        });
    }

    private void StopRecording(bool keep)
    {
        if (_recordingOn)
            microphone.Stop();
        _recordingOn = false;
        lock (_recordingLock)
        {
            if (!keep)
                _recording = null;
            else if (_capture is { Length: > 0 } capture)
                _recording = Wav(capture.ToArray());
            _capture = null;
        }
    }

    /// <summary>The recording as a file a player can load.</summary>
    internal static byte[] Wav(byte[] pcm)
    {
        var file = new byte[44 + pcm.Length];
        var span = file.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + pcm.Length);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], RecordingRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], RecordingRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], pcm.Length);
        pcm.CopyTo(file, 44);
        return file;
    }

    private NativeDailyReviewState Publish(NativeDailyReviewState state)
    {
        lock (_stateLock)
            _state = state.Review is null ? state : state with { Review = _runner?.Session?.State ?? state.Review };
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
        player.Ended -= OnPlayerEnded;
        StopRecording(keep: false);
        player.Dispose();
        timer.Dispose();
    }
}
