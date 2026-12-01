using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Notices;

/// <summary>
/// What a notice is about: sync, or a problem a screen did not expect (kept so its detail is not
/// lost with the screen's message). Feedback and updates are planned. New kinds go at the end:
/// the stored form is the number.
/// </summary>
public enum NativeNoticeKind { Sync, Problem }

public enum NativeNoticeSeverity { Info, Warning }

/// <summary>What a notice's buttons can do. A closed set: a notice never carries free-form commands.</summary>
public enum NativeNoticeAction { SyncNow }

/// <summary>
/// One system notice (Captain, 2026-11-30: system messages live in Sam, not on the screens).
/// <see cref="Key"/> is stable per subject ("sync.waiting"): raising the same key again updates
/// the notice instead of adding one. <see cref="Active"/> marks a condition that is still true
/// and needs attention; a resolved one is history. Title and body are resource keys;
/// <see cref="Argument"/> fills their {0}.
/// </summary>
public sealed record NativeNotice(
    string Key,
    NativeNoticeKind Kind,
    NativeNoticeSeverity Severity,
    string TitleKey,
    string? BodyKey,
    string? Argument,
    DateTimeOffset At,
    bool Active,
    bool Read,
    ImmutableArray<NativeNoticeAction> Actions)
{
    public bool Equals(NativeNotice? other) =>
        other is not null && Key == other.Key && Kind == other.Kind && Severity == other.Severity
        && TitleKey == other.TitleKey && BodyKey == other.BodyKey && Argument == other.Argument
        && At == other.At && Active == other.Active && Read == other.Read
        && Actions.AsSpan().SequenceEqual(other.Actions.AsSpan());

    public override int GetHashCode() => HashCode.Combine(Key, Kind, TitleKey, At, Active, Read);
}

/// <summary>The owner's notices, newest first in each group, and how many are unread.</summary>
public sealed record NativeNoticeState(
    ImmutableArray<NativeNotice> NeedsAttention,
    ImmutableArray<NativeNotice> Earlier,
    int Unread)
{
    public static NativeNoticeState Empty { get; } = new([], [], 0);

    /// <summary>Equal when the same notices are in the same order (a screen redraws only on a change).</summary>
    public bool Equals(NativeNoticeState? other) =>
        other is not null && Unread == other.Unread
        && NeedsAttention.AsSpan().SequenceEqual(other.NeedsAttention.AsSpan())
        && Earlier.AsSpan().SequenceEqual(other.Earlier.AsSpan());

    public override int GetHashCode() => HashCode.Combine(Unread, NeedsAttention.Length, Earlier.Length);
}

