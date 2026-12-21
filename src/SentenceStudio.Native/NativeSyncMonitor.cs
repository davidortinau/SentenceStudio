using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

/// <summary>
/// What is known about the signed-in owner's sync. <see cref="FailingSince"/> is the first
/// failed attempt of the present run of failures; a confirmed sync ends the run.
/// <see cref="WaitingChanges"/> is how many of the owner's changes were still queued on the device
/// when the last failed attempt ended; null when unknown or nothing failed.
/// </summary>
public sealed record NativeSyncStatus(
    bool HasPendingWrites,
    bool Syncing,
    NativeSyncOutcome? LastOutcome,
    DateTimeOffset? LastConfirmedAt,
    DateTimeOffset? FailingSince,
    int FailedAttempts,
    int? WaitingChanges = null)
{
    public static NativeSyncStatus Idle { get; } = new(false, false, null, null, null, 0);
}

/// <summary>
/// One sync's outcome, with how many of the owner's changes it left waiting on the device when it
/// failed (null when confirmed, or not counted), from the same attempt.
/// </summary>
public sealed record NativeSyncAttempt(NativeSyncOutcome Outcome, int? WaitingChanges = null);

/// <summary>
/// Confirms local writes with the server in the background ("Sync is
/// pending" stayed on the Study page after ordinary use). A local write sets
/// <see cref="NativePendingWrites"/>; the repository's own fire-and-forget trigger uploads it
/// but returns no receipt, so the flag used to stay until a screen ran a confirmed sync. This
/// runs that confirmed sync a few seconds after a write, clears the flag when the server
/// confirms, and retries by itself while it cannot. Screens still run their own confirmed
/// syncs through <see cref="INativeSyncReadiness"/>; their outcomes reach this status only
/// when they clear the flag.
/// </summary>
/// <remarks>
/// One attempt runs at a time and a second caller joins it. Every attempt is for the owner
/// that is published and active when it starts; an owner switch drops the status and never
/// carries an outcome over. <see cref="Changed"/> is raised on whichever thread caused the
/// change: a background thread for an attempt, the writer's own thread for a new write.
/// </remarks>
public sealed class NativeSyncMonitor : IDisposable
{
    /// <summary>A burst of writes (a quiz answer, its progress row) settles before one sync.</summary>
    internal static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(4);

    /// <summary>
    /// The wait before the next pass when writes kept arriving during a confirmed one (a quiz
    /// in progress): the server is reachable, so a steady stream of answers is confirmed a few
    /// times a minute instead of after every one.
    /// </summary>
    internal static readonly TimeSpan BusyDelay = TimeSpan.FromSeconds(20);

