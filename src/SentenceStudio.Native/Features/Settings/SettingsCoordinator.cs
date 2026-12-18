using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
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

/// <summary>
/// What the Voice and Quiz page shows. <paramref name="Quiz"/> holds the quiz settings in
/// effect for <see cref="Scope"/> and the voice of one language; a change the learner made
/// shows while it is being stored, and what is stored shows once it ended.
/// </summary>
internal sealed record SettingsState(
    bool IsOpen, bool OwnerBlocked, QuizSettingsDraft? Quiz,
    bool VoiceLoading, string? VoiceErrorKey, string? FeedbackKey,
    SettingsFeedbackPlace FeedbackPlace = SettingsFeedbackPlace.Save,
    NativeMessage? Notice = null)
{
    /// <summary>
    /// The learner's settings the page is drawn from; null while they are being read or when
    /// they could not be. <see cref="Quiz"/> is then what this device holds, and no change is
    /// taken.
    /// </summary>
    internal LearnerSettingsOverview? Overview { get; init; }

    /// <summary>The study language the page shows; null is All languages.</summary>
    internal string? Scope { get; init; }

    /// <summary>The learner's settings are being read.</summary>
    internal bool IsLoading { get; init; }

    /// <summary>The learner's settings could not be read.</summary>
    internal bool LoadFailed { get; init; }

    /// <summary>Whether the page draws its feedback message in that section.</summary>
    internal bool HasFeedbackAt(SettingsFeedbackPlace place) =>
        FeedbackKey is not null && FeedbackPlace == place;
}

/// <summary>
/// The Voice and Quiz page, and the appearance pages' save, on the native heads. The quiz
/// settings and the voices are the learner's rows (docs/settings-by-language.md, "Quiz and
/// voice"): the page shows them for the scope of <see cref="LanguageSettingsCoordinator"/>, the
/// picker it shares with the Settings list, and every change goes through that coordinator, one
/// at a time. A head draws <see cref="State"/> on this coordinator's <see cref="Changed"/> and
/// on the language coordinator's.
/// </summary>
internal sealed class SettingsCoordinator : IDisposable
{
    private const string SavedKey = "Settings_PreferencesSaved";
    private const string ModalityRequiredKey = "Settings_ModalityRequired";
    private const string VoicesRequireSignInKey = "NativeSettings_VoicesRequireSignIn";

    private enum RequestKind { Set, Reset, Voice, Confirm }

    /// <summary>
    /// One thing the learner asked for. <paramref name="Scope"/> is the scope it was asked in;
    /// <paramref name="Place"/> the section of its control, where a failure is said.
    /// </summary>
    private sealed record Request(
        RequestKind Kind, string Name, string? Value, string? Scope, string? VoiceLanguage,
        SettingsFeedbackPlace Place);

    private readonly object _gate = new();
    private readonly DeviceUserScopeProvider _scope;
    private readonly IPreferencesService _preferences;
    private readonly NativeQuizSettings _quiz;
    private readonly LanguageSettingsCoordinator? _language;
    private readonly ILogger<SettingsCoordinator> _logger;
    private readonly bool _allowVoiceDiscovery;
    private string? _owner;
    private DeviceUserScopeProvider.ScopeStamp _stamp;
    private string? _feedbackKey;
    // The section of the control that started the store, so its message is drawn beside it.
    private SettingsFeedbackPlace _feedbackPlace = SettingsFeedbackPlace.Save;
    // A store that did not do what the learner asked is also said over the page's top: the row
    // beside the control can be below the screen's edge at large text sizes (issue 615).
    private NativeMessage? _notice;
    // The notice says a change was not stored: it stays until one is, or until it is closed.
    private bool _noticeIsFailure;
    // In All languages, the language whose voice the learner is choosing; null follows the
    // language being studied.
    private string? _voiceLanguage;
    // The language the voices held were offered for, and the one being asked about now.
    private string? _voicesFor;
    private string? _voicesLoadingFor;
    private ImmutableArray<NativeQuizVoiceOption> _voiceOptions = [];
    private string? _voiceErrorKey;
    // The page was opened: from then the voices follow the language shown.
    private bool _voicesWanted;
    private CancellationTokenSource? _voiceLifetime;
    private long _voiceGeneration;
    // Asked for and not yet stored, in order, one per setting: the latest request for a setting
    // replaces an earlier one that is still waiting (a slider reports every step of a drag).
    private readonly List<Request> _requests = [];
    private Request? _storing;
    private bool _pumping;
    private Task _pump = Task.CompletedTask;
    private bool _open;
    private bool _blocked;
    private bool _disposed;
    private int _viewVersion;

