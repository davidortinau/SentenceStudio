using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Theme;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Theme;

namespace SentenceStudio.Native.Features.Settings;

internal static class SettingsOwnerAccess
{
    internal const string FixtureBundleId =
        "com.simplyprofound.sentencestudio.native.fixture";

    internal static string? Resolve(
        NativeAuthState auth, bool preview, bool debugBuild, string? bundleId,
        Func<string?> validatedPreviewOwner, DeviceUserScopeProvider scope,
        IPreferencesService preferences, ILogger logger)
    {
        string? owner = null;
        if (preview)
        {
#if DEBUG
            if (debugBuild && bundleId == FixtureBundleId)
            {
                try
                {
                    owner = validatedPreviewOwner();
                }
                catch (Exception ex) when (ex is InvalidOperationException
                    or ArgumentException)
                {
                    logger.LogWarning(ex,
                        "Settings refused invalid Debug fixture metadata.");
                }
            }
#endif
        }
        else if (auth is {
            Phase: NativePhase.Ready,
            Destination: NativeDestination.Dashboard,
            UserId: { Length: > 0 } authenticated
        })
            owner = authenticated;

        var stamp = scope.CaptureStamp();
        if (string.IsNullOrWhiteSpace(owner)
            || stamp.PublishedOwner != owner || !scope.IsCurrent(stamp)
            || !scope.TryGetUserProfileId(out var active)
            || !string.Equals(active, owner, StringComparison.Ordinal)
            || !HasPersistedOwner(preferences, owner, logger))
        {
            logger.LogWarning(
                "Settings navigation refused an absent or untrusted owner.");
            return null;
        }
        return owner;
    }

    private static bool HasPersistedOwner(
        IPreferencesService preferences, string owner, ILogger logger)
    {
        try
        {
            return preferences.Get(UserProfileRepository.ActiveProfileIdKey,
                string.Empty) == owner;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Settings navigation could not read the local owner.");
            return false;
        }
    }
}

internal sealed record SettingsState(
    bool IsOpen, bool OwnerBlocked, QuizSettingsDraft? Quiz,
    bool VoiceLoading, string? VoiceErrorKey, string? FeedbackKey,
    SettingsFeedbackPlace FeedbackPlace = SettingsFeedbackPlace.Save,
    NativeMessage? Notice = null)
{
    /// <summary>Whether the page draws its feedback message in that section.</summary>
    internal bool HasFeedbackAt(SettingsFeedbackPlace place) =>
        FeedbackKey is not null && FeedbackPlace == place;
}

internal sealed class SettingsCoordinator : IDisposable
{
    private readonly object _gate = new();
    private readonly DeviceUserScopeProvider _scope;
    private readonly IPreferencesService _preferences;
    private readonly NativeQuizSettings _quiz;
    private readonly ILogger<SettingsCoordinator> _logger;
    private readonly bool _allowVoiceDiscovery;
    private string? _owner;
    private DeviceUserScopeProvider.ScopeStamp _stamp;
    private QuizSettingsDraft? _draft;
    private string? _feedbackKey;
    // The section of the control that started the store, so its message is drawn beside it.
    private SettingsFeedbackPlace _feedbackPlace = SettingsFeedbackPlace.Save;
    // A store that did not do what the learner asked is also said over the page's top: the row
    // beside the control can be below the screen's edge at large text sizes (issue 615).
    private NativeMessage? _notice;
    private string? _voiceErrorKey;
    private bool _voiceLoading;
    // The last store of the draft did not take: the page shows what the store does not hold.
    // Its notice stays until a store succeeds; only then may something else clear it.
    private bool _unsaved;
    private bool _open;
    private bool _blocked;
    private bool _disposed;
    private long _voiceGeneration;
    private int _viewVersion;

    internal SettingsCoordinator(
        DeviceUserScopeProvider scope, IPreferencesService preferences,
        NativeQuizSettings quiz, ILogger<SettingsCoordinator> logger,
        bool allowVoiceDiscovery = true)
    {
        _scope = scope;
        _preferences = preferences;
        _quiz = quiz;
        _logger = logger;
        _allowVoiceDiscovery = allowVoiceDiscovery;
    }

