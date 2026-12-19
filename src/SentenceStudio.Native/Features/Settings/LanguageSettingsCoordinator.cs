using System.Globalization;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Features.Settings;

/// <summary>The automation IDs of Settings by language, the same on every native head.</summary>
public static class NativeLanguageSettingsAccess
{
    public const string Scope = "native.settings.language.scope";
    public const string ScopeHint = "native.settings.language.scope.hint";
    public const string EachLanguage = "native.settings.language.each";
    public const string CurrentLevel = "native.settings.language.level.current";
    public const string GoalLevel = "native.settings.language.level.goal";
    public const string SessionLength = "native.settings.language.session-length";
    public const string AppLanguage = "native.settings.language.app-language";
    public const string AppLanguageFixed = "native.settings.language.app-language.fixed";
    public const string AppLanguageNotTranslated = "native.settings.language.app-language.not-translated";
    public const string AppLanguageFooter = "native.settings.language.app-language.footer";
    public const string EachLanguageFooter = "native.settings.language.each.footer";
    public const string Status = "native.settings.language.status";
    public const string Retry = "native.settings.language.retry";

    /// <summary>A study language's row in All languages: "native.settings.language.each.korean".</summary>
    public static string LanguageRow(string language) =>
        EachLanguage + "." + language.Trim().ToLowerInvariant().Replace(' ', '-');

    /// <summary>The "Only for Korean" line of a setting the language holds itself.</summary>
    public static string Own(string control) => control + ".own";

    /// <summary>"Reset to All languages" beside it.</summary>
    public static string Reset(string control) => control + ".reset";

    /// <summary>A line under a control: which languages hold their own value, or why it is fixed.</summary>
    public static string Note(string control) => control + ".note";
}

internal enum LanguageSettingsPhase { Closed, Loading, Ready, LoadError }

/// <summary>
/// What Settings by language shows. <paramref name="Scope"/> is the study language being edited;
/// null is All languages. <paramref name="IsSaving"/>: a change to a setting of the Settings
/// list (session length, app language, a level) is being stored. <paramref name="ErrorSetting"/>
/// names the setting whose change was not stored, so a head draws <paramref name="ErrorKey"/>
/// beside its control. <paramref name="SavingAtServer"/> names the setting whose change is at
/// the server now, which can take seconds, so a head says it is saving; a row on the device is
/// stored at once.
/// </summary>
internal sealed record LanguageSettingsState(
    LanguageSettingsPhase Phase, LearnerSettingsOverview? Overview, string? Scope,
    bool IsSaving, string? ErrorKey, string? ErrorSetting, string? SavingAtServer = null)
{
    /// <summary>A quiz setting or a voice (the Voice and Quiz page) is being stored on the device.</summary>
    internal bool IsSavingQuiz { get; init; }

    internal static LanguageSettingsState Closed { get; } =
        new(LanguageSettingsPhase.Closed, null, null, false, null, null);
}

/// <summary>
/// The outcome of one change. <paramref name="AppLanguageMoved"/>: the app's language now is
/// another than before the change, so the head applies it at once.
/// </summary>
internal readonly record struct LanguageSettingsSaveResult(bool Saved, bool AppLanguageMoved)
{
    /// <summary>Nothing was stored because the value asked for is the one already shown.</summary>
    internal bool AlreadyShown { get; init; }
}

/// <summary>
/// Settings by language on the native heads (docs/settings-by-language.md): the scope the
/// learner is looking at and one write per change, with the rules of the web Settings card
/// (<see cref="LearnerSettingsOverview"/>). A language's own value is a row on the device that
/// syncs. The value for all languages of session length and app language is a profile column,
/// and native profile sync is download-only, so it goes to the owner-checked profile API first
/// and is kept on the device only once the server accepted it. A quiz setting and a voice are
/// rows whatever the scope, written through <see cref="DeviceStudySettings"/>, which also
/// copies what is in effect onto the device's preferences.
/// </summary>
internal sealed class LanguageSettingsCoordinator : IDisposable
{
    internal const string SaveFailedKey = "LanguageSettings_SaveFailed";
    // The server holds the change and this device's copy could not be updated: not a failed save.
    internal const string SavedNotHereKey = "LanguageSettings_SavedNotHere";
    internal const string LoadFailedKey = "LanguageSettings_LoadFailed";
    internal const string SavingKey = "LanguageSettings_Saving";