    /// <param name="languageSettings">
    /// The owner's settings by language and their scope. Without it (a Debug preview that has
    /// no profile) the page shows what the device holds and takes no change.
    /// </param>
    internal SettingsCoordinator(
        DeviceUserScopeProvider scope, IPreferencesService preferences,
        NativeQuizSettings quiz, ILogger<SettingsCoordinator> logger,
        LanguageSettingsCoordinator? languageSettings, bool allowVoiceDiscovery = true)
    {
        _scope = scope;
        _preferences = preferences;
        _quiz = quiz;
        _language = languageSettings;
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
            var language = _language?.State;
            SettingsState state;
            bool revoked;
            lock (_gate)
            {
                revoked = RevokeIfStaleLocked();
                var ready = IsReady(language);
                state = new(_open, _blocked, DraftLocked(language), VoiceLoadingLocked(language),
                    VoiceErrorLocked(language), _feedbackKey, _feedbackPlace, _notice)
                {
                    Overview = ready ? language!.Overview : null,
                    Scope = ready ? language!.Scope : null,
                    IsLoading = language is { Phase: LanguageSettingsPhase.Loading or LanguageSettingsPhase.Closed },
                    LoadFailed = language is { Phase: LanguageSettingsPhase.LoadError },
                };
            }
            if (revoked)
                Changed?.Invoke();
            return state;
        }
    }

    /// <summary>Ends when every change asked for so far has been stored or refused.</summary>
    internal async Task WhenStoredAsync()
    {
        while (true)
        {
            Task pump;
            lock (_gate)
            {
                if (!_pumping && _requests.Count == 0)
                    return;
                pump = _pump;
            }
            await pump;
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
            _voiceLifetime = new();
            _open = true;
            _blocked = false;
            ++_viewVersion;
            _scope.ScopeChanged += OnScopeChanged;
            if (_language is not null)
                _language.Changed += OnLanguageChanged;
        }
        OnScopeChanged();
        lock (_gate)
            return _open && !_blocked;
    }

    /// <summary>
    /// A change the learner made on the page, as the page after it. Each setting that differs
    /// from what is shown is stored, in turn; what is shown again stores nothing. False when
    /// there is no page to change.
    /// </summary>
    internal bool Edit(Func<QuizSettingsDraft, QuizSettingsDraft> change)
    {
        var language = _language?.State;
        bool revoked;
        var updated = false;
        var notify = false;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            if (!revoked && IsCurrentOwnerLocked() && DraftLocked(language) is { } before)
            {
                updated = true;
                var asked = change(before);
                var after = asked.WithValidModalities();
                // A question needs something to show: the written prompt stays on.
                var restored = after.TextPrompt != asked.TextPrompt;
                var place = SettingsFeedbackPlacement.ForEdit(before, asked) ?? _feedbackPlace;
                var requests = RequestsLocked(before, after, language, place);
                // A change that asks for what is shown changes nothing, and what the page
                // says about the last store stays.
                if (requests.Count > 0 || restored)
                {
                    _feedbackKey = null;
                    if (!_noticeIsFailure)
                        _notice = null;
                    if (restored)
                    {
                        // The page says why the switch did not move.
                        _feedbackKey = ModalityRequiredKey;
                        _feedbackPlace = place;
                        _notice = NativeMessage.Warning(ModalityRequiredKey);
                        _noticeIsFailure = false;
                    }
                    if (requests.Count > 0)
                    {
                        if (IsReady(language))
                            EnqueueLocked(requests);
                        else
                            FailLocked(place);
                    }
                    ++_viewVersion;
                    notify = true;
                }
            }
        }
        if (revoked || notify)
            Changed?.Invoke();
        return updated;
    }

    /// <summary>
    /// "Reset to All languages" under a quiz setting: takes the value the language shown holds
    /// for itself away. False where there is none: in All languages, and for a setting the
    /// language does not hold itself.
    /// </summary>
    internal bool Reset(string name)
    {
        if (!LearnerSettings.QuizNames.Contains(name))
            return false;
        var language = _language?.State;
        bool revoked;
        var taken = false;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            if (!revoked && IsCurrentOwnerLocked() && IsReady(language) && language!.Scope is { } scope
                && language.Overview!.Own.Own(scope, name) is not null)
            {
                taken = true;
                _feedbackKey = null;
                EnqueueLocked([new(RequestKind.Reset, name, null, scope, null,
                    SettingsFeedbackPlacement.ForSetting(name))]);
                ++_viewVersion;
            }
        }
        if (revoked || taken)
            Changed?.Invoke();
        return taken;
    }

    /// <summary>
    /// In All languages: the language whose voice the page shows. Returns the owner whose
    /// voices the head then loads (<see cref="LoadVoicesAsync(string, string, CancellationToken)"/>);
    /// null when it was not taken. A language shown by itself has its own voice only.
    /// </summary>
    internal string? SelectVoiceLanguage(string language)
    {
        if (!NativeQuizSettings.Languages.Contains(language))
            return null;
        var settings = _language?.State;
        bool revoked;
        string? owner = null;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            if (!revoked && IsCurrentOwnerLocked() && settings?.Scope is null)
            {
                owner = _owner;
                _voiceLanguage = language;
                if (_feedbackKey == SavedKey)
                    _feedbackKey = null;
                ++_voiceGeneration;
                ++_viewVersion;
            }
        }
        if (revoked || owner is not null)
            Changed?.Invoke();
        return owner;
    }

    /// <summary>
    /// Loads the voices of the language the page shows now, unless they are the ones held or
    /// are being loaded. A head calls it when the page opens; after that the voices follow the
    /// scope and the voice language by themselves.
    /// </summary>
    internal Task LoadVoicesAsync(CancellationToken cancellationToken)
    {
        var settings = _language?.State;
        string? owner;
        string? language;
        lock (_gate)
        {
            if (RevokeIfStaleLocked() || !IsCurrentOwnerLocked())
                return Task.CompletedTask;
            owner = _owner;
            language = VoiceLanguageLocked(settings);
            _voicesWanted = true;
            if (language is null || _voicesFor == language || _voicesLoadingFor == language)
                return Task.CompletedTask;
        }
        return LoadVoicesAsync(owner!, language, cancellationToken);
    }

    internal async Task LoadVoicesAsync(
        string owner, string language, CancellationToken cancellationToken)
    {
        var settings = _language?.State;
        DeviceUserScopeProvider.ScopeStamp stamp;
        long generation;
        bool revoked;
        lock (_gate)
        {
            revoked = RevokeIfStaleLocked();
            var current = !revoked && IsCurrentOwnerLocked() && _owner == owner;
            // From the first request the voices follow the language shown.
            _voicesWanted |= current;
            if (!current || VoiceLanguageLocked(settings) != language)
            {
                stamp = default;
                generation = 0;
            }
            else
            {
                stamp = _stamp;
                generation = ++_voiceGeneration;
                _voicesLoadingFor = language;
                // The list held is asked for again: the page shows that it is loading.
                if (_voicesFor == language)
                    _voicesFor = null;
                ++_viewVersion;
            }
        }
        if (revoked || generation != 0)
            Changed?.Invoke();
        if (generation == 0)
            return;

        NativeQuizSettingsState? result = null;
        var cancelled = false;
        try
        {
            result = _allowVoiceDiscovery
                ? await _quiz.GetAsync(owner, language, cancellationToken)
                : _quiz.Read(owner, language);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Native voice options could not be loaded.");
        }

        settings = _language?.State;
        bool changed;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && generation == _voiceGeneration
                && _stamp == stamp && IsCurrentOwnerLocked() && _owner == owner)
            {
                _voicesLoadingFor = null;
                if (!cancelled && VoiceLanguageLocked(settings) == language)
                {
                    _voicesFor = language;
                    _voiceOptions = result?.VoiceOptions ?? [];
                    _voiceErrorKey = result is null ? NativeText.ConnectionError : result.ErrorKey;
                    // A voice the list replaced makes "saved" untrue until it is saved.
                    if (_feedbackKey == SavedKey && result is not null
                        && ShownVoice(result.VoiceId, _voiceOptions) != result.VoiceId)
                        _feedbackKey = null;
                }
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
    /// Save Preferences. Every change is already stored as it is made (<see cref="Edit"/>);
    /// this stores the voice the list chose when the device's voice is not offered, copies the
    /// learner's settings onto the device again, and then says that the preferences are saved.
    /// </summary>
    internal void SaveQuiz()
    {
        var language = _language?.State;
        bool changed;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && IsCurrentOwnerLocked() && !VoiceLoadingLocked(language)
                && DraftLocked(language) is { } draft)
            {
                _feedbackKey = null;
                if (!IsReady(language))
                {
                    FailLocked(SettingsFeedbackPlace.Save);
                }
                else
                {
                    var requests = new List<Request>();
                    if (draft.VoiceLanguage.Length > 0 && draft.VoiceId.Length > 0
                        && _quiz.Read(_owner!, draft.VoiceLanguage)?.VoiceId != draft.VoiceId)
                        requests.Add(new(RequestKind.Voice, LearnerSettings.Voice, draft.VoiceId,
                            language!.Scope, draft.VoiceLanguage, SettingsFeedbackPlace.Save));
                    requests.Add(new(RequestKind.Confirm, string.Empty, null, language!.Scope, null,
                        SettingsFeedbackPlace.Save));
                    EnqueueLocked(requests);
                }
                ++_viewVersion;
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke();
    }

    /// <summary>The settings each differing value of the page asks for, in the order they are stored.</summary>
    private List<Request> RequestsLocked(
        QuizSettingsDraft before, QuizSettingsDraft after, LanguageSettingsState? language,
        SettingsFeedbackPlace place)
    {
        var requests = new List<Request>();
        var scope = language?.Scope;
        var was = before.ToQuiz();
        var now = after.ToQuiz();
        // The list has the written prompt first, so a prompt type that comes back on is stored
        // before the one that goes off.
        foreach (var name in LearnerSettings.QuizNames)
        {
            if (was.Stored(name) != now.Stored(name))
                requests.Add(new(RequestKind.Set, name, now.Stored(name), scope, null, place));
        }
        // While the voices load there is no list to have chosen from.
        if (after.VoiceId != before.VoiceId && after.VoiceLanguage == before.VoiceLanguage
            && before.VoiceLanguage.Length > 0 && !VoiceLoadingLocked(language))
            requests.Add(new(RequestKind.Voice, LearnerSettings.Voice, after.VoiceId, scope,
                before.VoiceLanguage, place));
        return requests;
    }

    private void EnqueueLocked(List<Request> requests)
    {
        foreach (var request in requests)
        {
            var waiting = request.Kind == RequestKind.Confirm
                ? _requests.FindIndex(queued => queued.Kind == RequestKind.Confirm)
                : _requests.FindIndex(queued => queued.Kind != RequestKind.Confirm && queued.Name == request.Name);
            if (waiting >= 0)
                _requests[waiting] = request;
            else
                _requests.Add(request);
        }
        if (_pumping)
            return;
        _pumping = true;
        var owner = _owner!;
        // Off the caller's thread: the control that changed is drawn at once.
        _pump = Task.Run(() => PumpAsync(owner));
        _pump.Observe(error => _logger.LogError(error, "A Voice and Quiz change could not be stored."));
    }

    /// <summary>One request at a time, until none waits.</summary>
    private async Task PumpAsync(string owner)
    {
        try
        {
            while (true)
            {
                Request request;
                lock (_gate)
                {
                    if (_requests.Count == 0 || !IsCurrentOwnerLocked() || _owner != owner)
                        return;
                    request = _requests[0];
                    _requests.RemoveAt(0);
                    _storing = request;
                }
                var stored = await StoreAsync(owner, request);
                lock (_gate)
                {
                    if (!IsCurrentOwnerLocked() || _owner != owner)
                        return;
                    _storing = null;
                    if (!stored)
                    {
                        // What was asked for after it is not stored either: the page shows what
                        // is stored, and says so beside the control that was changed.
                        _requests.Clear();
                        FailLocked(request.Place);
                    }
                    else
                    {
                        if (_noticeIsFailure)
                        {
                            _notice = null;
                            _noticeIsFailure = false;
                        }
                        if (request.Kind == RequestKind.Confirm)
                        {
                            _feedbackKey = SavedKey;
                            _feedbackPlace = SettingsFeedbackPlace.Save;
                            // "Saved" is said beside the button, not over the page.
                            _notice = null;
                        }
                    }
                    ++_viewVersion;
                }
                Changed?.Invoke();
            }
        }
        finally
        {
            lock (_gate)
            {
                _storing = null;
                _pumping = false;
                // A request that arrived as the loop ended gets its own pass.
                if (_requests.Count > 0 && IsCurrentOwnerLocked() && _owner == owner)
                    EnqueueLocked([]);
                else
                    _requests.Clear();
                ++_viewVersion;
            }
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Stores one request through the language coordinator. True when it is stored and on the
    /// device's preferences, or asked for what is stored already.
    /// </summary>
    private async Task<bool> StoreAsync(string owner, Request request)
    {
        if (_language is not { } language)
            return false;
        try
        {
            if (request.Kind == RequestKind.Confirm)
                return await language.ApplyToDeviceAsync()
                    && await Task.Run(() => DeviceHolds(owner, language.State.Overview));
            var shown = language.State;
            if (!IsReady(shown) || shown.Scope != request.Scope)
            {
                _logger.LogWarning("A Voice and Quiz change was not stored: the settings shown changed first.");
                return false;
            }
            var result = request.Kind switch
            {
                RequestKind.Set => await language.SetQuizAsync(request.Name, request.Value!),
                RequestKind.Reset => await language.ResetAsync(request.Name),
                _ => await language.SetVoiceAsync(request.VoiceLanguage!, request.Value),
            };
            if (!result.Saved)
                return result.AlreadyShown;
            // The quiz and the speech code read the device's preferences: a row they did not
            // take is not what the learner asked for. Read off the caller's thread, like the store.
            var stored = language.State.Overview;
            return await Task.Run(() => request.Kind == RequestKind.Voice
                ? _quiz.Read(owner, request.VoiceLanguage!)?.VoiceId == request.Value
                : DeviceHolds(owner, stored));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A Voice and Quiz change could not be stored.");
            return false;
        }
    }

    /// <summary>The device's preferences hold the quiz settings in effect for the language being studied.</summary>
    private bool DeviceHolds(string owner, LearnerSettingsOverview? stored) =>
        stored is not null && _quiz.Read(owner) is { } device
        && QuizSettingsDraft.FromState(device).ToQuiz()
            == LearnerQuizSettings.Resolve(stored.Own, stored.StudiedLanguage);

    private void FailLocked(SettingsFeedbackPlace place)
    {
        _feedbackKey = NativeText.SaveFailed;
        _feedbackPlace = place;
        _notice = NativeMessage.Error(NativeText.SaveFailed);
        _noticeIsFailure = true;
    }

    private static bool IsReady(LanguageSettingsState? language) =>
        language is { Phase: LanguageSettingsPhase.Ready, Overview: not null };

    /// <summary>
    /// The language whose voice the page shows: the language shown by itself, or in All
    /// languages the one the learner chose, opening on the language being studied. Null for a
    /// language the app offers no voices for.
    /// </summary>
    private string? VoiceLanguageLocked(LanguageSettingsState? language)
    {
        if (IsReady(language) && language!.Scope is { } scope)
            return NativeQuizSettings.Languages.Contains(scope) ? scope : null;
        if (_voiceLanguage is { } chosen)
            return chosen;
        var studied = language?.Overview?.StudiedLanguage;
        return studied is not null && NativeQuizSettings.Languages.Contains(studied)
            ? studied : NativeQuizSettings.Languages[0];
    }

    private bool VoiceLoadingLocked(LanguageSettingsState? language) =>
        _allowVoiceDiscovery && _open && !_blocked
        && VoiceLanguageLocked(language) is { } shown
        && (_voicesLoadingFor == shown || _voicesFor != shown);

    private string? VoiceErrorLocked(LanguageSettingsState? language) =>
        !_open || _blocked ? null
        : !_allowVoiceDiscovery ? VoicesRequireSignInKey
        : _voicesFor is not null && _voicesFor == VoiceLanguageLocked(language) ? _voiceErrorKey : null;

    /// <summary>The device's voice when it is offered (or nothing is); otherwise the first voice offered.</summary>
    private static string ShownVoice(string deviceVoice, ImmutableArray<NativeQuizVoiceOption> options) =>
        options.IsDefaultOrEmpty || options.Any(option => option.Id == deviceVoice)
            ? deviceVoice : options[0].Id;

    /// <summary>
    /// The page: the quiz settings in effect for the scope, from the learner's rows, with what
    /// was asked for and is not stored yet over them. Until the rows are read, what the device
    /// holds.
    /// </summary>
    private QuizSettingsDraft? DraftLocked(LanguageSettingsState? language)
    {
        if (!_open || _blocked || _owner is not { } owner)
            return null;
        var voiceLanguage = VoiceLanguageLocked(language);
        NativeQuizSettingsState? device;
        try
        {
            device = _quiz.Read(owner, voiceLanguage ?? NativeQuizSettings.Languages[0]);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Owned Settings could not be read.");
            return null;
        }
        if (device is null)
            return null;
        var options = voiceLanguage is not null && _voicesFor == voiceLanguage ? _voiceOptions : [];
        var voice = voiceLanguage is null ? string.Empty : ShownVoice(device.VoiceId, options);
        if (!IsReady(language))
            return QuizSettingsDraft.FromState(device) with
            {
                VoiceLanguage = voiceLanguage ?? string.Empty, VoiceId = voice, VoiceOptions = options,
            };

        var overview = language!.Overview!;
        var quiz = LearnerQuizSettings.Resolve(overview.Own, language.Scope);
        IEnumerable<Request> asked = _storing is null ? _requests : _requests.Prepend(_storing);
        foreach (var request in asked)
        {
            if (request.Kind == RequestKind.Voice)
            {
                if (request.VoiceLanguage == voiceLanguage && request.Value is { } chosen)
                    voice = chosen;
            }
            else if (request.Scope == language.Scope && request.Kind != RequestKind.Confirm)
            {
                quiz = With(quiz, request.Name, request.Value
                    ?? overview.Own.InEffect(LearnerSettings.AllLanguages, request.Name).Value);
            }
        }
        return QuizSettingsDraft.From(quiz, voiceLanguage ?? string.Empty, voice, options);
    }

    private static LearnerQuizSettings With(LearnerQuizSettings quiz, string name, string value)
    {
        bool Yes() => value == LearnerSettings.Yes;
        int Number() => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        return name switch
        {
            LearnerSettings.QuizDirection => quiz with { Direction = value },
            LearnerSettings.QuizAutoplayWord => quiz with { AutoplayWord = Yes() },
            LearnerSettings.QuizMnemonic => quiz with { ShowMnemonic = Yes() },
            LearnerSettings.QuizAdvanceMs => quiz with { AdvanceMs = Number() },
            LearnerSettings.QuizPromptText => quiz with { PromptText = Yes() },
            LearnerSettings.QuizPromptAudio => quiz with { PromptAudio = Yes() },
            LearnerSettings.QuizPromptPhoto => quiz with { PromptPhoto = Yes() },
            LearnerSettings.QuizChoicesHidden => quiz with { ChoicesHidden = Yes() },
            LearnerSettings.QuizChoicesRevealMs => quiz with { ChoicesRevealMs = Number() },
            LearnerSettings.ReferenceTranslationsHidden => quiz with { ReferenceTranslationsHidden = Yes() },
            _ => quiz,
        };
    }

    /// <summary>The notice over the page's top was closed or timed out.</summary>
    internal void DismissNotice(long id)
    {
        lock (_gate)
        {
            if (_notice?.Id != id)
                return;
            _notice = null;
            _noticeIsFailure = false;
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
        {
            _scope.ScopeChanged -= OnScopeChanged;
            if (_language is not null)
                _language.Changed -= OnLanguageChanged;
        }
        _open = false;
        _blocked = false;
        ClearLocked();
    }

    private void ClearLocked()
    {
        _owner = null;
        _stamp = default;
        _feedbackKey = null;
        _notice = null;
        _noticeIsFailure = false;
        _voiceLanguage = null;
        _voicesFor = null;
        _voicesLoadingFor = null;
        _voiceOptions = [];
        _voiceErrorKey = null;
        _voicesWanted = false;
        // Cancelled, not disposed: a voice request may still read the token as it ends.
        _voiceLifetime?.Cancel();
        _voiceLifetime = null;
        // A store still running belongs to the owner who left: it ends without showing anything.
        _requests.Clear();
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

    /// <summary>The scope moved, on this page's picker or the Settings list's: the voice shown is that language's.</summary>
    private void OnLanguageChanged()
    {
        CancellationToken lifetime;
        lock (_gate)
        {
            if (!_voicesWanted || _voiceLifetime is not { } source)
                return;
            lifetime = source.Token;
        }
        LoadVoicesAsync(lifetime).Observe(error =>
            _logger.LogWarning(error, "Native voice options could not follow the language shown."));
    }

    private bool RevokeIfStaleLocked()
    {
        if (!_open || _disposed || _blocked || IsCurrentOwnerLocked())
            return false;
        _logger.LogWarning(
            "Settings draft discarded after owner scope changed.");
        ClearLocked();
        _blocked = true;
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