    internal event Action? Changed;
    internal bool IsOpen
    {
        get { lock (_gate) return _open; }
    }
    internal int ViewVersion
    {
        get { lock (_gate) return _viewVersion; }
    }
    internal SettingsState State
    {
        get
        {
            SettingsState state;
            bool revoked;
            lock (_gate)
            {
                revoked = RevokeIfStaleLocked();
                state = new(_open, _blocked, _draft, _voiceLoading,
                    _voiceErrorKey, _feedbackKey, _feedbackPlace, _notice);
            }
            if (revoked)
                Changed?.Invoke();
            return state;
        }
    }

    internal bool Open(string? expectedOwner)
    {
        lock (_gate)
        {
            if (_disposed || _open)
                return false;
        }
        if (string.IsNullOrWhiteSpace(expectedOwner)
            || !_scope.TryGetUserProfileId(out var active)
            || !string.Equals(expectedOwner, active, StringComparison.Ordinal))
        {
            _logger.LogWarning(
                "Settings refused an absent or untrusted owner.");
            return false;
        }
        var stamp = _scope.CaptureStamp();
        if (stamp.PublishedOwner != expectedOwner || !_scope.IsCurrent(stamp))
        {
            _logger.LogWarning("Settings refused a changed owner.");
            return false;
        }
        NativeQuizSettingsState? current;
        try
        {
            current = _quiz.Read(expectedOwner);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Owned Settings could not be read.");
            return false;
        }
        if (current is null)
        {
            _logger.LogWarning(
                "Settings refused an untrusted persisted owner.");
            return false;
        }
        lock (_gate)
        {
            if (_disposed || _open || !_scope.IsCurrent(stamp)
                || !_scope.TryGetUserProfileId(out active)
                || active != expectedOwner
                || !HasPersistedOwner(expectedOwner))
                return false;
            _owner = expectedOwner;
            _stamp = stamp;
            _draft = QuizSettingsDraft.FromState(current);
            _voiceLoading = _allowVoiceDiscovery;
            _voiceErrorKey = _allowVoiceDiscovery
                ? null : "NativeSettings_VoicesRequireSignIn";
            _open = true;
            _blocked = false;
            ++_viewVersion;
            _scope.ScopeChanged += OnScopeChanged;
        }
        OnScopeChanged();
        lock (_gate)
            return _open && !_blocked;
    }