    private readonly object _gate = new();
    private readonly SentenceStudio.Data.Stores.IUserProfileWriteStore _repository;
    private readonly DeviceUserScopeProvider _userScope;
    private readonly INativeProfileRemoteStore _remote;
    private readonly DeviceStudySettings _studySettings;
    private readonly ILogger<LanguageSettingsCoordinator> _logger;
    private string? _owner;
    private DeviceUserScopeProvider.ScopeStamp _stamp;
    private LanguageSettingsPhase _phase = LanguageSettingsPhase.Closed;
    private LearnerSettingsOverview? _overview;
    private string? _scope;
    // The learner chose the scope; until then it follows the number of study languages.
    private bool _scopeChosen;
    private string? _errorKey;
    private string? _errorSetting;
    private long _loadGeneration;
    private Change? _inflight;
    private Task<LanguageSettingsSaveResult>? _inflightTask;
    private LearnerSettingsOverview? _inflightOverview;
    private bool _open;
    private bool _disposed;
    private int _viewVersion;

    internal LanguageSettingsCoordinator(
        SentenceStudio.Data.Stores.IUserProfileWriteStore repository, DeviceUserScopeProvider userScope,
        ILogger<LanguageSettingsCoordinator> logger, DeviceStudySettings studySettings,
        INativeProfileRemoteStore? remote = null)
    {
        _repository = repository;
        _userScope = userScope;
        _logger = logger;
        _studySettings = studySettings;
        _remote = remote ?? new UnavailableNativeProfileRemoteStore();
    }

    private sealed record Change(string? Scope, string Name, string? Value, bool Reset);

    internal event Action? Changed;

    internal int ViewVersion
    {
        get { lock (_gate) return _viewVersion; }
    }

    internal LanguageSettingsState State
    {
        get
        {
            LanguageSettingsState state;
            bool revoked;
            lock (_gate)
            {
                revoked = RevokeIfStaleLocked();
                var onDevice = _inflight is { } stored && IsDeviceSetting(stored.Name);
                state = new(_phase, _overview, _scope, _inflight is not null && !onDevice, _errorKey, _errorSetting,
                    _inflight is { } change && _inflightOverview is { } before && !IsOwnRow(before, change)
                        ? change.Name
                        : null)
                {
                    IsSavingQuiz = onDevice,
                };
            }
            if (revoked)
                Changed?.Invoke();
            return state;
        }
    }

    /// <summary>
    /// Opens for the signed-in owner and reads their settings; a second call for the same owner
    /// reads them again and keeps the scope. False for an absent or untrusted owner, with
    /// nothing read.
    /// </summary>
    internal async Task<bool> OpenAsync(string? expectedOwner, CancellationToken cancellationToken = default)
    {
        bool alreadyOpen;
        lock (_gate)
        {
            if (_disposed)
                return false;
            alreadyOpen = _open && _owner == expectedOwner && IsCurrentLocked();
        }
        if (!alreadyOpen)
        {
            if (string.IsNullOrWhiteSpace(expectedOwner)
                || !_userScope.TryGetUserProfileId(out var active)
                || !string.Equals(expectedOwner, active, StringComparison.Ordinal))
            {
                _logger.LogWarning("Settings by language refused an absent or untrusted owner.");
                return false;
            }
            var stamp = _userScope.CaptureStamp();
            if (stamp.PublishedOwner != expectedOwner || !_userScope.IsCurrent(stamp))
            {
                _logger.LogWarning("Settings by language refused a changed owner.");
                return false;
            }
            lock (_gate)
            {
                if (_disposed)
                    return false;
                // Another owner's settings, or ones an owner change revoked.
                CloseLocked();
                _owner = expectedOwner;
                _stamp = stamp;
                _open = true;
                _phase = LanguageSettingsPhase.Loading;
                ++_viewVersion;
                _userScope.ScopeChanged += OnScopeChanged;
            }
            Changed?.Invoke();
            OnScopeChanged();
        }
        await ReloadAsync(cancellationToken);
        lock (_gate)
            return IsCurrentLocked() && _phase == LanguageSettingsPhase.Ready;
    }

