using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>
/// Shadowing (source UI/Pages/Shadowing.razor, activities.md 8); also serves
/// Today's Plan type Listening. Listen-and-repeat: the target sentence is
/// always shown, the native translation only on request (hidden again on
/// every sentence change), and target-language audio is prepared for each
/// sentence and played at the chosen speed (Slow 0.6 / Normal 1.0). Changing
/// speed keeps the clip, the position, the section and the play state
/// (the source restarted from 0:00). Next/Previous prepare
/// without autoplay and clear the section; Loop and its pause carry over.
/// Section (A to B) and Loop follow <see cref="ShadowingSectionRules"/>
/// (docs/shadowing-section-loop.md). No vocabulary progress or UserActivity is
/// written; only plan minutes through the shared timer. Unlike the source,
/// every read, AI call and audio request is bound to the launch owner and
/// refused when that owner changes.
/// </summary>
public sealed class NativeShadowingPresenter(
    NativeActivityOwner owner,
    NativeActivityTimer timer,
    NativeShadowingContent content,
    INativeShadowingSpeech speech,
    INativeShadowingPlayer player,
    NativePendingWrites pendingWrites,
    ILogger<NativeShadowingPresenter> logger,
    INativeClipWaveform? waveform = null) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private NativeActivityLaunch? _launch;
    private NativeShadowingState _state = new(NativePhase.Idle);
    private ImmutableArray<NativeShadowingSentence> _sentences = [];
    private string _language = "Korean";
    private int _index;
    private bool _showTranslation;
    private float _speed = NativeShadowingSpeed.Normal;
    private bool _buffering;
    private bool _playing;
    private double _position;
    // The learner chose the position of a clip that is not playing (a seek): Play goes on from it.
    private bool _sought;
    private NativeShadowingAudioIssue _issue;
    private long _audioVersion;
    private CancellationTokenSource? _audioLoad;
    private Task? _audioTask;
    private readonly NativeActivityLoad _load = new();
    private readonly NativeActivityExit _exit = new();
    private CancellationTokenSource? _ticker;
    private bool _sectionOn;
    private double _sectionStart;
    private double _sectionEnd = 1;
    private bool _loopOn;
    private double _loopPause = ShadowingSectionRules.DefaultPauseSeconds;
    // Set while a Loop pass has ended and the next one waits for the pause; one at a time.
    private CancellationTokenSource? _repeat;
    private ImmutableArray<float> _bars;
    // The sentence's words with their times (empty without timings), and the first word of a
    // two-tap section while one is being picked.
    private ImmutableArray<ShadowingWord> _words;
    private int? _wordAnchor;
    // Counts playback passes: an end event raised by an earlier pass is ignored (two can arrive
    // for one pass, Ended and RangeEnded, and a repeat may already have started the next).
    private long _pass;
    private Task? _barsTask;
    private bool _subscribed;
    private bool _exited;
    private bool _disposed;

    /// <summary>The Back/Exit fence (tests force continuation ordering through it).</summary>
    internal NativeActivityExit ExitFence => _exit;

    /// <summary>Source playback timer interval.</summary>
    public TimeSpan TickInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    public NativeShadowingState State =>
        _launch is not null && !owner.IsActive(_launch.UserId)
            && _state.Destination != NativeDestination.TodaysPlan
            ? new(NativePhase.Blocked, ErrorKey: NativeShadowingText.Unavailable)
            : _state;

    public event Action<NativeShadowingState>? StateChanged;

    public async Task<NativeShadowingState> OpenAsync(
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
            if (launch.Route != NativeActivityCatalog.Shadowing
                || !owner.IsActive(launch.UserId)
                || !await timer.StartAsync(launch, cancellationToken))
                return Refuse();
            if (!_subscribed)
            {
                player.Ended += OnPlayerEnded;
                player.RangeEnded += OnPlayerEnded;
                _subscribed = true;
            }
            ticket = _load.Begin(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }

        // The AI sentence load runs off the gate so Back can stop and save at once.
        NativeShadowingContentResult? result = null;
        Exception? failure = null;
        try
        {
            result = await content.LoadAsync(launch.UserId,
                launch.ResourceIds.IsDefaultOrEmpty ? null : launch.ResourceIds[0],
                ticket.Token);
        }
        catch (OperationCanceledException) when (ticket.Token.IsCancellationRequested)
        {
            return await _exit.StateAsync(_gate, () => State);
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
            if (failure is not null || result is null)
            {
                logger.LogError(failure, "Shadowing could not load its sentences.");
                return Publish(new(NativePhase.Error, ErrorKey: NativeShadowingText.LoadFailed));
            }
            switch (result.Status)
            {
                case NativeShadowingContentStatus.Refused:
                    return Refuse();
                case NativeShadowingContentStatus.Empty:
                    return Publish(new(NativePhase.Empty, ErrorKey: NativeShadowingText.NoSentences));
                case NativeShadowingContentStatus.Failed:
                    return Publish(new(NativePhase.Error, ErrorKey: NativeShadowingText.LoadFailed));
            }
            if (!owner.IsActive(launch.UserId))
                return Refuse();
            _sentences = result.Sentences;
            _language = result.TargetLanguage;
            _index = 0;
            ResetSentenceCore();
            PublishReady();
            // Source: the first sentence's audio is prepared right after loading,
            // without autoplay; navigation and Back stay available meanwhile.
            return StartAudioCore(autoplay: false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The current audio preparation (completed when none is running); tests await it.</summary>
    public Task AudioTask => _audioTask ?? Task.CompletedTask;

    /// <summary>The current clip's bar measurement (completed when none is running); tests await it.</summary>
    public Task WaveformTask => _barsTask ?? Task.CompletedTask;

    /// <summary>
    /// Play / pause. Without prepared audio this prepares it and plays; a finished clip replays
    /// from the start. A point the learner chose while the clip was not playing is kept however
    /// near the end it is, as long as it leaves something to play.
    /// </summary>
    public async Task<NativeShadowingState> TogglePlaybackAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (_buffering)
                return State;
            if (player.IsLoaded)
            {
                if (_repeat is not null)
                {
                    // Pause during the wait between repeats cancels the next pass.
                    CancelRepeatCore();
                    _playing = false;
                }
                else if (_playing)
                {
                    player.Pause();
                    _playing = false;
                    StopTicker();
                }
                else
                {
                    var duration = player.DurationSeconds;
                    if (_sectionOn)
                    {
                        var from = ShadowingSectionRules.PlayFrom(_position, _sectionStart, _sectionEnd, duration);
                        if (from != _position)
                        {
                            player.Seek(from);
                            _position = from;
                        }
                    }
                    else
                    {
                        var current = player.PositionSeconds;
                        if (duration > 0 && current >= (_sought ? duration : duration - 0.1))
                        {
                            player.Seek(0);
                            _position = 0;
                        }
                    }
                    StartPlaybackCore();
                }
                return PublishReady();
            }
            return StartAudioCore(autoplay: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Slow / Normal: the loaded clip keeps its position, section and play state and plays on at
    /// the new rate. Without a loaded clip this prepares it and plays, as the source did.
    /// </summary>
    public async Task<NativeShadowingState> SetSpeedAsync(
        float speed, CancellationToken cancellationToken = default)
    {
        if (speed is not (NativeShadowingSpeed.Slow or NativeShadowingSpeed.Normal))
            throw new ArgumentOutOfRangeException(nameof(speed));
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (_buffering)
                return State;
            _speed = speed;
            if (!player.IsLoaded)
                return StartAudioCore(autoplay: true);
            if (_playing && _repeat is null && !player.Play(_speed))
            {
                _playing = false;
                StopTicker();
                _issue = NativeShadowingAudioIssue.Failed;
            }
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Source waveform seek (native player only).</summary>
    public Task<NativeShadowingState> SeekAsync(
        double fraction, CancellationToken cancellationToken = default) =>
        SeekCoreAsync(_ => fraction, cancellationToken);

    /// <summary>
    /// Moves the play head by a fraction of the clip from where it is, back for a negative
    /// step: the adjustment a screen reader makes on the waveform.
    /// </summary>
    public Task<NativeShadowingState> SeekByAsync(
        double step, CancellationToken cancellationToken = default) =>
        SeekCoreAsync(position => position + step, cancellationToken);

    private async Task<NativeShadowingState> SeekCoreAsync(
        Func<double, double> target, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            var fraction = target(_position);
            if (!player.IsLoaded || !double.IsFinite(fraction))
                return State;
            // With a section the playhead stays in it (a screen-reader step or a slider seek).
            SeekToCore(_sectionOn ? Math.Clamp(fraction, _sectionStart, _sectionEnd) : fraction);
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// A tap on the waveform: a plain seek without a section; with one, a tap inside it seeks and a
    /// tap outside it moves the nearer marker there. Never changes the play state.
    /// </summary>
    public async Task<NativeShadowingState> TapWaveformAsync(
        double fraction, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (!player.IsLoaded || !double.IsFinite(fraction))
                return State;
            if (!_sectionOn)
            {
                SeekToCore(fraction);
                return PublishReady();
            }
            var tap = ShadowingSectionRules.Tap(fraction, _sectionStart, _sectionEnd);
            switch (tap.Kind)
            {
                case ShadowingWaveformTapKind.MoveStart:
                    MoveStartCore(tap.Fraction);
                    break;
                case ShadowingWaveformTapKind.MoveEnd:
                    MoveEndCore(tap.Fraction);
                    break;
                default:
                    SeekToCore(tap.Fraction);
                    break;
            }
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Section on puts A at the playhead and B at the clip end (A at 0:00 near the end); off removes
    /// the markers, keeps the playhead and lets a playing clip carry on to its end.
    /// </summary>
    public async Task<NativeShadowingState> ToggleSectionAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            _wordAnchor = null;
            if (_sectionOn)
            {
                _sectionOn = false;
                _sectionStart = 0;
                _sectionEnd = 1;
                player.SetRangeEnd(null);
            }
            else if (player.IsLoaded && ShadowingSectionRules.AllowsSection(player.DurationSeconds))
            {
                (_sectionStart, _sectionEnd) = ShadowingSectionRules.Begin(_position, player.DurationSeconds);
                _sectionOn = true;
                player.SetRangeEnd(_sectionEnd);
                if (!_playing && _position != _sectionStart)
                    SeekToCore(_sectionStart);
            }
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Moves A (a drag or a screen-reader step); clamped before B by the minimum length, and on a
    /// word edge when one is within <see cref="ShadowingSectionRules.SnapSeconds"/>.
    /// </summary>
    public Task<NativeShadowingState> SetSectionStartAsync(
        double fraction, CancellationToken cancellationToken = default) =>
        SectionCommandAsync(() => MoveStartCore(
            ShadowingSectionRules.Snap(fraction, _words.IsDefault ? [] : _words, start: true, player.DurationSeconds)),
            cancellationToken);

    /// <summary>Moves B, as <see cref="SetSectionStartAsync"/> moves A.</summary>
    public Task<NativeShadowingState> SetSectionEndAsync(
        double fraction, CancellationToken cancellationToken = default) =>
        SectionCommandAsync(() => MoveEndCore(
            ShadowingSectionRules.Snap(fraction, _words.IsDefault ? [] : _words, start: false, player.DurationSeconds)),
            cancellationToken);

    /// <summary>
    /// A word tap. Without a section the playhead goes just before the word. With one, the first
    /// tap makes the section that word, the second spans from the first word to this one (either
    /// way), and a third starts over. Never changes the play state; nothing without timings.
    /// </summary>
    public async Task<NativeShadowingState> TapWordAsync(int index, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (!player.IsLoaded || _words.IsDefaultOrEmpty || index < 0 || index >= _words.Length)
                return State;
            var duration = player.DurationSeconds;
            var word = _words[index];
            if (!_sectionOn)
            {
                SeekToCore(ShadowingSectionRules.WordSeek(word, duration));
                return PublishReady();
            }
            var anchor = _wordAnchor;
            var (start, end) = ShadowingSectionRules.WordSection(anchor is { } first ? _words[first] : word, word, duration);
            StopWaitingCore();
            _sectionStart = start;
            _sectionEnd = end;
            // Seek first: a player still past the new B would stop at it before the seek lands.
            if (!_playing || _position < _sectionStart || _position > _sectionEnd)
                SeekToCore(_sectionStart);
            player.SetRangeEnd(_sectionEnd);
            _wordAnchor = anchor is null ? index : null;
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Loop repeats what is played (the section, or the whole clip); a pending repeat is cancelled.</summary>
    public async Task<NativeShadowingState> ToggleLoopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            _loopOn = !_loopOn;
            if (_repeat is not null)
            {
                CancelRepeatCore();
                _playing = false;
            }
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The pause chip: 0, 0.5, 1, 1.5, 2 seconds and round again; used from the next repeat.</summary>
    public async Task<NativeShadowingState> CycleLoopPauseAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            _loopPause = ShadowingSectionRules.NextPause(_loopPause);
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NativeShadowingState> SectionCommandAsync(
        Action move, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (_sectionOn && player.IsLoaded)
                move();
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    // A moved while paused puts the playhead on it so Play auditions the new start; while
    // playing the playhead moves only when A passes it. A marker move cancels a pending repeat.
    private void MoveStartCore(double fraction)
    {
        if (!double.IsFinite(fraction))
            return;
        _wordAnchor = null;
        StopWaitingCore();
        _sectionStart = ShadowingSectionRules.ClampStart(fraction, _sectionEnd, player.DurationSeconds);
        if (!_playing || _position < _sectionStart)
            SeekToCore(_sectionStart);
    }

    // B before the playhead returns the playhead to A.
    private void MoveEndCore(double fraction)
    {
        if (!double.IsFinite(fraction))
            return;
        _wordAnchor = null;
        StopWaitingCore();
        _sectionEnd = ShadowingSectionRules.ClampEnd(fraction, _sectionStart, player.DurationSeconds);
        // Seek first: a player still past the new B would stop at it before the seek lands.
        if (_position > _sectionEnd)
            SeekToCore(_sectionStart);
        player.SetRangeEnd(_sectionEnd);
    }

    // Moves the playhead without changing the play state; a seek during the wait between
    // repeats plays on from the new point.
    private void SeekToCore(double fraction)
    {
        var resume = _repeat is not null;
        CancelRepeatCore();
        _position = Math.Clamp(fraction, 0, 1);
        player.Seek(_position);
        if (resume)
            StartPlaybackCore();
        _sought = !_playing;
    }

    private void StopWaitingCore()
    {
        if (_repeat is null)
            return;
        CancelRepeatCore();
        _playing = false;
    }

    public Task<NativeShadowingState> NextAsync(CancellationToken cancellationToken = default) =>
        MoveAsync(+1, cancellationToken);

    public Task<NativeShadowingState> PreviousAsync(CancellationToken cancellationToken = default) =>
        MoveAsync(-1, cancellationToken);

    public async Task<NativeShadowingState> ToggleTranslationAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            if (_sentences[_index].HasTranslation)
                _showTranslation = !_showTranslation;
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Back / Go Back: stop audio, stop and save the timer, then return to the Dashboard.</summary>
    public async Task<NativeShadowingState> ExitAsync(CancellationToken cancellationToken = default)
    {
        // A sentence load in flight never holds the gate; cancel it so Back works at once.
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
                _exited = exited = true;
                StopAudioCore();
                string? errorKey = null;
                try
                {
                    if (await timer.StopAsync(cancellationToken) == NativeActivityStop.Failed)
                        errorKey = NativeText.SaveFailed;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Shadowing could not save its activity minutes.");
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

    private async Task<NativeShadowingState> MoveAsync(
        int step, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!CanCommand(out var refused))
                return refused;
            var next = _index + step;
            if (next < 0 || next >= _sentences.Length)
                return State;
            StopAudioCore();
            _index = next;
            ResetSentenceCore();
            PublishReady();
            return StartAudioCore(autoplay: false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Source GenerateAudioForCurrent: buffering disables Slow/Play/Normal while
    /// the owner's cached clip or a synthesized clip is fetched. Called under the
    /// gate; the fetch runs in the background (<see cref="AudioTask"/>) so the
    /// command returns at once and Next/Previous/Back are never held by it. A
    /// newer sentence, speed change or exit supersedes an older fetch.
    /// </summary>
    private NativeShadowingState StartAudioCore(bool autoplay)
    {
        // Only the learner's own Play or speed press autoplays: with no clip it asks to try again.
        if (autoplay)
            speech.TryServerAgain();
        if (!CanCommand(out var refused))
            return refused;
        _audioLoad?.Cancel();
        _audioLoad?.Dispose();
        // Only the presenter lifetime: a command's caller token must not abandon
        // the fetch half way and leave the controls buffering.
        var load = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _audioLoad = load;
        var version = ++_audioVersion;
        var userId = _launch!.UserId;
        var text = _sentences[_index].TargetText;
        _buffering = true;
        _issue = NativeShadowingAudioIssue.None;
        var state = PublishReady();
        _audioTask = FinishAudioAsync(autoplay, version, userId, text, load.Token);
        return state;
    }

    private async Task FinishAudioAsync(
        bool autoplay, long version, string userId, string text, CancellationToken token)
    {
        try
        {
            await PrepareAudioAsync(autoplay, version, userId, text, token);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Shadowing audio preparation failed unexpectedly.");
        }
    }

    private async Task<NativeShadowingState> PrepareAudioAsync(
        bool autoplay, long version, string userId, string text, CancellationToken token)
    {
        // Leave the gate held by StartAudioCore before fetching.
        await Task.Yield();
        NativeSpeechClip clip;
        try
        {
            clip = await speech.GetTimedAsync(userId, text, _language, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return await _exit.StateAsync(_gate, () => State);
        }
        catch (Exception ex)
        {
            logger.LogError("Shadowing audio could not be prepared: {Failure}.", ex.GetType().Name);
            clip = new(NativeSpeechClipStatus.Failed);
        }

        // Never the caller's token: an abandoned wait would leave the controls buffering.
        var proceed = await _exit.EnterAsync(_gate);
        try
        {
            if (!proceed || version != _audioVersion || _state.Destination != NativeDestination.Activity
                || _state.Phase != NativePhase.Ready)
                return State;
            _buffering = false;
            if (!owner.IsActive(userId))
                return Refuse();
            if (clip.Status == NativeSpeechClipStatus.Ready && clip.Audio is { } audio
                && player.Load(audio))
            {
                _position = 0;
                player.SetRangeEnd(_sectionOn ? _sectionEnd : null);
                _words = clip.Timings is { Count: > 0 } timings
                    ? [.. ShadowingSectionRules.Words(text,
                        [.. timings.Select(c => (c.Char, c.StartMs, c.EndMs))], player.DurationSeconds)]
                    : default;
                _wordAnchor = null;
                MeasureBarsCore(audio, version);
                if (autoplay)
                    StartPlaybackCore();
            }
            else
            {
                // Source logs the failure; Play then tries to prepare the audio again.
                player.Stop();
                _words = default;
                _wordAnchor = null;
                _issue = clip.Status == NativeSpeechClipStatus.Offline
                    ? NativeShadowingAudioIssue.Offline : NativeShadowingAudioIssue.Failed;
            }
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void StartPlaybackCore()
    {
        Interlocked.Increment(ref _pass);
        _sought = false;
        if (!player.Play(_speed))
        {
            _playing = false;
            _issue = NativeShadowingAudioIssue.Failed;
            return;
        }
        _playing = true;
        _issue = NativeShadowingAudioIssue.None;
        StartTicker();
    }

    private void StartTicker()
    {
        StopTicker();
        var ticker = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ticker = ticker;
        _ = TickAsync(ticker.Token);
    }

    private void StopTicker()
    {
        _ticker?.Cancel();
        _ticker?.Dispose();
        _ticker = null;
    }

    private async Task TickAsync(CancellationToken token)
    {
        try
        {
            using var periodic = new PeriodicTimer(TickInterval);
            while (await periodic.WaitForNextTickAsync(token))
            {
                await _gate.WaitAsync(token);
                try
                {
                    if (token.IsCancellationRequested || !_playing || _exit.HasBegun)
                        return;
                    if (_launch is null || !owner.IsActive(_launch.UserId))
                    {
                        Refuse();
                        return;
                    }
                    var duration = player.DurationSeconds;
                    if (duration > 0)
                    {
                        var current = player.PositionSeconds;
                        _position = Math.Clamp(current / duration, 0, 1);
                        if (_sectionOn && current >= _sectionEnd * duration)
                        {
                            // A player that does not stop at B itself is stopped here.
                            player.Pause();
                            ReachedEndCore();
                            return;
                        }
                        if (!player.IsPlaying)
                        {
                            // Paused at B or finished: the end. Stopped anywhere else (an audio
                            // interruption, the app going to the background): paused there.
                            if (_sectionOn
                                ? ShadowingSectionRules.IsAtEnd(_position, _sectionEnd, duration)
                                : current >= duration - 0.1)
                            {
                                ReachedEndCore();
                            }
                            else
                            {
                                _playing = false;
                                StopTicker();
                                PublishReady();
                            }
                            return;
                        }
                        // Source auto-stops when playback reaches the end.
                        if (!_sectionOn && current >= duration - 0.05)
                        {
                            ReachedEndCore();
                            return;
                        }
                    }
                    PublishReady();
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OnPlayerEnded() => _ = HandleEndedAsync(Interlocked.Read(ref _pass));

    private async Task HandleEndedAsync(long pass)
    {
        try
        {
            await _gate.WaitAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        try
        {
            // A player that is playing has not ended: the event belongs to a pass already over.
            if (pass != Interlocked.Read(ref _pass) || player.IsPlaying || !_playing || _exit.HasBegun
                || _state.Phase != NativePhase.Ready || _state.Destination != NativeDestination.Activity)
                return;
            ReachedEndCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The clip end or B was reached: the playhead rests there. Loop off stops; Loop on waits
    /// the pause (real time, whatever the speed) and plays the range again. Once per pass.
    /// </summary>
    private void ReachedEndCore()
    {
        if (!_playing || _repeat is not null)
            return;
        StopTicker();
        _position = _sectionOn ? _sectionEnd : 1;
        if (_loopOn)
        {
            var repeat = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _repeat = repeat;
            _ = RepeatAfterPauseAsync(repeat, _audioVersion, _loopPause);
        }
        else
        {
            _playing = false;
        }
        PublishReady();
    }

    private async Task RepeatAfterPauseAsync(CancellationTokenSource repeat, long version, double pauseSeconds)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(pauseSeconds), repeat.Token);
            await _gate.WaitAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        try
        {
            if (_repeat != repeat || version != _audioVersion || _exited || !player.IsLoaded
                || _state.Phase != NativePhase.Ready || _state.Destination != NativeDestination.Activity)
                return;
            CancelRepeatCore();
            if (_launch is null || !owner.IsActive(_launch.UserId))
            {
                Refuse();
                return;
            }
            var start = _sectionOn ? _sectionStart : 0;
            player.Seek(start);
            _position = start;
            StartPlaybackCore();
            PublishReady();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Shadowing could not start the next repeat.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private void CancelRepeatCore()
    {
        if (_repeat is not { } repeat)
            return;
        _repeat = null;
        repeat.Cancel();
        repeat.Dispose();
    }

    /// <summary>Measures the loaded clip's bars off the gate; a newer clip supersedes it.</summary>
    private void MeasureBarsCore(byte[] audio, long version)
    {
        _bars = default;
        if (waveform is null)
            return;
        _barsTask = MeasureBarsAsync(audio, version);
    }

    private async Task MeasureBarsAsync(byte[] audio, long version)
    {
        float[]? bars;
        try
        {
            bars = await Task.Run(() => waveform!.MeasureAsync(audio, NativeShadowingWaveform.BarCount,
                _lifetime.Token), _lifetime.Token);
            await _gate.WaitAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        try
        {
            if (bars is null || version != _audioVersion || !player.IsLoaded
                || _state.Phase != NativePhase.Ready || _state.Destination != NativeDestination.Activity)
                return;
            _bars = [.. bars];
            PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool CanCommand(out NativeShadowingState state)
    {
        if (_exited)
        {
            state = State;
            return false;
        }
        if (_launch is null || !owner.IsActive(_launch.UserId))
        {
            state = Refuse();
            return false;
        }
        state = State;
        return _state.Phase == NativePhase.Ready
            && _state.Destination == NativeDestination.Activity
            && !_sentences.IsDefaultOrEmpty;
    }

    private void ResetSentenceCore()
    {
        _showTranslation = false;
        _position = 0;
        _issue = NativeShadowingAudioIssue.None;
        _sectionOn = false;
        _sectionStart = 0;
        _sectionEnd = 1;
        _bars = default;
        _words = default;
        _wordAnchor = null;
    }

    private void StopAudioCore()
    {
        _audioVersion++;
        _audioLoad?.Cancel();
        _audioLoad?.Dispose();
        _audioLoad = null;
        StopTicker();
        CancelRepeatCore();
        player.Stop();
        _playing = false;
        _buffering = false;
        _sought = false;
    }

    private NativeShadowingState PublishReady() => Publish(new(
        NativePhase.Ready,
        Sentences: _sentences,
        Index: _index,
        ShowTranslation: _showTranslation && _sentences[_index].HasTranslation,
        Speed: _speed,
        IsBuffering: _buffering,
        IsPlaying: _playing,
        HasAudio: player.IsLoaded,
        Position: _position,
        DurationSeconds: player.IsLoaded ? player.DurationSeconds : 0,
        AudioIssue: _issue,
        HasPendingSync: _launch is not null && pendingWrites.IsPending(_launch.UserId),
        SectionOn: _sectionOn,
        SectionStart: _sectionStart,
        SectionEnd: _sectionEnd,
        LoopOn: _loopOn,
        LoopPauseSeconds: _loopPause,
        IsWaitingToRepeat: _repeat is not null,
        Bars: _bars,
        Words: _words));

    private NativeShadowingState Refuse()
    {
        StopAudioCore();
        return Publish(new(NativePhase.Blocked, ErrorKey: NativeShadowingText.Unavailable));
    }

    private NativeShadowingState Publish(NativeShadowingState state)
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
        _load.Dispose();
        if (_subscribed)
        {
            player.Ended -= OnPlayerEnded;
            player.RangeEnded -= OnPlayerEnded;
        }
        StopTicker();
        CancelRepeatCore();
        _audioLoad?.Dispose();
        player.Stop();
        player.Dispose();
        timer.Dispose();
    }

}
