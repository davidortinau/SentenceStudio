using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.Logging;
using Scriban;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Models;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>
/// Reading (source UI/Pages/Reading.razor + UI/Shared/InteractiveText.razor,
/// activities.md 10). The owned resource transcript is split into sentences
/// and tokenized into tappable words; resource vocabulary and plan focus words
/// are highlighted. Timestamped TTS for the whole transcript loads in the
/// background and drives the current-sentence highlight. Word taps open the
/// lookup sheet (owned vocabulary first, then the source Translate prompt) and
/// can save the word to the resource. Back stops audio and the timer and
/// records a "Reading session" UserActivity. Unlike the source, every read and
/// write is bound to the launch owner and refused when that owner is absent or
/// no longer active; the source's unowned, inverted "translation cache" word
/// (TranslationService.TranslateAsync) is not written.
/// </summary>
public sealed partial class NativeReadingPresenter(
    NativeActivityOwner owner,
    NativeActivityTimer timer,
    ILearningResourceStore resources,
    INativeActivityVocabulary vocabularyWords,
    INativeUserActivityWriter activities,
    IPreferencesService preferences,
    INativeReadingAudioSource audioSource,
    IAudioPlayerFactory players,
    NativePendingWrites pendingWrites,
    ILoggerFactory loggers,
    IOwnerBoundNativeAiGateway? ai = null,
    INativeLookupRecorder? lookups = null,
    IVocabularyProgressStore? progress = null,
    IUserProfileStore? profiles = null,
    INativeQuizMedia? media = null) : IDisposable
{
    public const int DefaultFontSize = 20;
    public const int MinimumFontSize = 14;
    public const int MaximumFontSize = 40;
    public const string FontSizeKey = "ReadingActivity_FontSize";
    public const string PlaybackSpeedKey = "ReadingActivity_PlaybackSpeed";
    public const string JumpHintKey = "ReadingActivity_HasShownJumpHint";
    public const string LineByLineKey = "ReadingActivity_LineByLine";
    public const int FontSizeStep = 2;
    /// <summary>How many recent lookups the word panel lists.</summary>
    public const int MaximumLookups = 4;
    /// <summary>Source sentinel for a failed lookup; heads show it localized.</summary>
    public const string TranslationUnavailableMarker = "(translation unavailable)";
    public static ImmutableArray<float> PlaybackSpeeds { get; } = [0.5f, 0.75f, 1.0f, 1.25f, 1.5f, 2.0f];

    private const string TranslateTemplate = "SentenceStudio.Native.Prompts.Translate.scriban-txt";
    private static readonly char[] TrailingPunctuation = ['.', ',', '!', '?', ':', ';', '"', '\''];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly NativeActivityExit _exit = new();
    private readonly ILogger<NativeReadingPresenter> _logger = loggers.CreateLogger<NativeReadingPresenter>();
    private NativeActivityLaunch? _launch;
    private LearningResource? _resource;
    private List<VocabularyWord> _vocabulary = [];
    private HashSet<string> _focusIds = new(StringComparer.Ordinal);
    private NativeReadingLayout _layout = NativeReadingLayout.Empty;
    private NativeReadingTiming? _timing;
    private List<string> _sentenceTexts = [];
    private ImmutableArray<NativeReadingSentence> _sentences = [];
    private ImmutableArray<NativeReadingBlock> _blocks = [];
    private bool _blocksStale = true;
    private int _vocabularyWordCount;
    private string _nativeLanguage = "English";
    private string? _passageLanguageTag;
    private NativePhase _phase = NativePhase.Idle;
    private NativeDestination _destination = NativeDestination.Activity;
    private string? _errorKey;
    private NativeMessage? _notice;
    private NativeReadingWordPanel? _panel;
    private long _lookup;
    // _current is the sentence being spoken; _unit the reading unit (a speaker's line, a prose
    // sentence) the player counts and steps by.
    private int _current = -1;
    private int _unit = -1;
    // A section title is being spoken: no unit is shown as current, and _unit stays on the line
    // before it so that the commands step from there.
    private bool _betweenUnits;
    private NativeReadingPlaybackMode _mode;
    // Line by line: the line was said and playback stopped in the pause after it.
    private bool _lineEnded;
    // After a seek, a progress tick read before it still carries the old time; ticks are
    // ignored until one is near the target (or a few have passed, for a player that lands wide).
    private double? _seekTarget;
    private int _seekSkips;
    private bool _generating;
    private string? _audioStatusKey;
    private string? _audioStatusDetail;
    private double _audioProgress;
    private bool _audioLoaded;
    private bool _playing;
    private double _time;
    private double _duration;
    private int _fontSize = DefaultFontSize;
    private float _speed = 1.0f;
    private bool _hasShownJumpHint;
    private TimestampedAudioManager? _audio;
    private Task? _audioTask;
    private bool _exited;
    private bool _disposed;
    private NativeReadingState _state = new(NativePhase.Idle);

    /// <summary>The Back/Exit fence (tests force continuation ordering through it).</summary>
    internal NativeActivityExit ExitFence => _exit;

    public NativeReadingState State
    {
        get
        {
            lock (_sync)
                return _launch is not null && !owner.IsActive(_launch.UserId)
                    && _state.Destination != NativeDestination.TodaysPlan
                    ? new(NativePhase.Blocked, ErrorKey: NativeReadingText.Unavailable)
                    : _state;
        }
    }

    public event Action<NativeReadingState>? StateChanged;

    /// <summary>The background audio generation, for tests and teardown.</summary>
    public Task AudioTask => _audioTask ?? Task.CompletedTask;

    public async Task<NativeReadingState> OpenAsync(
        NativeActivityLaunch launch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(launch);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is not null)
                return State;
            _launch = launch;
            _fontSize = ClampFontSize((int)preferences.Get(FontSizeKey, (double)DefaultFontSize));
            _speed = preferences.Get(PlaybackSpeedKey, 1.0f);
            _mode = preferences.Get(LineByLineKey, false)
                ? NativeReadingPlaybackMode.LineByLine : NativeReadingPlaybackMode.Continuous;
            _hasShownJumpHint = preferences.Get(JumpHintKey, false);
            SetPhase(NativePhase.Loading);
            if (launch.Route != NativeActivityCatalog.Reading
                || !owner.IsActive(launch.UserId)
                || !await timer.StartAsync(launch, cancellationToken))
                return Refuse();
            var loaded = await LoadCoreAsync(launch, cancellationToken);
            if (loaded)
                _audioTask = InitializeAudioAsync(launch.UserId, _resource!, _lifetime.Token);
            return State;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> LoadCoreAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        var userId = launch.UserId;
        var resourceId = launch.ResourceIds.IsDefaultOrEmpty ? null : launch.ResourceIds[0];
        // Source LoadResource returns silently without a resource id: the
        // page then shows "No content" with Go Back.
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            SetPhase(NativePhase.Empty, NativeReadingText.NoContent);
            return false;
        }
        try
        {
            var resource = await resources.GetResourceAsync(resourceId, userId);
            if (!owner.IsActive(userId))
            {
                Refuse();
                return false;
            }
            if (resource is null || resource.UserProfileId != userId)
            {
                SetPhase(NativePhase.Error, NativeReadingText.ResourceNotFound);
                return false;
            }
            lock (_sync)
            {
                _resource = resource;
                _vocabulary = resource.Vocabulary?.ToList() ?? [];
            }
            if (launch.FocusVocabularyIds.IsDefaultOrEmpty)
                _logger.LogInformation("Reading launched without FocusVocabularyIds; no focus highlight.");
            else
                lock (_sync)
                    _focusIds = FocusVocabularySelection
                        .SelectFocusWords(_vocabulary, launch.FocusVocabularyIds)
                        .Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(resource.Transcript))
            {
                SetPhase(NativePhase.Error, NativeReadingText.NoTranscript);
                return false;
            }
            var layout = NativeReadingLayout.Parse(resource.Transcript);
            if (layout.Sentences.Length == 0)
            {
                SetPhase(NativePhase.Empty, NativeReadingText.NoContent);
                return false;
            }
            var nativeLanguage = await NativeLanguageAsync(userId, cancellationToken);
            if (!owner.IsActive(userId))
            {
                Refuse();
                return false;
            }
            lock (_sync)
            {
                _layout = layout;
                _nativeLanguage = nativeLanguage;
                _sentenceTexts = layout.Sentences.Select(sentence => sentence.Text).ToList();
                _sentenceTranslations = new string?[layout.Sentences.Length];
                _translatable = layout.Blocks.Count(block => block.SentenceCount > 0);
                RebuildTokens();
                _phase = NativePhase.Ready;
                _errorKey = null;
            }
            Publish();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Reading could not load its resource.");
            SetPhase(NativePhase.Error, NativeReadingText.LoadFailed);
            return false;
        }
    }

    private async Task InitializeAudioAsync(string userId, LearningResource resource, CancellationToken cancellationToken)
    {
        await Task.Yield();
        UpdateAudioStatus(NativeReadingText.AudioInitializing, 0.1, generating: true);
        TimestampedAudioManager? manager = null;
        try
        {
            UpdateAudioStatus(NativeReadingText.AudioGenerating, 0.3, generating: true);
            var audio = await audioSource.GetAsync(userId, resource, cancellationToken);
            if (!owner.IsActive(userId) || cancellationToken.IsCancellationRequested)
                return;
            if (audio is null || audio.AudioData.Length == 0)
            {
                _logger.LogWarning("Reading timestamped audio was unavailable.");
                FinishAudio(NativeReadingText.AudioFailed, null);
                return;
            }
            UpdateAudioStatus(NativeReadingText.AudioProcessing, 0.7, generating: true);
            manager = new TimestampedAudioManager(
                new SentenceTimingCalculator(loggers.CreateLogger<SentenceTimingCalculator>()),
                players, loggers.CreateLogger<TimestampedAudioManager>());
            UpdateAudioStatus(NativeReadingText.AudioLoading, 0.9, generating: true);
            await manager.LoadAudioAsync(audio);
            if (!manager.HasNativePlayer)
            {
                manager.Dispose();
                manager = null;
                FinishAudio(NativeReadingText.AudioFailed, null);
                return;
            }
            lock (_sync)
            {
                if (_disposed || _exited || !owner.IsActive(userId))
                {
                    manager.Dispose();
                    return;
                }
                _audio = manager;
                // The lines and paragraphs are timed here from the audio's characters; the
                // manager's own sentence list still has the markers in it and is not used.
                _timing = NativeReadingTiming.Build(_layout, audio.FullTranscript, audio.Characters);
                manager.ProgressUpdated += OnProgressUpdated;
                manager.PlaybackEnded += OnPlaybackEnded;
                manager.TrySetPlaybackRate(_speed);
                _duration = audio.Duration;
                _audioLoaded = true;
                _generating = false;
                _audioProgress = 0;
                _audioStatusKey = null;
                _audioStatusDetail = null;
                manager = null;
            }
            _logger.LogInformation("Reading audio loaded: {Duration:F1}s.", audio.Duration);
            Publish();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reading could not initialize its audio.");
            manager?.Dispose();
            FinishAudio(NativeReadingText.AudioError, ex.Message);
        }
    }

    private void UpdateAudioStatus(string key, double progress, bool generating)
    {
        lock (_sync)
        {
            _generating = generating;
            _audioStatusKey = key;
            _audioStatusDetail = null;
            _audioProgress = progress;
        }
        Publish();
    }

    /// <summary>
    /// The source keeps its failure text in the banner, which is hidden once
    /// generation stops, so a failure was never visible. Native shows it as a
    /// status line; reading still works without audio.
    /// </summary>
    private void FinishAudio(string key, string? detail)
    {
        lock (_sync)
        {
            _generating = false;
            _audioProgress = 0;
            _audioStatusKey = key;
            _audioStatusDetail = detail;
        }
        Publish();
    }

    private void OnProgressUpdated(object? sender, double time)
    {
        bool changed;
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _audio) || _exited || _timing is null || !_playing)
                return;
            if (_seekTarget is { } target)
            {
                if ((time < target - 0.05 || time > target + 0.5) && ++_seekSkips <= 5)
                    return;
                // The tick that ends the wait may still have been read before the seek, with a
                // time that happens to be near the target. The seek already set the unit, so
                // this tick decides nothing: a short line is not ended by it.
                _seekTarget = null;
                _time = time;
                return;
            }
            // The display shows whole seconds: publish only when that changes.
            changed = Math.Floor(time) != Math.Floor(_time);
            _time = time;
            if (_mode == NativeReadingPlaybackMode.LineByLine && _timing.HasTimes
                && _unit >= 0 && time >= _timing.EndOf(_unit))
            {
                // Paused here, under the lock: a command that starts the next line must find
                // the player already paused, or its Play would be undone by this one.
                _audio?.Pause();
                _playing = false;
                _lineEnded = true;
                changed = true;
            }
            else
            {
                var spoken = _timing.UnitAt(time);
                var between = spoken < 0;
                var unit = between ? _unit : spoken;
                var sentence = between ? -1 : SentenceIn(unit, _timing.SentenceAt(time));
                if (unit != _unit || sentence != _current || between != _betweenUnits)
                {
                    _unit = unit;
                    _current = sentence;
                    _betweenUnits = between;
                    changed = true;
                }
            }
        }
        if (changed)
            Publish();
    }

    /// <summary>
    /// The unit's sentence nearest <paramref name="sentence"/>: while a speaker's name is spoken
    /// the sentence found by time is still the line before.
    /// </summary>
    private int SentenceIn(int unit, int sentence)
    {
        if (unit < 0 || unit >= _layout.Units.Length || _layout.Units[unit].SentenceCount == 0)
            return -1;
        var first = _layout.Units[unit].FirstSentence;
        return Math.Clamp(sentence, first, first + _layout.Units[unit].SentenceCount - 1);
    }

    private void OnPlaybackEnded(object? sender, EventArgs e)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(sender, _audio))
                return;
            _playing = false;
            _lineEnded = false;
            _current = -1;
            _unit = -1;
            _betweenUnits = false;
        }
        Publish();
    }

    /// <summary>Seeks to the unit and plays it. Called with the gate held.</summary>
    private void PlayUnit(TimestampedAudioManager audio, int unit)
    {
        double start;
        lock (_sync)
        {
            start = _timing!.StartOf(unit);
            _unit = unit;
            _current = SentenceIn(unit, _layout.Units[unit].FirstSentence);
            _lineEnded = false;
            _betweenUnits = false;
            _seekTarget = start;
            _seekSkips = 0;
            _playing = true;
        }
        audio.TrySetPlaybackRate(_speed);
        audio.PlayFromTime(start);
    }

    public Task<NativeReadingState> TogglePlaybackAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            TimestampedAudioManager audio;
            int start;
            lock (_sync)
            {
                if (_generating)
                {
                    _notice = NativeMessage.Error(NativeReadingText.AudioStillLoading);
                    return Task.CompletedTask;
                }
                if (!_audioLoaded || _audio is null || _timing is null || _timing.UnitCount == 0)
                {
                    _notice = NativeMessage.Error(NativeReadingText.NoAudio);
                    return Task.CompletedTask;
                }
                audio = _audio;
                if (_playing)
                {
                    audio.Pause();
                    _playing = false;
                    return Task.CompletedTask;
                }
                // After a line that was said to its end (or during the section title that
                // follows it), Play goes on to the next one; after the last, back to the first.
                start = _lineEnded || _betweenUnits ? (_unit + 1) % _timing.UnitCount : Math.Max(_unit, 0);
            }
            PlayUnit(audio, start);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<NativeReadingState> PreviousSentenceAsync(CancellationToken cancellationToken = default) =>
        MoveAsync(-1, cancellationToken);

    public Task<NativeReadingState> NextSentenceAsync(CancellationToken cancellationToken = default) =>
        MoveAsync(1, cancellationToken);

    /// <summary>Previous or next reading unit: a speaker's line in dialogue, a sentence in prose.</summary>
    private Task<NativeReadingState> MoveAsync(int delta, CancellationToken cancellationToken) =>
        CommandAsync(() =>
        {
            TimestampedAudioManager? audio;
            int target;
            lock (_sync)
            {
                if (_audio is null || !_audioLoaded || _timing is null || !_timing.HasTimes)
                    return Task.CompletedTask;
                if ((_lineEnded || _betweenUnits) && delta < 0 && _unit >= 0)
                {
                    // After a line was said (line by line, or while the next section's title is
                    // spoken), Previous says that line again.
                    audio = _audio;
                    target = _unit;
                }
                else
                {
                    if (delta < 0 ? _unit <= 0 : _unit >= _timing.UnitCount - 1)
                        return Task.CompletedTask;
                    target = _unit + delta;
                    _unit = target;
                    _current = SentenceIn(target, _layout.Units[target].FirstSentence);
                    _lineEnded = false;
                    _betweenUnits = false;
                    audio = _playing ? _audio : null;
                }
            }
            if (audio is not null)
                PlayUnit(audio, target);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>
    /// Source double-click on a sentence: play from it, with a one-time hint. In dialogue the
    /// sentence's line plays from its start.
    /// </summary>
    public Task<NativeReadingState> JumpToSentenceAsync(int sentenceIndex, CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            TimestampedAudioManager audio;
            int unit;
            lock (_sync)
            {
                if (_audio is null || !_audioLoaded || _timing is null
                    || sentenceIndex < 0 || sentenceIndex >= _layout.Sentences.Length)
                    return Task.CompletedTask;
                if (!_hasShownJumpHint)
                {
                    _notice = NativeMessage.Success(NativeReadingText.JumpHint);
                    _hasShownJumpHint = true;
                    preferences.Set(JumpHintKey, true);
                }
                unit = _layout.Sentences[sentenceIndex].Unit;
                audio = _audio;
            }
            PlayUnit(audio, unit);
            lock (_sync)
                _current = sentenceIndex;
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>A speaker's name or a paragraph's play mark: play from the block's first unit.</summary>
    public Task<NativeReadingState> PlayFromBlockAsync(int blockIndex, CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            TimestampedAudioManager audio;
            int unit;
            lock (_sync)
            {
                if (blockIndex < 0 || blockIndex >= _layout.Blocks.Length
                    || _layout.Blocks[blockIndex].UnitCount == 0)
                    return Task.CompletedTask;
                if (_generating)
                {
                    _notice = NativeMessage.Error(NativeReadingText.AudioStillLoading);
                    return Task.CompletedTask;
                }
                if (_audio is null || !_audioLoaded || _timing is null)
                {
                    _notice = NativeMessage.Error(NativeReadingText.NoAudio);
                    return Task.CompletedTask;
                }
                unit = _layout.Blocks[blockIndex].FirstUnit;
                audio = _audio;
            }
            PlayUnit(audio, unit);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>Continuous, or line by line (pause after each line). Remembered like the speed.</summary>
    public Task<NativeReadingState> SetPlaybackModeAsync(
        NativeReadingPlaybackMode mode, CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            lock (_sync)
            {
                // A line that has ended stays ended: Play goes on to the next one in either mode.
                _mode = mode;
            }
            preferences.Set(LineByLineKey, mode == NativeReadingPlaybackMode.LineByLine);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>The header's smaller and larger buttons: one step of the stored size.</summary>
    public Task<NativeReadingState> StepFontSizeAsync(int direction, CancellationToken cancellationToken = default) =>
        SetFontSizeAsync(_fontSize + Math.Sign(direction) * FontSizeStep, cancellationToken);

    /// <summary>Source font slider: 14..40 step 2, persisted as a double.</summary>
    public Task<NativeReadingState> SetFontSizeAsync(int size, CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            lock (_sync)
                _fontSize = ClampFontSize(size);
            preferences.Set(FontSizeKey, (double)_fontSize);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>
    /// The speed menu. The value is remembered and applied to the audio, now and when it loads
    /// (the source remembered it but never applied it, activities.md 19.5).
    /// </summary>
    public Task<NativeReadingState> SetPlaybackSpeedAsync(float speed, CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            if (!PlaybackSpeeds.Contains(speed))
                return Task.CompletedTask;
            TimestampedAudioManager? audio;
            lock (_sync)
            {
                _speed = speed;
                audio = _audio;
            }
            audio?.TrySetPlaybackRate(speed);
            preferences.Set(PlaybackSpeedKey, speed);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task<NativeReadingState> DismissNoticeAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(() => Task.CompletedTask, cancellationToken);

    public Task<NativeReadingState> CloseWordPanelAsync(CancellationToken cancellationToken = default) =>
        CommandAsync(() =>
        {
            lock (_sync)
            {
                _panel = null;
                _lookup++;
            }
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>InteractiveText HandleWordClick: a vocabulary word shows its meaning; another word is looked up.</summary>
    public async Task<NativeReadingState> TapWordAsync(int tokenId, CancellationToken cancellationToken = default)
    {
        string userId;
        string cleanWord;
        string? context = null;
        long lookup;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryBegin(out userId))
                return State;
            var token = _sentences.SelectMany(sentence => sentence.Tokens)
                .FirstOrDefault(item => item.Id == tokenId);
            if (_phase != NativePhase.Ready || token is null || !token.IsWord)
                return State;
            string? ownedWordId = null;
            lock (_sync)
            {
                cleanWord = token.Text.Trim().TrimEnd(TrailingPunctuation);
                lookup = ++_lookup;
                if (token.IsVocabulary && token.VocabularyWordId is { } wordId
                    && _vocabulary.FirstOrDefault(word => word.Id == wordId) is { } vocabularyWord)
                {
                    _panel = Panel(token, NativeShownTerm.Of(vocabularyWord.TargetLanguageTerm),
                        NativeShownTerm.Of(vocabularyWord.NativeLanguageTerm),
                        translating: false, inVocabulary: true);
                    ownedWordId = vocabularyWord.Id;
                }
                else
                {
                    // The word whose stored term is the tapped word, as before; only when there is
                    // none, the one whose term equals it without the white space it may be stored
                    // with (issue 482). As in RebuildTokens, a word stored clean keeps its place.
                    var local = _vocabulary.FirstOrDefault(word =>
                            string.Equals(word.TargetLanguageTerm, cleanWord, StringComparison.OrdinalIgnoreCase))
                        ?? _vocabulary.FirstOrDefault(word =>
                            string.Equals(NativeShownTerm.Of(word.TargetLanguageTerm), cleanWord,
                                StringComparison.OrdinalIgnoreCase));
                    if (local is not null && !string.IsNullOrEmpty(local.NativeLanguageTerm))
                    {
                        _panel = Panel(token, cleanWord, NativeShownTerm.Of(local.NativeLanguageTerm),
                            translating: false, inVocabulary: true);
                        ownedWordId = local.Id;
                    }
                }
                if (ownedWordId is not null)
                    Remember(_panel!);
                else
                {
                    // The lookup is asked with the sentence the word is in, the one the panel shows
                    // under "In this text", not the line selected for playback (issue 888).
                    _panel = Panel(token, cleanWord, string.Empty, translating: true, inVocabulary: false);
                    context = string.IsNullOrEmpty(_panel.Context) ? null : _panel.Context;
                }
            }
            Publish();
            if (ownedWordId is not null)
            {
                // The stage is read after the meaning is on screen, so it never delays it.
                var stage = await StageAsync(userId, ownedWordId, cancellationToken);
                lock (_sync)
                {
                    if (lookup == _lookup && _panel is not null && stage is not null)
                    {
                        _panel = _panel with { Stage = stage };
                        Remember(_panel);
                    }
                }
                return PublishState();
            }
        }
        finally
        {
            _gate.Release();
        }

        string definition;
        var translated = false;
        var origin = VocabularyLookupOrigin.OwnedTargetTerm;
        string? resourceId;
        lock (_sync)
            resourceId = _resource?.Id;
        try
        {
            (definition, origin) = await TranslateAsync(userId, cleanWord, context, cancellationToken);
            translated = true;
            if (string.IsNullOrEmpty(definition))
                definition = TranslationUnavailableMarker;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _lifetime.IsCancellationRequested)
        {
            return await SettledStateAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reading word lookup failed.");
            definition = TranslationUnavailableMarker;
        }

        // A later tap, close, exit or owner change supersedes the shown definition.
        bool show;
        lock (_sync)
        {
            show = lookup == _lookup && !_exited && !_exit.HasBegun && owner.IsActive(userId)
                && _panel is not null;
            // An owned word found by its term gives its meaning as stored: it is shown
            // without the white space it was stored with (issue 356). The lookup history
            // below trims what it records for itself (VocabularyLookupRepository.RecordAsync).
            if (show)
            {
                _panel = _panel! with { Definition = NativeShownTerm.Of(definition), IsTranslating = false };
                if (definition != TranslationUnavailableMarker)
                    Remember(_panel);
            }
        }
        if (show)
            Publish();

        // Source HandleWordClicked records every lookup whose translation
        // returned, even after the panel closed or another word was tapped; it
        // is not recorded after Back or for another owner, nor when the
        // translation failed or was cancelled. Recorded after the definition is
        // shown, so recording never delays it.
        if (translated && !_exit.HasBegun && !IsExited())
        {
            try
            {
                await RecordActivityAsync(userId, $"Dictionary lookup: {cleanWord}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Reading could not record a dictionary lookup.");
            }
            // The lookup history keeps only lookups that found a translation (decision 4 B).
            if (definition != TranslationUnavailableMarker && owner.IsActive(userId))
                await RecordLookupAsync(userId, new VocabularyLookupEntry(cleanWord, definition,
                    origin, VocabularyLookupActivity.Reading, resourceId));
        }
        return await SettledStateAsync();
    }

    /// <summary>
    /// Adds a shown definition to the lookup history. A failure is logged; the learner keeps the
    /// definition, and nothing else depends on the history entry.
    /// </summary>
    private async Task RecordLookupAsync(string userId, VocabularyLookupEntry entry)
    {
        if (lookups is null)
            return;
        try
        {
            var status = await lookups.RecordAsync(userId, entry);
            if (status == VocabularyLookupRecordStatus.Recorded)
                pendingWrites.MarkPending(userId);
            else
                _logger.LogWarning("Reading did not record a lookup: {Status}.", status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reading could not record a lookup.");
        }
    }

    private bool IsExited()
    {
        lock (_sync)
            return _exited;
    }

    /// <summary>
    /// The state a lookup returns: once Back has begun, the state Back settles
    /// (never the pre-Back one); otherwise the current state.
    /// </summary>
    private async Task<NativeReadingState> SettledStateAsync() =>
        _exit.HasBegun ? await _exit.StateAsync(_gate, () => State) : State;


    /// <summary>
    /// Source TranslationService.TranslateAsync, owner-scoped: an owned word by
    /// target term, then by native term, then the source Translate prompt
    /// through the owner-bound AI gateway.
    /// </summary>
    private async Task<(string Text, VocabularyLookupOrigin Origin)> TranslateAsync(
        string userId, string text, string? context, CancellationToken cancellationToken)
    {
        var byTarget = await vocabularyWords.GetWordByTargetTermAsync(text, userId);
        if (!string.IsNullOrEmpty(byTarget?.NativeLanguageTerm))
            return (byTarget.NativeLanguageTerm, VocabularyLookupOrigin.OwnedTargetTerm);
        var byNative = await vocabularyWords.GetWordByNativeTermAsync(text, userId);
        if (!string.IsNullOrEmpty(byNative?.TargetLanguageTerm))
            return (byNative.TargetLanguageTerm, VocabularyLookupOrigin.OwnedNativeTerm);
        if (ai is null || !owner.IsActive(userId))
            return (string.Empty, VocabularyLookupOrigin.TranslatedToEnglish);
        using var stream = typeof(NativeReadingPresenter).Assembly
            .GetManifestResourceStream(TranslateTemplate)
            ?? throw new InvalidOperationException("The source Translate template is missing.");
        using var reader = new StreamReader(stream);
        var template = Template.Parse(await reader.ReadToEndAsync(cancellationToken));
        if (template.HasErrors)
            throw new InvalidOperationException("The source Translate template is invalid.");
        var prompt = await template.RenderPromptAsync(new PromptModel
        {
            ["user_input"] = text,
            ["context"] = context ?? string.Empty
        });
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _lifetime.Token);
        return ((await ai.SendPromptAsync<string>(userId, prompt, linked.Token))?.Trim() ?? string.Empty,
            VocabularyLookupOrigin.TranslatedToEnglish);
    }

    /// <summary>"Remember this word": create (or reuse) the owner's word and attach it to the resource.</summary>
    public async Task<NativeReadingState> SaveWordAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryBegin(out var userId))
                return State;
            NativeReadingWordPanel panel;
            LearningResource resource;
            lock (_sync)
            {
                if (_panel is not { CanSave: true } current || _resource is null)
                    return PublishState();
                panel = current;
                resource = _resource;
                _panel = current with { IsSaving = true };
            }
            Publish();
            try
            {
                var status = await vocabularyWords.CreateAndAttachOwnedVocabularyAsync(
                    resource.Id,
                    // The learner saving it creates the word (recorded to them).
                    new VocabularyWord
                    {
                        UserProfileId = userId,
                        TargetLanguageTerm = panel.Word,
                        NativeLanguageTerm = panel.Definition
                    },
                    string.IsNullOrWhiteSpace(resource.Language) ? null! : resource.Language,
                    userId, cancellationToken);
                if (!owner.IsActive(userId))
                    return Refuse();
                // AlreadyPresent: the resource already has this word, which is the outcome the
                // learner asked for; it is shown as in vocabulary, not as a failure.
                var alreadyPresent = status == ResourceVocabularyWriteStatus.AlreadyPresent;
                if (status != ResourceVocabularyWriteStatus.Success && !alreadyPresent)
                {
                    _logger.LogWarning("Reading could not save a word: {Status}.", status);
                    lock (_sync)
                    {
                        _panel = _panel is null ? null : _panel with { IsSaving = false };
                        _notice = NativeMessage.Error(NativeReadingText.CouldNotSaveWord);
                    }
                    return Publish();
                }
                if (!alreadyPresent)
                    pendingWrites.MarkPending(userId);
                var reloaded = await resources.GetResourceAsync(resource.Id, userId);
                lock (_sync)
                {
                    if (reloaded?.Vocabulary is { } vocabulary)
                        _vocabulary = vocabulary.ToList();
                    RebuildTokens();
                    // A word saved just now has not been practised; one the resource already had
                    // keeps whatever stage it has, which is not read here.
                    _panel = _panel is null ? null
                        : _panel with
                        {
                            IsSaving = false, IsInVocabulary = true,
                            Stage = alreadyPresent ? null : VocabularyStage.New,
                        };
                    if (_panel is not null)
                        Remember(_panel);
                    _notice = alreadyPresent
                        ? NativeMessage.Info(NativeReadingText.AlreadyInResource, resource.Title ?? string.Empty)
                        : NativeMessage.Success(NativeReadingText.WordSaved, panel.Word);
                }
                Publish();
                if (!alreadyPresent)
                    await RecordActivityAsync(userId, $"Added vocabulary: {panel.Word}");
                return State;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Reading failed to save a word.");
                lock (_sync)
                {
                    _panel = _panel is null ? null : _panel with { IsSaving = false };
                    _notice = NativeMessage.Error(NativeReadingText.ErrorSavingWord);
                }
                return Publish();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Back / Go Back: stop audio and the timer, record the session, return to the Dashboard.</summary>
    public async Task<NativeReadingState> ExitAsync(CancellationToken cancellationToken = default)
    {
        var exited = false;
        _exit.Begin();
        try
        {
            await _exit.AfterCancelAsync();
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (_exited)
                {
                    exited = true;
                    return State;
                }
                LearningResource? resource;
                lock (_sync)
                {
                    _exited = exited = true;
                    _lookup++;
                    _audio?.Stop();
                    _playing = false;
                    resource = _resource;
                }
                media?.StopPlayback();
                string? errorKey = null;
                try
                {
                    if (await timer.StopAsync(cancellationToken) == NativeActivityStop.Failed)
                        errorKey = NativeText.SaveFailed;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Reading could not save its activity minutes.");
                    errorKey = NativeText.SaveFailed;
                }
                if (resource is not null && _launch is { } launch && owner.IsActive(launch.UserId)
                    && !await RecordActivityAsync(launch.UserId, $"Reading session: {resource.Title}"))
                    errorKey ??= NativeText.SaveFailed;
                lock (_sync)
                {
                    _destination = NativeDestination.TodaysPlan;
                    _phase = NativePhase.Ready;
                    _panel = null;
                    _notice = null;
                    _errorKey = errorKey;
                }
                return Publish();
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

    private async Task<bool> RecordActivityAsync(string userId, string input)
    {
        if (!owner.IsActive(userId))
            return false;
        var saved = await activities.SaveAsync(NativeUserActivity.Create(
            userId, Activity.Reading, input, accuracy: 100, fluency: 100));
        if (saved > 0)
        {
            pendingWrites.MarkPending(userId);
            return true;
        }
        _logger.LogWarning("Reading could not record a UserActivity row.");
        return false;
    }

    private async Task<NativeReadingState> CommandAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryBegin(out _))
                return State;
            if (_phase != NativePhase.Ready)
                return PublishState();
            await action();
            return Publish();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Clears the previous toast and refuses an exited or unowned session.</summary>
    private bool TryBegin(out string userId)
    {
        userId = string.Empty;
        if (_exited || _launch is null)
            return false;
        if (!owner.IsActive(_launch.UserId))
        {
            Refuse();
            return false;
        }
        userId = _launch.UserId;
        lock (_sync)
            _notice = null;
        return true;
    }

    private NativeReadingState PublishState()
    {
        Publish();
        return State;
    }

    private void RebuildTokens()
    {
        var byTerm = new Dictionary<string, VocabularyWord>(StringComparer.OrdinalIgnoreCase);
        // A passage word is a resource word's when it equals that word's term without the white
        // space the term may be stored with (a line break after it, a space before it): keyed by
        // the stored term, such a word was never marked and its tap went to the lookup
        // (issue 482). A word stored clean keeps the token it had; one stored with white space
        // takes only a token no other word has. The stored word is not changed.
        foreach (var word in _vocabulary)
        {
            var term = NativeShownTerm.Of(word.TargetLanguageTerm);
            if (term.Length == 0)
                continue;
            if (term.Length == word.TargetLanguageTerm!.Length)
                byTerm[term] = word;
            else
                byTerm.TryAdd(term, word);
        }
        var id = 0;
        var owned = new HashSet<string>(StringComparer.Ordinal);
        var sentences = ImmutableArray.CreateBuilder<NativeReadingSentence>(_sentenceTexts.Count);
        var lead = new StringBuilder();
        var block = -1;
        for (var index = 0; index < _sentenceTexts.Count; index++)
        {
            var place = _layout.Sentences[index];
            var tokens = ImmutableArray.CreateBuilder<NativeReadingToken>();
            // The section titles and the speaker's name that lead this sentence, as one marker.
            while (block < place.Block)
            {
                var entry = _layout.Blocks[++block];
                if (entry.Kind == NativeReadingBlockKind.Section)
                    lead.Append(entry.Label).Append(' ');
                else if (entry.Kind == NativeReadingBlockKind.Dialogue)
                    lead.Append(entry.Label).Append(": ");
            }
            if (lead.Length > 0)
            {
                tokens.Add(new(id++, index, lead.ToString(), false, false, false, null, IsMarker: true));
                lead.Clear();
            }
            foreach (var text in Tokenize(_sentenceTexts[index]))
            {
                var isWord = !string.IsNullOrWhiteSpace(text) && text.Any(char.IsLetterOrDigit);
                var vocabulary = isWord && byTerm.TryGetValue(text.Trim(), out var word) ? word : null;
                if (vocabulary is not null)
                    owned.Add(vocabulary.Id);
                tokens.Add(new(id++, index, text, isWord, vocabulary is not null,
                    vocabulary is not null && _focusIds.Contains(vocabulary.Id), vocabulary?.Id));
            }
            sentences.Add(new(index, _sentenceTexts[index], tokens.ToImmutable(), place.Block, place.Unit));
        }
        _sentences = sentences.ToImmutable();
        _vocabularyWordCount = owned.Count;
        _blocksStale = true;
    }

    /// <summary>Source InteractiveText.TokenizeSentence: word runs (letters, digits, apostrophes) and the text between them.</summary>
    public static List<string> Tokenize(string sentence)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inWord = false;
        foreach (var c in sentence)
        {
            var isWordChar = char.IsLetterOrDigit(c) || c == '\'' || c == '’';
            if (isWordChar != inWord && current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
            inWord = isWordChar;
            current.Append(c);
        }
        if (current.Length > 0)
            tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>
    /// BCP 47 tag the passage is spoken in by VoiceOver, from the resource's
    /// language name; null keeps the system language.
    /// </summary>
    public static string? SpeechLanguageTag(string? language) => language?.Trim() switch
    {
        "English" => "en-US",
        "Korean" => "ko-KR",
        "French" => "fr-FR",
        "German" => "de-DE",
        "Spanish" => "es-ES",
        "Japanese" => "ja-JP",
        "Chinese" => "zh-CN",
        _ => null
    };

    /// <summary>
    /// The language VoiceOver speaks the passage in. Hangul is written only in
    /// Korean, so a Hangul passage is Korean even when its resource language
    /// is mislabeled (the Reading audio voice is Korean as well); otherwise the
    /// resource language decides.
    /// </summary>
    public static string? PassageLanguageTag(string? resourceLanguage, string? passage)
    {
        if (!string.IsNullOrEmpty(passage) && passage.Any(character => character is >= '\uAC00' and <= '\uD7A3'))
            return "ko-KR";
        return SpeechLanguageTag(resourceLanguage);
    }

    public static string FormatTime(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            seconds = 0;
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    private static int ClampFontSize(int size)
    {
        size = Math.Clamp(size, MinimumFontSize, MaximumFontSize);
        return size - (size - MinimumFontSize) % 2;
    }

    private void SetPhase(NativePhase phase, string? errorKey = null)
    {
        lock (_sync)
        {
            _phase = phase;
            _errorKey = errorKey;
        }
        Publish();
    }

    private NativeReadingState Refuse()
    {
        lock (_sync)
        {
            _lookup++;
            _audio?.Stop();
            _playing = false;
            _panel = null;
            _phase = NativePhase.Blocked;
            _errorKey = NativeReadingText.Unavailable;
        }
        return Publish();
    }

    private NativeReadingState Publish()
    {
        NativeReadingState state;
        lock (_sync)
        {
            // "In this text" gains its translation when the learner asks for that line's.
            var panel = _panel is { ContextSentence: >= 0 } shown
                && shown.ContextSentence < _sentenceTranslations.Length
                && _sentenceTranslations[shown.ContextSentence] is { } translated
                    ? shown with { ContextTranslation = translated } : _panel;
            _state = new(
                _phase, _destination, _resource?.Title, _sentences, _current,
                _generating, _audioStatusKey, _audioStatusDetail, _audioProgress,
                _audioLoaded, _playing, _time, _duration, _fontSize, _speed,
                panel, _notice, _errorKey,
                _launch is not null && pendingWrites.IsPending(_launch.UserId),
                _passageLanguageTag ??= PassageLanguageTag(_resource?.Language, _resource?.Transcript),
                Blocks(), _betweenUnits ? -1 : _unit, _layout.Units.Length, _mode,
                _translatable > 0 && _visibleTranslations.Count == _translatable,
                LanguageCode(_nativeLanguage), _resource?.MediaType, _vocabularyWordCount,
                [.. _recentLookups.Select(entry => new NativeReadingLookup(entry.Word, entry.Definition))],
                _unit);
            state = State;
        }
        // Once Back has begun, background audio and lookups publish nothing;
        // only Back's own destination state reaches the screen.
        if (_exit.HasBegun && state.Destination != NativeDestination.TodaysPlan)
            return state;
        StateChanged?.Invoke(state);
        return state;
    }

    public void Dispose()
    {
        TimestampedAudioManager? audio;
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            audio = _audio;
            _audio = null;
        }
        _exit.Complete();
        _lifetime.Cancel();

        if (audio is not null)
        {
            audio.ProgressUpdated -= OnProgressUpdated;
            audio.PlaybackEnded -= OnPlaybackEnded;
            audio.Stop();
            audio.Dispose();
        }
        timer.Dispose();
    }
}