/// <summary>
/// The signed-in owner's notices on this device. Stored in the owner's preferences so the read
/// state and recent history survive a restart; another owner on the same device never sees
/// them. Every write names the owner it is for and is dropped when that owner is no longer the
/// signed-in one. Events are raised on the caller's thread.
/// </summary>
public sealed class NativeNoticeCenter(
    DeviceUserScopeProvider userScope,
    IPreferencesService preferences,
    ILogger<NativeNoticeCenter> logger,
    TimeProvider? time = null)
{
    internal const string StoreKeyPrefix = "native_notices_v1_";

    /// <summary>Resolved conditions and events kept as history; the oldest go first.</summary>
    internal const int EarlierLimit = 30;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _gate = new();
    private string? _loadedOwner;
    private ImmutableArray<NativeNotice> _notices = [];
    private NativeNoticeState _projected = NativeNoticeState.Empty;

    /// <summary>Raised after the signed-in owner's notices changed.</summary>
    public event Action<NativeNoticeState>? Changed;

    /// <summary>
    /// Raised when a notice is new to the learner: a condition that just began, or began
    /// again. The head shows it once as a toast.
    /// </summary>
    public event Action<NativeNotice>? Announced;

    public NativeNoticeState State
    {
        get
        {
            if (!TryCurrentOwner(out var owner))
                return NativeNoticeState.Empty;
            lock (_gate)
            {
                Load(owner);
                return _projected;
            }
        }
    }

    /// <summary>
    /// A condition that needs attention is true for this owner. The first time, and again after
    /// it had been resolved, the notice is unread and announced. While it stays active only its
    /// text follows the condition: the time, the read state and the badge do not start over.
    /// </summary>
    public void Raise(string owner, string key, NativeNoticeKind kind, NativeNoticeSeverity severity,
        string titleKey, string? bodyKey, string? argument = null,
        ImmutableArray<NativeNoticeAction> actions = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);
        actions = actions.IsDefault ? [] : actions;
        Mutate(owner, notices =>
        {
            var existing = notices.FirstOrDefault(notice => notice.Key == key);
            if (existing is { Active: true })
            {
                var updated = existing with
                {
                    Kind = kind, Severity = severity, TitleKey = titleKey, BodyKey = bodyKey,
                    Argument = argument, Actions = actions
                };
                return (notices.Replace(existing, updated), null);
            }
            var raised = new NativeNotice(key, kind, severity, titleKey, bodyKey, argument,
                _time.GetUtcNow(), Active: true, Read: false, actions);
            return (Without(notices, key).Add(raised), raised);
        });
    }

    /// <summary>
    /// The condition ended. Its notice moves to the history with the wording of the outcome,
    /// already read: the learner has nothing left to do about it. Nothing happens when the
    /// condition was not active.
    /// </summary>
    public void Resolve(string owner, string key, string titleKey, string? bodyKey = null,
        string? argument = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);
        Mutate(owner, notices =>
        {
            var existing = notices.FirstOrDefault(notice => notice.Key == key);
            if (existing is not { Active: true })
                return (notices, null);
            var resolved = existing with
            {
                Severity = NativeNoticeSeverity.Info, TitleKey = titleKey, BodyKey = bodyKey,
                Argument = argument, At = _time.GetUtcNow(), Active = false, Read = true,
                Actions = []
            };
            return (notices.Replace(existing, resolved), null);
        });
    }

    /// <summary>
    /// Something happened on a screen that the learner was already told about there (an error
    /// with Retry): kept in the history, unread, with its detail, and not announced again. The
    /// same key replaces its earlier record, so a repeated problem is one entry with the latest
    /// time. For the signed-in owner; nothing is kept without one.
    /// </summary>
    public void Record(string key, NativeNoticeKind kind, string titleKey, string? bodyKey,
        string? argument = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);
        if (!TryCurrentOwner(out var owner))
            return;
        Mutate(owner, notices => (
            Without(notices, key).Add(new NativeNotice(key, kind, NativeNoticeSeverity.Warning,
                titleKey, bodyKey, argument, _time.GetUtcNow(), Active: false, Read: false, [])),
            null));
    }

    /// <summary>The learner opened the notifications: nothing is unread any more.</summary>
    public void MarkAllRead()
    {
        if (!TryCurrentOwner(out var owner))
            return;
        Mutate(owner, notices => (
            [.. notices.Select(notice => notice.Read ? notice : notice with { Read = true })], null));
    }

    private void Mutate(string owner,
        Func<ImmutableArray<NativeNotice>, (ImmutableArray<NativeNotice> Notices, NativeNotice? Announce)> change)
    {
        NativeNoticeState? state = null;
        NativeNotice? announce;
        lock (_gate)
        {
            // Checked under the lock, so a write for the owner who just left cannot land
            // between the check and the store.
            if (string.IsNullOrWhiteSpace(owner) || !TryCurrentOwner(out var current)
                || !string.Equals(current, owner, StringComparison.Ordinal))
            {
                logger.LogDebug("A notice for an owner who is not signed in was dropped.");
                return;
            }
            var before = Load(owner);
            (var after, announce) = change(before);
            after = Trim(after);
            if (!after.SequenceEqual(before))
            {
                _notices = after;
                _projected = Project(after);
                Save(owner, after);
                state = _projected;
            }
            else
                announce = null;
        }
        if (state is not null)
            Changed?.Invoke(state);
        if (announce is not null)
            Announced?.Invoke(announce);
    }

    private static ImmutableArray<NativeNotice> Without(ImmutableArray<NativeNotice> notices, string key) =>
        [.. notices.Where(notice => notice.Key != key)];

    /// <summary>Active conditions are all kept; the history keeps its newest entries.</summary>
    private static ImmutableArray<NativeNotice> Trim(ImmutableArray<NativeNotice> notices)
    {
        var earlier = notices.Where(notice => !notice.Active)
            .OrderByDescending(notice => notice.At).Take(EarlierLimit);
        return [.. notices.Where(notice => notice.Active).Concat(earlier)
            .OrderBy(notice => notice.At).ThenBy(notice => notice.Key, StringComparer.Ordinal)];
    }

    private static NativeNoticeState Project(ImmutableArray<NativeNotice> notices) => new(
        [.. notices.Where(notice => notice.Active).OrderByDescending(notice => notice.At)],
        [.. notices.Where(notice => !notice.Active).OrderByDescending(notice => notice.At)],
        notices.Count(notice => !notice.Read));

    /// <summary>The owner's stored notices, read once per owner. Under the lock.</summary>
    private ImmutableArray<NativeNotice> Load(string owner)
    {
        if (string.Equals(_loadedOwner, owner, StringComparison.Ordinal))
            return _notices;
        _loadedOwner = owner;
        _notices = [];
        _projected = NativeNoticeState.Empty;
        var stored = preferences.Get(StoreKeyPrefix + owner, string.Empty);
        if (string.IsNullOrWhiteSpace(stored))
            return _notices;
        try
        {
            var rows = JsonSerializer.Deserialize<StoredNotice[]>(stored, JsonOptions) ?? [];
            _notices = Trim([.. rows.Where(row => !string.IsNullOrWhiteSpace(row.Key)
                    && !string.IsNullOrWhiteSpace(row.TitleKey)
                    && Enum.IsDefined(row.Kind) && Enum.IsDefined(row.Severity))
                .Select(row => new NativeNotice(row.Key!, row.Kind, row.Severity, row.TitleKey!,
                    row.BodyKey, row.Argument, row.At, row.Active, row.Read,
                    [.. (row.Actions ?? []).Where(Enum.IsDefined)]))]);
            _projected = Project(_notices);
        }
        catch (JsonException)
        {
            // An unreadable history is not worth failing a screen for: start it again.
            logger.LogWarning("Stored notices could not be read and were reset.");
        }
        return _notices;
    }

    private void Save(string owner, ImmutableArray<NativeNotice> notices) =>
        preferences.Set(StoreKeyPrefix + owner, JsonSerializer.Serialize(
            notices.Select(notice => new StoredNotice
            {
                Key = notice.Key, Kind = notice.Kind, Severity = notice.Severity,
                TitleKey = notice.TitleKey, BodyKey = notice.BodyKey, Argument = notice.Argument,
                At = notice.At, Active = notice.Active, Read = notice.Read,
                Actions = [.. notice.Actions]
            }).ToArray(), JsonOptions));

    /// <summary>The same rule as the presenters: the published owner whose profile is active.</summary>
    private bool TryCurrentOwner(out string owner)
    {
        if (userScope.TryGetUserProfileId(out owner)
            && !string.IsNullOrWhiteSpace(owner)
            && string.Equals(
                preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
                owner, StringComparison.Ordinal))
            return true;
        owner = string.Empty;
        return false;
    }

    private sealed class StoredNotice
    {
        public string? Key { get; set; }
        public NativeNoticeKind Kind { get; set; }
        public NativeNoticeSeverity Severity { get; set; }
        public string? TitleKey { get; set; }
        public string? BodyKey { get; set; }
        public string? Argument { get; set; }
        public DateTimeOffset At { get; set; }
        public bool Active { get; set; }
        public bool Read { get; set; }
        public NativeNoticeAction[]? Actions { get; set; }
    }
}