    /// <summary>Waits between failed attempts; the last one repeats.</summary>
    internal static readonly ImmutableArray<TimeSpan> RetryDelays =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)
    ];

    private readonly NativePendingWrites _pendingWrites;
    private readonly INativeSyncReadiness _sync;
    private readonly DeviceUserScopeProvider _userScope;
    private readonly IPreferencesService _preferences;
    private readonly ILogger<NativeSyncMonitor> _logger;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<string, CancellationToken, Task<int?>> _waitingChanges;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _stopped;
    private readonly object _gate = new();

    private NativeSyncStatus _status = NativeSyncStatus.Idle;
    private string? _statusOwner;
    private bool _pumpRunning;
    private bool _pumpSignalled;
    private bool _skipWait;
    private string? _announcedIdleOwner;
    private CancellationTokenSource? _wait;
    private Task<NativeSyncAttempt>? _inflight;
    // A write arrived during a run of failures: the retry wait it fell in gives way to the settle
    // wait, once per run (_retryShortened), so a stream of writes does not hold the backoff down.
    private bool _writeDuringRetry;
    private bool _waitIsRetry;
    private bool _retryShortened;
    private string? _inflightOwner;
    private bool _disposed;

    public NativeSyncMonitor(
        NativePendingWrites pendingWrites,
        INativeSyncReadiness sync,
        DeviceUserScopeProvider userScope,
        IPreferencesService preferences,
        ILogger<NativeSyncMonitor> logger,
        TimeProvider? time = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<string, CancellationToken, Task<int?>>? waitingChanges = null)
    {
        // Without the device's outbox (a host with no device data) the count is unknown.
        _waitingChanges = waitingChanges ?? ((_, _) => Task.FromResult<int?>(null));
        _pendingWrites = pendingWrites;
        _sync = sync;
        _userScope = userScope;
        _preferences = preferences;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _delay = delay ?? ((span, token) => Task.Delay(span, token));
        _stopped = _lifetime.Token;
        _pendingWrites.Changed += OnPendingChanged;
        _userScope.ScopeChanged += OnScopeChanged;
    }

    /// <summary>
    /// Raised after the status changed, with the owner it belongs to (empty when nobody is
    /// signed in). A listener that draws must move to its own thread.
    /// </summary>
    public event Action<string, NativeSyncStatus>? Changed;

    /// <summary>The signed-in owner's status; <see cref="NativeSyncStatus.Idle"/> without one.</summary>
    public NativeSyncStatus Status
    {
        get
        {
            if (!TryCurrentOwner(out var owner))
                return NativeSyncStatus.Idle;
            lock (_gate)
                return CurrentStatus(owner);
        }
    }

    /// <summary>True while a background pass is waiting or syncing (for tests).</summary>
    internal bool IsBusy
    {
        get
        {
            lock (_gate)
                return _pumpRunning || _inflight is not null;
        }
    }

    /// <summary>
    /// Tries now when the owner has unconfirmed writes, instead of waiting out a retry delay:
    /// the app came to the foreground, the network returned, or the owner just signed in.
    /// </summary>
    public void Nudge() => EnsurePump(immediately: true);

    /// <summary>
    /// The learner asked for a sync: runs one now (or joins the one running) and returns its
    /// outcome, with what it left waiting when it failed. A write that landed while it ran gets
    /// one more pass, so Confirmed means the server has everything that was on the device when
    /// this returned.
    /// </summary>
    public async Task<NativeSyncAttempt> SyncNowAsync(CancellationToken cancellationToken = default)
    {
        if (!TryCurrentOwner(out var owner))
            return new NativeSyncAttempt(NativeSyncOutcome.Unconfirmed);
        var outcome = await RunOrJoin(owner).WaitAsync(cancellationToken);
        if (outcome.Outcome == NativeSyncOutcome.Confirmed && IsCurrentOwner(owner)
            && _pendingWrites.IsPending(owner))
            outcome = await RunOrJoin(owner).WaitAsync(cancellationToken);
        // Whatever is still unconfirmed keeps being retried in the background: a write that
        // is still pending, or this very sync when it failed with nothing pending.
        if (NeedsAttempt(owner))
            EnsurePump(immediately: false);
        return outcome;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }
        _pendingWrites.Changed -= OnPendingChanged;
        _userScope.ScopeChanged -= OnScopeChanged;
        // Cancelled, not disposed: background work may still read the token as it winds down.
        _lifetime.Cancel();
    }

    private void OnPendingChanged(string owner)
    {
        if (!IsCurrentOwner(owner))
            return;
        NativeSyncStatus? changed;
        lock (_gate)
        {
            var before = CurrentStatus(owner);
            var pending = _pendingWrites.IsPending(owner);
            // Only a confirmed sync clears the flag, whoever ran it (this monitor or a
            // screen's own refresh), so a cleared flag ends a run of failures. A new write keeps
            // the last attempt's count until the next attempt counts again: the notice follows
            // attempts, and does not come back with every write while only the upload works.
            var after = pending
                ? before with { HasPendingWrites = true }
                : before with
                {
                    HasPendingWrites = false,
                    LastOutcome = NativeSyncOutcome.Confirmed,
                    LastConfirmedAt = _time.GetUtcNow(),
                    FailingSince = null,
                    FailedAttempts = 0,
                    WaitingChanges = null
                };
            changed = Store(owner, after);
            if (!pending)
                _retryShortened = false;
            // A write during a run of failures is tried after the settle wait, as when nothing
            // failed, not after the rest of a retry wait of up to a minute: once per run, and not
            // while offline (the network's return nudges the monitor).
            if (pending && after.FailingSince is not null && after.LastOutcome != NativeSyncOutcome.Offline
                && _pumpRunning && !_retryShortened)
            {
                _writeDuringRetry = true;
                if (_waitIsRetry)
                    _wait?.Cancel();
            }
        }
        Raise(owner, changed);
        if (_pendingWrites.IsPending(owner))
            EnsurePump(immediately: false);
    }

    private void OnScopeChanged()
    {
        NativeSyncStatus? changed = null;
        var hasOwner = TryCurrentOwner(out var owner);
        _announcedIdleOwner = null;
        lock (_gate)
        {
            if (!string.Equals(_statusOwner, hasOwner ? owner : null, StringComparison.Ordinal))
            {
                _statusOwner = hasOwner ? owner : null;
                _retryShortened = false;
                _status = hasOwner
                    ? NativeSyncStatus.Idle with { HasPendingWrites = _pendingWrites.IsPending(owner) }
                    : NativeSyncStatus.Idle;
                changed = _status;
            }
        }
        Raise(hasOwner ? owner : string.Empty, changed);
        // A new owner's leftover writes from an earlier run of the app are tried after the
        // usual settle wait, not at once: sign-in publishes the owner just before it clears
        // the flag for the sync it has itself just confirmed, and a sync started here would
        // repeat that one and hold up the first Study load behind it.
        if (hasOwner)
            EnsurePump(immediately: false);
    }

    private void EnsurePump(bool immediately)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            if (_pumpRunning)
            {
                _pumpSignalled = true;
                if (immediately)
                {
                    // Cuts the present wait short, or the next one when the pass is between
                    // waits (inside an attempt, or about to start waiting).
                    _skipWait = true;
                    _wait?.Cancel();
                }
                return;
            }
            _pumpRunning = true;
            _pumpSignalled = false;
            _skipWait = false;
        }
        StartDetached(() => PumpAsync(immediately));
    }

    /// <summary>
    /// Starts background work that does not inherit the caller's execution context. The caller
    /// may be inside a sync's readiness lease (an AsyncLocal); a lease its owner later disposes
    /// would read as a revoked session in work that had inherited it.
    /// </summary>
    private static void StartDetached(Func<Task> work)
    {
        if (ExecutionContext.IsFlowSuppressed())
        {
            _ = Task.Run(work);
            return;
        }
        using (ExecutionContext.SuppressFlow())
            _ = Task.Run(work);
    }

    private async Task PumpAsync(bool immediately)
    {
        var token = _stopped;
        var wait = immediately ? TimeSpan.Zero : SettleDelay;
        var failures = 0;
        var confirmedInARow = 0;
        var retry = false;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (wait > TimeSpan.Zero)
                {
                    bool settleFirst;
                    lock (_gate)
                    {
                        // A write that arrived during the attempt shortens the retry wait.
                        settleFirst = retry && _writeDuringRetry && wait > SettleDelay && !_retryShortened;
                        _retryShortened |= settleFirst;
                        _writeDuringRetry = false;
                        _waitIsRetry = retry && !settleFirst && !_retryShortened;
                    }
                    if (!settleFirst)
                        await WaitAsync(wait, token);
                    lock (_gate)
                    {
                        // A write that cut the retry wait short; a nudge's skip still wins.
                        var cut = _waitIsRetry && _writeDuringRetry;
                        _retryShortened |= cut;
                        settleFirst |= cut;
                        _writeDuringRetry = false;
                        _waitIsRetry = false;
                    }
                    if (settleFirst)
                        await WaitAsync(SettleDelay, token);
                }
                retry = false;
                lock (_gate)
                {
                    _pumpSignalled = false;
                    _skipWait = false;
                    // The attempt starting now sends whatever was written before it.
                    _writeDuringRetry = false;
                }
                if (TryCurrentOwner(out var owner) && NeedsAttempt(owner))
                {
                    var outcome = (await RunOrJoin(owner).WaitAsync(token)).Outcome;
                    if (outcome == NativeSyncOutcome.Confirmed)
                    {
                        lock (_gate)
                            _retryShortened = false;
                        failures = 0;
                        confirmedInARow++;
                        // One write that landed during the run (or during a run this pass only
                        // joined) is confirmed after the usual settle wait. Writes that keep
                        // arriving pass after pass are a stream, and get the longer wait.
                        wait = confirmedInARow > 1 ? BusyDelay : SettleDelay;
                    }
                    else
                    {
                        confirmedInARow = 0;
                        failures++;
                        wait = RetryDelays[Math.Min(failures, RetryDelays.Length) - 1];
                        retry = true;
                    }
                    if (TryCurrentOwner(out var still) && NeedsAttempt(still))
                        continue;
                }
                else if (TryCurrentOwner(out var settled))
                {
                    // Nothing to do for the signed-in owner. Say so once: sign-in can publish
                    // the owner before its profile pointer, so the owner's arrival may have
                    // announced nothing, and a notice kept from an earlier run waits for this.
                    NativeSyncStatus? changed;
                    lock (_gate)
                        changed = Store(settled, CurrentStatus(settled) with
                        {
                            HasPendingWrites = false,
                            Syncing = false
                        }) ?? (_announcedIdleOwner == settled ? null : _status);
                    _announcedIdleOwner = settled;
                    Raise(settled, changed);
                }
                lock (_gate)
                {
                    // A write or a nudge that arrived after the check above gets its own pass.
                    if (_pumpSignalled)
                    {
                        wait = SettleDelay;
                        confirmedInARow = 0;
                        continue;
                    }
                    _pumpRunning = false;
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Never the message: a provider's text can carry request details.
            _logger.LogError("Background sync monitor stopped ({FailureType}).", ex.GetType().Name);
        }
        lock (_gate)
            _pumpRunning = false;
    }

    /// <summary>
    /// True while the owner has something unconfirmed: a pending write, or a run of failed
    /// attempts that no confirmed sync has ended yet (a sync the learner asked for with
    /// nothing pending, which failed).
    /// </summary>
    private bool NeedsAttempt(string owner)
    {
        if (_pendingWrites.IsPending(owner))
            return true;
        lock (_gate)
            return string.Equals(_statusOwner, owner, StringComparison.Ordinal)
                && _status.FailingSince is not null;
    }

    /// <summary>Waits the delay, or less when <see cref="Nudge"/> cuts it short.</summary>
    private async Task WaitAsync(TimeSpan span, CancellationToken lifetime)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        lock (_gate)
        {
            // A nudge that arrived while no wait was running applies to this one.
            if (_skipWait)
            {
                _skipWait = false;
                return;
            }
            // A write that came as this retry wait was about to start: it gives way at once.
            if (_waitIsRetry && _writeDuringRetry)
                return;
            _wait = wait;
        }
        try
        {
            await _delay(span, wait.Token);
        }
        catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            lock (_gate)
                _wait = null;
        }
    }

    private Task<NativeSyncAttempt> RunOrJoin(string owner)
    {
        TaskCompletionSource<NativeSyncAttempt> slot;
        lock (_gate)
        {
            if (_disposed)
                return Task.FromResult(new NativeSyncAttempt(NativeSyncOutcome.Unconfirmed));
            if (_inflight is { } running
                && string.Equals(_inflightOwner, owner, StringComparison.Ordinal))
                return running;
            slot = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _inflight = slot.Task;
            _inflightOwner = owner;
        }
        StartDetached(async () =>
        {
            var outcome = new NativeSyncAttempt(NativeSyncOutcome.Unconfirmed);
            try
            {
                outcome = await AttemptAsync(owner);
            }
            catch (Exception ex)
            {
                _logger.LogError("Background sync attempt stopped ({FailureType}).", ex.GetType().Name);
            }
            finally
            {
                // Cleared before the result is published: a later caller starts its own run
                // and never joins one that has already finished.
                lock (_gate)
                {
                    if (ReferenceEquals(_inflight, slot.Task))
                    {
                        _inflight = null;
                        _inflightOwner = null;
                    }
                }
                slot.TrySetResult(outcome);
            }
        });
        return slot.Task;
    }

    private async Task<NativeSyncAttempt> AttemptAsync(string owner)
    {
        var token = _stopped;
        var unconfirmed = new NativeSyncAttempt(NativeSyncOutcome.Unconfirmed);
        if (!IsCurrentOwner(owner))
            return unconfirmed;
        NativeSyncStatus? changed;
        lock (_gate)
            changed = Store(owner, CurrentStatus(owner) with { Syncing = true });
        Raise(owner, changed);

        var recorded = false;
        try
        {
            var revision = _pendingWrites.Revision(owner);
            NativeSyncOutcome outcome;
            try
            {
                outcome = await _sync.SynchronizeAsync(owner, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return unconfirmed;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Background sync attempt failed ({FailureType}).", ex.GetType().Name);
                outcome = NativeSyncOutcome.Unconfirmed;
            }

            // A sign-out or owner switch during the run: nothing is recorded for either owner.
            if (!IsCurrentOwner(owner))
                return unconfirmed;
            if (outcome == NativeSyncOutcome.Confirmed)
                _pendingWrites.MarkConfirmedIfUnchanged(owner, revision);
            // A failed attempt leaves the owner's outbox as it was: say how much of it waits.
            int? waiting = null;
            if (outcome != NativeSyncOutcome.Confirmed)
            {
                try
                {
                    waiting = await _waitingChanges(owner, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return unconfirmed;
                }
            }
            if (!IsCurrentOwner(owner))
                return unconfirmed;

            var now = _time.GetUtcNow();
            lock (_gate)
            {
                var before = CurrentStatus(owner);
                var pending = _pendingWrites.IsPending(owner);
                changed = Store(owner, outcome == NativeSyncOutcome.Confirmed
                    ? before with
                    {
                        HasPendingWrites = pending,
                        Syncing = false,
                        LastOutcome = outcome,
                        LastConfirmedAt = now,
                        FailingSince = null,
                        FailedAttempts = 0,
                        WaitingChanges = null
                    }
                    : before with
                    {
                        HasPendingWrites = pending,
                        Syncing = false,
                        LastOutcome = outcome,
                        FailingSince = before.FailingSince ?? now,
                        FailedAttempts = before.FailedAttempts + 1,
                        WaitingChanges = waiting
                    });
                recorded = true;
            }
            Raise(owner, changed);
            return new NativeSyncAttempt(outcome, waiting);
        }
        finally
        {
            // An exit that recorded no outcome (the owner changed, the app is stopping, an
            // unexpected failure) must not leave this owner's status saying a sync is running.
            if (!recorded)
            {
                lock (_gate)
                    changed = string.Equals(_statusOwner, owner, StringComparison.Ordinal)
                        && _status.Syncing
                            ? Store(owner, _status with { Syncing = false })
                            : null;
                Raise(owner, changed);
            }
        }
    }

    /// <summary>The stored status when it is this owner's; otherwise a fresh one. Under the lock.</summary>
    private NativeSyncStatus CurrentStatus(string owner) =>
        string.Equals(_statusOwner, owner, StringComparison.Ordinal)
            ? _status
            : NativeSyncStatus.Idle with { HasPendingWrites = _pendingWrites.IsPending(owner) };

    /// <summary>Stores the status and returns it when it changed. Under the lock.</summary>
    private NativeSyncStatus? Store(string owner, NativeSyncStatus status)
    {
        if (string.Equals(_statusOwner, owner, StringComparison.Ordinal) && _status == status)
            return null;
        _statusOwner = owner;
        _status = status;
        return status;
    }

    private void Raise(string owner, NativeSyncStatus? status)
    {
        if (status is null)
            return;
        try
        {
            Changed?.Invoke(owner, status);
        }
        catch (Exception ex)
        {
            _logger.LogError("A sync status listener failed ({FailureType}).", ex.GetType().Name);
        }
    }

    private bool IsCurrentOwner(string owner) =>
        TryCurrentOwner(out var current) && string.Equals(current, owner, StringComparison.Ordinal);

    /// <summary>The same rule as the presenters: the published owner whose profile is active.</summary>
    private bool TryCurrentOwner(out string owner)
    {
        if (_userScope.TryGetUserProfileId(out owner)
            && !string.IsNullOrWhiteSpace(owner)
            && string.Equals(
                _preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
                owner, StringComparison.Ordinal))
            return true;
        owner = string.Empty;
        return false;
    }
}