    /// <summary>Reads the owner's settings again. What is on screen stays until the read ends.</summary>
    internal async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        string owner;
        long generation = 0;
        bool changed;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            owner = _owner ?? string.Empty;
            if (!changed && IsCurrentLocked())
            {
                generation = ++_loadGeneration;
                if (_overview is null && _phase != LanguageSettingsPhase.Loading)
                {
                    _phase = LanguageSettingsPhase.Loading;
                    ++_viewVersion;
                    changed = true;
                }
            }
        }
        if (changed)
            Changed?.Invoke();
        if (generation == 0)
            return;

        var (overview, cancelled) = await ReadAsync(owner, cancellationToken);
        if (cancelled)
            return;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && generation == _loadGeneration && IsCurrentLocked() && _owner == owner)
            {
                ShowLocked(overview);
                changed = true;
            }
        }
        if (changed)
            Changed?.Invoke();
    }

    /// <summary>
    /// Shows All languages (null) or one study language. Refused for a language the learner
    /// does not study, and for a learner with one language, who always sees that language.
    /// </summary>
    internal bool SelectScope(string? language)
    {
        bool changed;
        var selected = false;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && _phase == LanguageSettingsPhase.Ready && _inflight is null
                && _overview is { Languages.Count: > 1 } overview && IsCurrentLocked())
            {
                var all = string.IsNullOrEmpty(language);
                var scope = all ? null : LearnerProfileOptions.NormalizeLanguage(language);
                if (all || (scope is not null && overview.Languages.Contains(scope)))
                {
                    selected = true;
                    _scopeChosen = true;
                    if (_scope != scope || _errorKey is not null)
                    {
                        _scope = scope;
                        _errorKey = null;
                        _errorSetting = null;
                        ++_viewVersion;
                        changed = true;
                    }
                }
            }
        }
        if (changed)
            Changed?.Invoke();
        return selected;
    }

    /// <summary>
    /// The scope's current or goal level (<see cref="LearnerSettings.CurrentLevel"/>,
    /// <see cref="LearnerSettings.GoalLevel"/>): a stored level, or null or empty for none.
    /// A level always belongs to one language.
    /// </summary>
    internal Task<LanguageSettingsSaveResult> SetLevelAsync(
        string name, string? stored, CancellationToken cancellationToken = default) =>
        name is LearnerSettings.CurrentLevel or LearnerSettings.GoalLevel
            ? SaveAsync(new(null, name, string.IsNullOrEmpty(stored) ? null : stored, Reset: false), cancellationToken)
            : Task.FromResult(default(LanguageSettingsSaveResult));

    /// <summary>The session length, for the scope's language or for all languages.</summary>
    internal Task<LanguageSettingsSaveResult> SetSessionMinutesAsync(
        int minutes, CancellationToken cancellationToken = default) =>
        SaveAsync(new(null, LearnerSettings.SessionMinutes,
            minutes.ToString(CultureInfo.InvariantCulture), Reset: false), cancellationToken);

    /// <summary>
    /// The app language (<see cref="LearnerSettings.DisplayNative"/> or
    /// <see cref="LearnerSettings.DisplayTarget"/>), for the scope's language or for all languages.
    /// </summary>
    internal Task<LanguageSettingsSaveResult> SetAppLanguageAsync(
        string choice, CancellationToken cancellationToken = default) =>
        SaveAsync(new(null, LearnerSettings.DisplayLanguage, choice, Reset: false), cancellationToken);

    /// <summary>
    /// A quiz setting (<see cref="LearnerSettings.QuizNames"/>) as its row stores it, for the
    /// scope's language or for all languages.
    /// </summary>
    internal Task<LanguageSettingsSaveResult> SetQuizAsync(
        string name, string value, CancellationToken cancellationToken = default) =>
        LearnerSettings.QuizNames.Contains(name)
            ? SaveAsync(new(null, name, value, Reset: false), cancellationToken)
            : Task.FromResult(default(LanguageSettingsSaveResult));

    /// <summary>
    /// The speech voice of <paramref name="language"/>, whatever the scope: a voice belongs to
    /// one language. Null or empty goes back to the language's default voice.
    /// </summary>
    internal Task<LanguageSettingsSaveResult> SetVoiceAsync(
        string language, string? voiceId, CancellationToken cancellationToken = default) =>
        SaveAsync(new(LearnerProfileOptions.NormalizeLanguage(language), LearnerSettings.Voice,
            string.IsNullOrEmpty(voiceId) ? null : voiceId, Reset: false), cancellationToken);

    /// <summary>"Reset to All languages": takes the scope language's own value away.</summary>
    internal Task<LanguageSettingsSaveResult> ResetAsync(
        string name, CancellationToken cancellationToken = default) =>
        SaveAsync(new(null, name, null, Reset: true), cancellationToken);

    /// <summary>
    /// Copies the owner's quiz and voice settings onto the device's preferences again (Save
    /// Preferences on the Voice and Quiz page). False when they were not, with the reason logged.
    /// </summary>
    internal async Task<bool> ApplyToDeviceAsync(CancellationToken cancellationToken = default)
    {
        string owner;
        lock (_gate)
        {
            if (RevokeIfStaleLocked() || !IsCurrentLocked() || _phase != LanguageSettingsPhase.Ready)
                return false;
            owner = _owner!;
        }
        // Off the caller's thread: the device database answers synchronously.
        return await Task.Run(() => _studySettings.ApplyLoggedAsync(owner, _logger, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// One change at a time. The same change asked again while it is being stored (a double
    /// tap) shares that store; another change made meanwhile is not taken, and its control goes
    /// back to the stored value.
    /// </summary>
    private async Task<LanguageSettingsSaveResult> SaveAsync(Change request, CancellationToken cancellationToken)
    {
        TaskCompletionSource<LanguageSettingsSaveResult>? flight = null;
        Task<LanguageSettingsSaveResult>? running = null;
        Change? change = null;
        LearnerSettingsOverview? overview = null;
        var alreadyShown = false;
        var owner = string.Empty;
        DeviceUserScopeProvider.ScopeStamp stamp = default;
        bool changed;
        lock (_gate)
        {
            changed = RevokeIfStaleLocked();
            if (!changed && _phase == LanguageSettingsPhase.Ready && _overview is not null && IsCurrentLocked())
            {
                // A voice names its language; every other change is for the scope shown.
                change = request.Name == LearnerSettings.Voice ? request : request with { Scope = _scope };
                if (ShowsAlready(_overview, change))
                {
                    // A menu reports a tap on its checked choice too. Storing it would give the
                    // language a value of its own that the learner did not ask for.
                    change = null;
                    alreadyShown = true;
                }
                else if (_inflight is not null)
                {
                    running = _inflight == change ? _inflightTask : null;
                    change = null;
                    // The control the learner moved is drawn again from what is stored.
                    ++_viewVersion;
                    changed = running is null;
                }
                else
                {
                    flight = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    _inflight = change;
                    _inflightTask = flight.Task;
                    _inflightOverview = _overview;
                    _errorKey = null;
                    _errorSetting = null;
                    overview = _overview;
                    owner = _owner!;
                    stamp = _stamp;
                    ++_viewVersion;
                    changed = true;
                }
            }
        }
        if (changed)
            Changed?.Invoke();
        if (running is not null)
            return await running;
        if (change is null || flight is null || overview is null)
            return new(false, false) { AlreadyShown = alreadyShown };

        var result = default(LanguageSettingsSaveResult);
        try
        {
            result = await StoreAsync(owner, stamp, overview, change, cancellationToken);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_inflightTask, flight.Task))
                {
                    _inflight = null;
                    _inflightTask = null;
                    _inflightOverview = null;
                    ++_viewVersion;
                }
            }
            flight.TrySetResult(result);
            Changed?.Invoke();
        }
        return result;
    }

    private async Task<LanguageSettingsSaveResult> StoreAsync(
        string owner, DeviceUserScopeProvider.ScopeStamp stamp, LearnerSettingsOverview overview,
        Change change, CancellationToken cancellationToken)
    {
        var saved = false;
        var savedAtServerOnly = false;
        try
        {
            if (!IsAllowed(overview, change))
                _logger.LogWarning("A per-language setting was not saved: {Setting} does not take that value here.",
                    change.Name);
            else if (IsDeviceSetting(change.Name))
                // Off the caller's thread: the device database answers synchronously.
                saved = await Task.Run(() => change.Name == LearnerSettings.Voice
                    ? _studySettings.SetVoiceAsync(owner, change.Scope!, change.Value, cancellationToken)
                    : _studySettings.SetAsync(owner, change.Scope, change.Name, change.Value, cancellationToken),
                    cancellationToken);
            else if (IsOwnRow(overview, change))
                saved = await Task.Run(() => _repository.SetLanguageSettingAsync(
                    owner, change.Scope, change.Name, change.Value, cancellationToken), cancellationToken);
            else
            {
                var stored = await Task.Run(() => SaveForAllLanguagesAsync(
                    owner, stamp, overview, change, cancellationToken), cancellationToken);
                saved = stored == AllLanguagesSave.Saved;
                savedAtServerOnly = stored == AllLanguagesSave.AtServerOnly;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return default;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A per-language setting could not be saved.");
        }

        lock (_gate)
        {
            // Nothing of an owner who is no longer the one signed in is read.
            if (RevokeIfStaleLocked() || !IsCurrentLocked() || _owner != owner)
                return default;
        }
        // Read again whether or not it was stored: the page shows what is stored.
        var (after, cancelled) = await ReadAsync(owner, cancellationToken);
        if (cancelled)
            return default;
        lock (_gate)
        {
            if (RevokeIfStaleLocked() || !IsCurrentLocked() || _owner != owner)
                return default;
            ++_loadGeneration;
            ShowLocked(after);
            if (!saved)
            {
                _errorKey = savedAtServerOnly ? SavedNotHereKey : SaveFailedKey;
                _errorSetting = change.Name;
            }
        }
        return new(saved, saved && after is not null && after.InterfaceCulture != overview.InterfaceCulture);
    }

    /// <summary>
    /// The change is a row on the device. Otherwise it is the value for all languages of a
    /// setting the profile holds, which goes to the server first.
    /// </summary>
    private static bool IsOwnRow(LearnerSettingsOverview overview, Change change) =>
        change.Reset || overview.WritesOwn(change.Scope, change.Name)
        || !LearnerSettings.Definitions.TryGetValue(change.Name, out var definition)
        || definition.AllLanguages != LearnerSettingAllLanguages.ProfileColumn;

    /// <summary>A quiz setting or a voice: the device's preferences hold what is in effect.</summary>
    private static bool IsDeviceSetting(string name) =>
        name == LearnerSettings.Voice || LearnerSettings.QuizNames.Contains(name);

    /// <summary>What a head's controls can ask for; anything else is refused before a write.</summary>
    private static bool IsAllowed(LearnerSettingsOverview overview, Change change)
    {
        if (!LearnerSettings.Definitions.TryGetValue(change.Name, out var definition))
            return false;
        var forOneLanguage = definition.AllLanguages == LearnerSettingAllLanguages.None;
        if (change.Reset)
            return change.Scope is not null && !forOneLanguage;
        if (forOneLanguage)
            return change.Scope is not null && (change.Value is null || definition.IsValue(change.Value));
        if (change.Value is null || !definition.IsValue(change.Value))
            return false;
        return change.Name != LearnerSettings.DisplayLanguage || overview.AppLanguageIsAChoice(change.Scope);
    }

    /// <summary>Whether the change asks for the value its control shows now.</summary>
    private static bool ShowsAlready(LearnerSettingsOverview overview, Change change)
    {
        if (change.Reset)
            return false;
        var shown = change.Scope is { } language ? overview.For(language) : null;
        return change.Name switch
        {
            LearnerSettings.SessionMinutes =>
                LearnerSettings.ParseMinutes(change.Value) == (shown?.SessionMinutes ?? overview.ProfileSessionMinutes),
            LearnerSettings.DisplayLanguage =>
                string.Equals(change.Value, shown?.DisplayLanguage ?? overview.AllLanguagesDisplayChoice, StringComparison.Ordinal),
            LearnerSettings.CurrentLevel or LearnerSettings.GoalLevel or LearnerSettings.Voice =>
                change.Scope is not null
                && string.Equals(change.Value, overview.Own.Own(change.Scope, change.Name), StringComparison.Ordinal),
            _ when LearnerSettings.QuizNames.Contains(change.Name) =>
                string.Equals(change.Value, overview.Own.InEffect(change.Scope, change.Name).Value, StringComparison.Ordinal),
            _ => false,
        };
    }

    private enum AllLanguagesSave { NotSaved, Saved, AtServerOnly }

    /// <summary>
    /// The value for all languages is a profile column, which a device changes only through the
    /// server: the one setting goes there alone, so nothing else the device holds about the
    /// profile is sent, and then the device's row takes the same value.
    /// </summary>
    private async Task<AllLanguagesSave> SaveForAllLanguagesAsync(
        string owner, DeviceUserScopeProvider.ScopeStamp stamp, LearnerSettingsOverview overview,
        Change change, CancellationToken cancellationToken)
    {
        int? minutes = null;
        string? display = null;
        if (change.Name == LearnerSettings.SessionMinutes)
        {
            if (LearnerSettings.ParseMinutes(change.Value) is not { } parsed)
                return AllLanguagesSave.NotSaved;
            minutes = parsed;
        }
        else
        {
            display = overview.ProfileDisplayLanguageFor(change.Value!);
        }

        var outcome = await _remote.SaveStudySettingAsync(owner, minutes, display, cancellationToken);
        if (outcome != NativeProfileRemoteOutcome.Saved)
        {
            _logger.LogWarning("A setting for all languages was not accepted by the server ({Outcome}).", outcome);
            return AllLanguagesSave.NotSaved;
        }
        // The owner may have changed while the request was in flight. The server holds the
        // change for the owner who made it; that owner's next download brings it to this device.
        lock (_gate)
        {
            if (!IsCurrentLocked() || _owner != owner || _stamp != stamp)
            {
                _logger.LogWarning("A setting for all languages was saved on the server after the owner changed; nothing was written here.");
                return AllLanguagesSave.NotSaved;
            }
        }
        bool local;
        try
        {
            local = minutes is { } length
                ? await _repository.SavePreferredSessionMinutesAsync(owner, length, cancellationToken)
                : await _repository.SaveDisplayLanguageAsync(owner, display!, cancellationToken);
        }
        catch (Exception ex) when (ex is Microsoft.EntityFrameworkCore.DbUpdateException or System.Data.Common.DbException)
        {
            _logger.LogError(ex, "A setting for all languages was saved on the server but the device's row could not be written.");
            return AllLanguagesSave.AtServerOnly;
        }
        if (!local)
        {
            _logger.LogWarning("A setting for all languages was saved on the server but the device's row was not updated.");
            return AllLanguagesSave.AtServerOnly;
        }
        return AllLanguagesSave.Saved;
    }

    private async Task<(LearnerSettingsOverview? Overview, bool Cancelled)> ReadAsync(
        string owner, CancellationToken cancellationToken)
    {
        try
        {
            return (await Task.Run(() => _repository.GetLanguageSettingsAsync(owner, cancellationToken),
                cancellationToken), false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (null, true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The per-language settings could not be read.");
            return (null, false);
        }
    }

    private void ShowLocked(LearnerSettingsOverview? overview)
    {
        _overview = overview;
        _phase = overview is null ? LanguageSettingsPhase.LoadError : LanguageSettingsPhase.Ready;
        if (overview is null)
            _errorKey = _errorSetting = null;
        var keep = _scopeChosen && overview is { Languages.Count: > 1 }
            && (_scope is null || overview.Languages.Contains(_scope));
        if (!keep)
        {
            // A learner with one language edits that language; the picker is for two or more.
            _scopeChosen = false;
            _scope = overview is { Languages.Count: 1 } ? overview.Languages[0] : null;
        }
        ++_viewVersion;
    }

    internal void Close()
    {
        lock (_gate)
            CloseLocked();
    }

    private void CloseLocked()
    {
        if (_open)
            _userScope.ScopeChanged -= OnScopeChanged;
        _open = false;
        ClearLocked();
    }

    private void ClearLocked()
    {
        _owner = null;
        _stamp = default;
        _overview = null;
        _scope = null;
        _scopeChosen = false;
        _errorKey = null;
        _errorSetting = null;
        // A store still running belongs to the owner who left: it ends without showing anything.
        _inflight = null;
        _inflightTask = null;
        _inflightOverview = null;
        _phase = LanguageSettingsPhase.Closed;
        ++_loadGeneration;
        ++_viewVersion;
    }

    private bool IsCurrentLocked() =>
        !_disposed && _open && _owner is { Length: > 0 } owner
        && _stamp.PublishedOwner == owner && _userScope.IsCurrent(_stamp)
        && _userScope.TryGetUserProfileId(out var active) && active == owner;

    private void OnScopeChanged()
    {
        bool revoked;
        lock (_gate)
            revoked = RevokeIfStaleLocked();
        if (revoked)
            Changed?.Invoke();
    }

    /// <summary>Another owner, or none: nothing of the earlier owner stays on screen.</summary>
    private bool RevokeIfStaleLocked()
    {
        if (!_open || _disposed || _owner is null || IsCurrentLocked())
            return false;
        _logger.LogWarning("Settings by language closed after the owner changed.");
        ClearLocked();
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