    internal bool Edit(Func<QuizSettingsDraft, QuizSettingsDraft> change)
    {
        bool revoked;
        bool updated;
        bool notify = false;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            updated = !revoked && _draft is not null
                && IsCurrentOwnerLocked();
            if (updated)
            {
                var before = _draft!;
                _draft = change(before);
                var place = SettingsFeedbackPlacement.ForEdit(before, _draft);
                if (_feedbackKey is not null)
                {
                    _feedbackKey = null;
                    ++_viewVersion;
                    notify = true;
                }
                // A setting is stored as it is changed (issue 581): a switch that shows off
                // while the quiz still reads on is the fault. A change that leaves the draft
                // as it was (a slider reporting the same step) writes nothing, unless the
                // last store failed: then it is the retry, and the failure is said again
                // if it fails again.
                if ((_draft != before || _unsaved)
                    && SaveDraftLocked(confirm: false, place ?? _feedbackPlace))
                    notify = true;
            }
        }
        if (revoked || notify)
            Changed?.Invoke();
        return updated;
    }

    internal string? SelectVoiceLanguage(string language)
    {
        if (!NativeQuizSettings.Languages.Contains(language))
            return null;
        bool revoked;
        bool notifyError = false;
        string? owner = null;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            if (!revoked && _draft is not null && IsCurrentOwnerLocked())
            {
                try
                {
                    var current = _quiz.Read(_owner!, language);
                    if (current is not null)
                    {
                        owner = _owner;
                        _draft = _draft with {
                            VoiceLanguage = language, VoiceId = current.VoiceId,
                            VoiceOptions = []
                        };
                        _voiceErrorKey = _allowVoiceDiscovery
                            ? null : "NativeSettings_VoicesRequireSignIn";
                        if (!_unsaved)
                            _feedbackKey = null;
                        _voiceLoading = _allowVoiceDiscovery;
                        ++_voiceGeneration;
                        ++_viewVersion;
                    }
                    else
                        revoked = RevokeIfStaleLocked();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Owned voice choice could not be read.");
                    if (IsCurrentOwnerLocked())
                    {
                        _voiceErrorKey = NativeText.ConnectionError;
                        _voiceLoading = false;
                        ++_viewVersion;
                        notifyError = true;
                    }
                    else
                        revoked = RevokeIfStaleLocked();
                }
            }
        }
        if (revoked || owner is not null || notifyError)
            Changed?.Invoke();
        return owner;
    }

    internal async Task LoadVoicesAsync(
        string owner, string language, CancellationToken cancellationToken)
    {
        DeviceUserScopeProvider.ScopeStamp stamp;
        long generation;
        bool revoked;
        bool loadingStarted = false;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            if (revoked || !IsCurrentOwnerLocked()
                || _owner != owner || _draft?.VoiceLanguage != language)
            {
                stamp = default;
                generation = 0;
            }
            else
            {
                stamp = _stamp;
                generation = ++_voiceGeneration;
                if (_allowVoiceDiscovery && !_voiceLoading)
                {
                    _voiceLoading = true;
                    ++_viewVersion;
                    loadingStarted = true;
                }
            }
        }
        if (revoked || loadingStarted)
            Changed?.Invoke();
        if (generation == 0)
            return;

        NativeQuizSettingsState? result = null;
        try
        {
            result = _allowVoiceDiscovery
                ? await _quiz.GetAsync(owner, language, cancellationToken)
                : _quiz.Read(owner, language);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Native voice options could not be loaded.");
        }

        bool changed;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && generation == _voiceGeneration
                && _stamp == stamp && IsCurrentOwnerLocked()
                && _owner == owner && _draft?.VoiceLanguage == language)
            {
                if (result is not null)
                {
                    var voiceId = result.VoiceOptions.Any(option =>
                        option.Id == _draft.VoiceId)
                        ? _draft.VoiceId
                        : result.VoiceOptions.IsDefaultOrEmpty
                            ? result.VoiceId : result.VoiceOptions[0].Id;
                    // A replaced voice makes "saved" untrue. It says nothing about a
                    // store that failed (a change is stored while the voices load).
                    if (voiceId != _draft.VoiceId && !_unsaved)
                        _feedbackKey = null;
                    _draft = _draft with {
                        VoiceId = voiceId,
                        VoiceOptions = result.VoiceOptions
                    };
                }
                _voiceErrorKey = result is null
                    ? NativeText.ConnectionError
                    : _allowVoiceDiscovery
                        ? result.ErrorKey
                        : "NativeSettings_VoicesRequireSignIn";
                _voiceLoading = false;
                ++_viewVersion;
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke();
    }

    /// <summary>
    /// Saves the device appearance for the current owner through the head's own
    /// appearance writer (iOS ThemeAppearance, Android DevicePreferencesThemeStore);
    /// both write the same <see cref="DevicePreferencesThemeStore.AppearanceKey"/> token.
    /// </summary>
    internal TAppearance? SaveAppearance<TAppearance>(
        AppearanceSelection selection,
        Func<IPreferencesService, AppearanceSelection, TAppearance> save)
        where TAppearance : class
    {
        bool changed;
        TAppearance? saved = null;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && IsCurrentOwnerLocked())
            {
                try
                {
                    var next = save(_preferences, selection);
                    if (IsCurrentOwnerLocked()
                        && _preferences.Get(DevicePreferencesThemeStore.AppearanceKey,
                            string.Empty) == selection.ToToken())
                        saved = next;
                    else if (IsCurrentOwnerLocked())
                    {
                        _feedbackKey = NativeText.SaveFailed;
                        ++_viewVersion;
                        changed = true;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Owned appearance preference could not be saved.");
                    if (IsCurrentOwnerLocked())
                    {
                        _feedbackKey = NativeText.SaveFailed;
                        ++_viewVersion;
                        changed = true;
                    }
                }
            }
        }
        if (changed)
            Changed?.Invoke();
        return saved;
    }

    /// <summary>
    /// Save Preferences: stores the draft and confirms it. Every change is already stored as
    /// it is made (<see cref="Edit"/>); this also stores the voice the list chose.
    /// </summary>
    internal void SaveQuiz()
    {
        bool changed;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && !_voiceLoading && _draft is not null
                && IsCurrentOwnerLocked())
                changed = SaveDraftLocked(confirm: true, SettingsFeedbackPlace.Save);
        }
        if (changed)
            Changed?.Invoke();
    }

    /// <summary>
    /// Stores the draft for the current owner. <paramref name="confirm"/> is Save Preferences:
    /// it says that the preferences were saved. A change stored as it is made says nothing
    /// when it worked, and shows only a failure or the restored text prompt. Returns whether
    /// what the page shows changed.
    /// </summary>
    private bool SaveDraftLocked(bool confirm, SettingsFeedbackPlace place)
    {
        var owner = _owner!;
        var original = _draft!;
        var draft = original.WithValidModalities();
        NativeQuizSettingsState? saved = null;
        try
        {
            // While the voices load, the list may still replace the draft's voice: the
            // other settings are stored and the stored voice stays as it is.
            saved = !_voiceLoading
                ? _quiz.Save(owner, draft.ToState(), _stamp)
                : _quiz.Read(owner, draft.VoiceLanguage) is { } stored
                    ? _quiz.Save(owner,
                        draft.ToState() with { VoiceId = stored.VoiceId }, _stamp)
                    : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Owned quiz preferences could not be saved.");
        }
        if (!IsCurrentOwnerLocked())
            return RevokeIfStaleLocked();
        _unsaved = saved is not { ErrorKey: null };
        if (!_unsaved)
        {
            var textRestored = draft.TextPrompt != original.TextPrompt;
            _draft = QuizSettingsDraft.FromState(saved) with {
                VoiceId = original.VoiceId,
                VoiceOptions = original.VoiceOptions
            };
            _notice = textRestored ? NativeMessage.Warning("Settings_ModalityRequired") : null;
            if (!confirm && !textRestored)
                return false;
            _feedbackKey = textRestored
                ? "Settings_ModalityRequired"
                : "Settings_PreferencesSaved";
        }
        else
        {
            _feedbackKey = saved?.ErrorKey == NativeText.QuizUnavailable
                ? NativeText.SaveFailed
                : saved?.ErrorKey ?? NativeText.SaveFailed;
            _notice = NativeMessage.Error(_feedbackKey);
        }
        _feedbackPlace = place;
        ++_viewVersion;
        return true;
    }

    /// <summary>The notice over the page's top was closed or timed out.</summary>
    internal void DismissNotice(long id)
    {
        lock (_gate)
        {
            if (_notice?.Id != id)
                return;
            _notice = null;
            ++_viewVersion;
        }
        Changed?.Invoke();
    }

    internal void Close()
    {
        lock (_gate)
            CloseLocked();
    }

    private void CloseLocked()
    {
        if (_open)
            _scope.ScopeChanged -= OnScopeChanged;
        _open = false;
        _owner = null;
        _stamp = default;
        _draft = null;
        _feedbackKey = null;
        _notice = null;
        _unsaved = false;
        _voiceErrorKey = null;
        _voiceLoading = false;
        _blocked = false;
        ++_voiceGeneration;
        ++_viewVersion;
    }

    private bool IsCurrentOwnerLocked()
    {
        if (_disposed || !_open || _blocked || _owner is null
            || _stamp.PublishedOwner != _owner
            || !_scope.IsCurrent(_stamp)
            || !_scope.TryGetUserProfileId(out var active)
            || active != _owner)
            return false;
        return HasPersistedOwner(_owner);
    }

    private bool HasPersistedOwner(string owner)
    {
        try
        {
            return _preferences.Get(UserProfileRepository.ActiveProfileIdKey,
                string.Empty) == owner;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Settings owner preference could not be read.");
            return false;
        }
    }

    private void OnScopeChanged()
    {
        bool revoked;
        lock (_gate)
            revoked = RevokeIfStaleLocked();
        if (revoked)
            Changed?.Invoke();
    }

    private bool RevokeIfStaleLocked()
    {
        if (!_open || _disposed || _blocked || IsCurrentOwnerLocked())
            return false;
        _logger.LogWarning(
            "Settings draft discarded after owner scope changed.");
        _owner = null;
        _stamp = default;
        _draft = null;
        _feedbackKey = null;
        _notice = null;
        _unsaved = false;
        _voiceErrorKey = null;
        _voiceLoading = false;
        _blocked = true;
        ++_voiceGeneration;
        ++_viewVersion;
        return true;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            CloseLocked();
            _disposed = true;
            Changed = null;
        }
    }
}
