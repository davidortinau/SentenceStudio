using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Notices;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The background sync monitor (Captain, 2026-11-30): a local write is confirmed with the
/// server without the learner pressing Refresh, a failing sync is retried, and nothing is ever
/// recorded for an owner who is no longer the signed-in one.
/// </summary>
public sealed class NativeSyncMonitorTests
{
    private const string OwnerA = "owner-a";
    private const string OwnerB = "owner-b";

    [Fact]
    public async Task AWriteIsConfirmedInTheBackgroundAndThePendingFlagClears()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        var seen = new List<NativeSyncStatus>();
        rig.Monitor.Changed += (_, status) => { lock (seen) seen.Add(status); };

        rig.Pending.MarkPending(OwnerA);
        Assert.True(rig.Monitor.Status.HasPendingWrites);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());

        await Eventually(() => !rig.Pending.IsPending(OwnerA));
        await Eventually(() => rig.Monitor.Status is
            { HasPendingWrites: false, Syncing: false, LastOutcome: NativeSyncOutcome.Confirmed });
        Assert.Equal([OwnerA], rig.Sync.Owners);
        Assert.NotNull(rig.Monitor.Status.LastConfirmedAt);
        Assert.Null(rig.Monitor.Status.FailingSince);
        lock (seen)
            Assert.Contains(seen, status => status.Syncing);
        // Nothing is left to do: no further wait is requested.
        await Task.Delay(100);
        Assert.Equal(0, rig.Delays.Waiting);
    }

    [Fact]
    public async Task AFailingSyncIsRetriedWithLongerWaitsAndClearsOnceTheServerAnswers()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;

        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1);
        var failingSince = rig.Monitor.Status.FailingSince;
        Assert.NotNull(failingSince);
        Assert.True(rig.Pending.IsPending(OwnerA));

        Assert.Equal(NativeSyncMonitor.RetryDelays[0], await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 2);
        Assert.Equal(failingSince, rig.Monitor.Status.FailingSince);

        rig.Sync.Outcome = NativeSyncOutcome.Offline;
        Assert.Equal(NativeSyncMonitor.RetryDelays[1], await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 3);
        Assert.Equal(NativeSyncOutcome.Offline, rig.Monitor.Status.LastOutcome);

        rig.Sync.Outcome = NativeSyncOutcome.Confirmed;
        Assert.Equal(NativeSyncMonitor.RetryDelays[2], await rig.Delays.ReleaseNextAsync());
        await Eventually(() => !rig.Pending.IsPending(OwnerA));
        await Eventually(() => rig.Monitor.Status is
            { FailedAttempts: 0, FailingSince: null, LastOutcome: NativeSyncOutcome.Confirmed });
    }

    [Fact]
    public async Task TheLastRetryWaitRepeats()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        for (var attempt = 0; attempt < NativeSyncMonitor.RetryDelays.Length + 2; attempt++)
        {
            var expected = NativeSyncMonitor.RetryDelays[
                Math.Min(attempt, NativeSyncMonitor.RetryDelays.Length - 1)];
            Assert.Equal(expected, await rig.Delays.ReleaseNextAsync());
        }
    }

    [Fact]
    public async Task AWriteDuringTheSyncStaysPendingAndGetsItsOwnPass()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        var first = true;
        rig.Sync.During = owner =>
        {
            if (!first)
                return;
            first = false;
            rig.Pending.MarkPending(owner);
        };

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Sync.Owners.Count == 1 && !rig.Monitor.Status.Syncing);
        // The server confirmed, but not the write that landed while it ran.
        Assert.True(rig.Pending.IsPending(OwnerA));

        // One late write is not a stream: it is confirmed after the usual settle wait.
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => !rig.Pending.IsPending(OwnerA));
        Assert.Equal(2, rig.Sync.Owners.Count);
    }

    [Fact]
    public async Task WritesThatKeepArrivingAreConfirmedAtTheSlowerSteadyPace()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        // A quiz in progress: every sync finds a new answer written while it ran.
        rig.Sync.During = owner => rig.Pending.MarkPending(owner);

        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        Assert.Equal(NativeSyncMonitor.BusyDelay, await rig.Delays.ReleaseNextAsync());

        // The quiz ends while the monitor waits: the next pass confirms everything and it rests.
        await Eventually(() => rig.Delays.Waiting == 1);
        rig.Sync.During = null;
        Assert.Equal(NativeSyncMonitor.BusyDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => !rig.Pending.IsPending(OwnerA));
        await Eventually(() => !rig.Monitor.IsBusy);
        Assert.Equal(0, rig.Delays.Waiting);
    }

    [Fact]
    public async Task AnOwnerSwitchDuringTheSyncRecordsNothingForEitherOwner()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.During = owner =>
        {
            if (owner == OwnerA)
                rig.Activate(OwnerB);
        };

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Sync.Owners.Contains(OwnerA));
        await Task.Delay(100);

        // The first owner's write is still unconfirmed, and the second owner has no outcome.
        Assert.False(rig.Monitor.Status.Syncing);
        Assert.True(rig.Pending.IsPending(OwnerA));
        Assert.False(rig.Pending.IsPending(OwnerB));
        Assert.Null(rig.Monitor.Status.LastOutcome);
        Assert.Null(rig.Monitor.Status.LastConfirmedAt);
        Assert.DoesNotContain(OwnerB, rig.Sync.Owners);
    }

    [Fact]
    public async Task AnotherOwnersWriteNeverStartsASync()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);

        rig.Pending.MarkPending(OwnerB);
        await Task.Delay(100);

        Assert.Equal(0, rig.Delays.Waiting);
        Assert.Empty(rig.Sync.Owners);
        Assert.False(rig.Monitor.Status.HasPendingWrites);
    }

    [Fact]
    public async Task WithoutASignedInOwnerNothingRuns()
    {
        using var rig = new Rig();

        rig.Pending.MarkPending(OwnerA);
        rig.Monitor.Nudge();
        Assert.Equal(NativeSyncOutcome.Unconfirmed, (await rig.Monitor.SyncNowAsync()).Outcome);
        await Task.Delay(100);

        Assert.Empty(rig.Sync.Owners);
        Assert.Equal(NativeSyncStatus.Idle, rig.Monitor.Status);
        Assert.True(rig.Pending.IsPending(OwnerA));
    }

    [Fact]
    public async Task WritesLeftFromAnEarlierRunAreTriedAfterTheirOwnerSignsIn()
    {
        using var rig = new Rig();
        rig.Pending.MarkPending(OwnerA);

        rig.Activate(OwnerA);

        // Not at once: sign-in confirms a sync of its own right after it publishes the owner,
        // and a sync started here would only repeat it.
        await Task.Delay(50);
        Assert.Empty(rig.Sync.Owners);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => !rig.Pending.IsPending(OwnerA));
        Assert.Equal([OwnerA], rig.Sync.Owners);
    }

    [Fact]
    public async Task ASignInThatAlreadyConfirmedItsOwnSyncStartsNoSecondOne()
    {
        using var rig = new Rig();
        rig.Pending.MarkPending(OwnerA);

        rig.Activate(OwnerA);
        // What sign-in does right after publishing the owner: clear the flag for its own sync.
        rig.Pending.MarkConfirmedIfUnchanged(OwnerA, rig.Pending.Revision(OwnerA));
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => !rig.Monitor.IsBusy);

        Assert.Empty(rig.Sync.Owners);
    }

    [Fact]
    public async Task ANudgeCutsARetryWaitShort()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Offline;

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1);
        await Eventually(() => rig.Delays.Waiting == 1);

        rig.Sync.Outcome = NativeSyncOutcome.Confirmed;
        rig.Monitor.Nudge();

        // The retry wait was never released: the nudge alone started the attempt.
        await Eventually(() => !rig.Pending.IsPending(OwnerA));
    }

    [Fact]
    public async Task ANudgeThatArrivesDuringAnAttemptSkipsTheWaitThatFollows()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Sync.Gate = gate.Task;
        rig.Sync.OutcomeByCall = call => call == 1
            ? NativeSyncOutcome.Offline : NativeSyncOutcome.Confirmed;

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Sync.Owners.Count == 1);
        // No wait is running: the pass is inside its attempt.
        rig.Monitor.Nudge();
        gate.SetResult();

        // The failed attempt's retry wait is skipped; no wait is ever released here.
        await Eventually(() => !rig.Pending.IsPending(OwnerA));
        Assert.Equal(2, rig.Sync.Owners.Count);
    }

    [Fact]
    public async Task AnAttemptThatRecordsNoOutcomeDoesNotLeaveTheStatusSyncing()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        // The active profile pointer goes away mid-sync without a scope change.
        rig.Sync.During = _ => rig.ClearActiveProfile();

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Sync.Owners.Count == 1);
        await Eventually(() => !rig.Monitor.IsBusy);
        rig.Sync.During = null;
        rig.RestoreActiveProfile(OwnerA);

        Assert.False(rig.Monitor.Status.Syncing);
        Assert.Null(rig.Monitor.Status.LastOutcome);
        Assert.True(rig.Pending.IsPending(OwnerA));
    }

    [Fact]
    public async Task SyncNowJoinsTheRunningAttemptInsteadOfStartingAnother()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Sync.Gate = gate.Task;

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Sync.Owners.Count == 1);

        var first = rig.Monitor.SyncNowAsync();
        var second = rig.Monitor.SyncNowAsync();
        await Task.Delay(50);
        Assert.False(first.IsCompleted);
        gate.SetResult();

        Assert.Equal(NativeSyncOutcome.Confirmed, (await first).Outcome);
        Assert.Equal(NativeSyncOutcome.Confirmed, (await second).Outcome);
        Assert.Equal([OwnerA], rig.Sync.Owners);
        Assert.False(rig.Pending.IsPending(OwnerA));
    }

    [Fact]
    public async Task SyncNowRunsEvenWithNothingPendingAndAFailureIsRetriedUntilConfirmed()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Offline;

        Assert.Equal(NativeSyncOutcome.Offline, (await rig.Monitor.SyncNowAsync()).Outcome);

        Assert.Equal([OwnerA], rig.Sync.Owners);
        Assert.Equal(1, rig.Monitor.Status.FailedAttempts);
        Assert.NotNull(rig.Monitor.Status.FailingSince);

        // The learner asked and it failed: the monitor keeps trying though nothing is pending.
        rig.Sync.Outcome = NativeSyncOutcome.Confirmed;
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Monitor.Status is
            { FailingSince: null, LastOutcome: NativeSyncOutcome.Confirmed });
        await Eventually(() => !rig.Monitor.IsBusy);
        Assert.Equal(2, rig.Sync.Owners.Count);
        Assert.Equal(0, rig.Delays.Waiting);
    }

    [Fact]
    public async Task SyncNowWithNothingPendingThatSucceedsStartsNothingElse()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);

        Assert.Equal(NativeSyncOutcome.Confirmed, (await rig.Monitor.SyncNowAsync()).Outcome);

        await Task.Delay(100);
        Assert.Equal(0, rig.Delays.Waiting);
        Assert.Equal([OwnerA], rig.Sync.Owners);
    }

    [Fact]
    public async Task AScreensOwnConfirmedSyncEndsTheRunOfFailures()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1);

        // A presenter's refresh confirmed the sync and cleared the flag itself.
        rig.Pending.MarkConfirmedIfUnchanged(OwnerA, rig.Pending.Revision(OwnerA));

        Assert.True(rig.Monitor.Status is
            { HasPendingWrites: false, FailingSince: null, FailedAttempts: 0 });
    }

    [Fact]
    public async Task ASyncThatThrowsCountsAsAFailedAttempt()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.During = _ => throw new InvalidOperationException("provider detail");

        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();

        await Eventually(() => rig.Monitor.Status is
            { FailedAttempts: 1, Syncing: false, LastOutcome: NativeSyncOutcome.Unconfirmed });
        Assert.True(rig.Pending.IsPending(OwnerA));
    }

    // The count of what waits must not go stale.

    [Fact]
    public async Task SyncNowReturnsWhatItsOwnAttemptLeftWaiting()
    {
        var counts = 0;
        using var rig = new Rig(waiting: (_, _) => Task.FromResult<int?>(Interlocked.Increment(ref counts) * 10));
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Offline;

        var attempt = await rig.Monitor.SyncNowAsync();

        Assert.Equal(new NativeSyncAttempt(NativeSyncOutcome.Offline, 10), attempt);
        Assert.Equal(new NativeSyncAttempt(NativeSyncOutcome.Confirmed),
            await ConfirmedAsync(rig));
    }

    private static async Task<NativeSyncAttempt> ConfirmedAsync(Rig rig)
    {
        rig.Sync.Outcome = NativeSyncOutcome.Confirmed;
        return await rig.Monitor.SyncNowAsync();
    }

    [Fact]
    public async Task AScreensOwnConfirmedSyncForgetsTheCount()
    {
        using var rig = new Rig(waiting: (_, _) => Task.FromResult<int?>(2));
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        rig.Pending.MarkPending(OwnerA);
        await rig.Delays.ReleaseNextAsync();
        await Eventually(() => rig.Monitor.Status.WaitingChanges == 2);

        rig.Pending.MarkConfirmedIfUnchanged(OwnerA, rig.Pending.Revision(OwnerA));

        Assert.Null(rig.Monitor.Status.WaitingChanges);
    }

    [Fact]
    public async Task ANewWriteDuringFailures_KeepsTheLastCount_SoTheNoticeDoesNotComeBackWithEveryWrite()
    {
        // Only the upload works: each attempt sends everything and finds nothing waiting.
        using var rig = new Rig(waiting: (_, _) => Task.FromResult<int?>(0));
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.DownloadFailed;
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1 && rig.Delays.Waiting == 1);
        var announced = NativeSyncNotices.AnnounceAfterFailedAttempts;

        rig.Pending.MarkPending(OwnerA);

        Assert.Equal(0, rig.Monitor.Status.WaitingChanges);
        Assert.False(SyncNoticeText.Shows(rig.Monitor.Status.WaitingChanges, announced));
    }

    [Fact]
    public async Task AWriteDuringARetryWait_IsTriedAfterTheSettleWait()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1 && rig.Delays.Waiting == 1);

        rig.Pending.MarkPending(OwnerA);

        // The retry wait gives way to the settle wait a write gets when nothing fails.
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Sync.Owners.Count == 2);
    }

    [Fact]
    public async Task AWriteDuringAFailingAttempt_ShortensTheRetryWaitThatFollows()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        // The second attempt runs inside a run of failures; a write lands while it runs.
        rig.Sync.During = owner =>
        {
            if (rig.Sync.Owners.Count == 2)
                rig.Pending.MarkPending(owner);
        };
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        Assert.Equal(NativeSyncMonitor.RetryDelays[0], await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 2);

        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
    }

    [Fact]
    public async Task WritesThatKeepComing_ShortenTheBackoffOncePerRunOfFailures()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Unconfirmed;
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1 && rig.Delays.Waiting == 1);

        rig.Pending.MarkPending(OwnerA);
        await Eventually(() => rig.Delays.Waiting == 1);
        // A write during the settle wait goes with the attempt that follows it.
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 2 && rig.Delays.Waiting == 1);

        // The backoff grows again, and a later write does not cut it short.
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.RetryDelays[1], await rig.Delays.ReleaseNextAsync());
    }

    [Fact]
    public async Task AWriteWhileOffline_DoesNotShortenTheRetryWait()
    {
        using var rig = new Rig();
        await rig.ActivateAsync(OwnerA);
        rig.Sync.Outcome = NativeSyncOutcome.Offline;
        rig.Pending.MarkPending(OwnerA);
        Assert.Equal(NativeSyncMonitor.SettleDelay, await rig.Delays.ReleaseNextAsync());
        await Eventually(() => rig.Monitor.Status.FailedAttempts == 1 && rig.Delays.Waiting == 1);

        // The network's return nudges the monitor; a write alone does not hurry it.
        rig.Pending.MarkPending(OwnerA);

        Assert.Equal(NativeSyncMonitor.RetryDelays[0], await rig.Delays.ReleaseNextAsync());
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
                Assert.Fail("The expected state was not reached within 10 seconds.");
            await Task.Delay(10);
        }
    }

    private sealed class Rig : IDisposable
    {
        private readonly NativeSliceFixture.ScratchPreferences _preferences = new();
        private readonly DeviceUserScopeProvider _scope = new();

        public Rig(Func<string, CancellationToken, Task<int?>>? waiting = null)
        {
            Pending = new NativePendingWrites().UsePersistentStore(_preferences);
            Monitor = new NativeSyncMonitor(Pending, Sync, _scope, _preferences,
                NullLogger<NativeSyncMonitor>.Instance, delay: Delays.DelayAsync, waitingChanges: waiting);
        }

        public NativePendingWrites Pending { get; }
        public RecordingSync Sync { get; } = new();
        public ManualDelays Delays { get; } = new();
        public NativeSyncMonitor Monitor { get; }

        public void Activate(string owner)
        {
            _preferences.Set(ActiveProfile.PreferenceKey, owner);
            _scope.SetActiveUser(owner);
        }

        /// <summary>
        /// Signs the owner in and waits for the check that sign-in starts, so a test's own
        /// write is not picked up by that check instead of by the pass under test.
        /// </summary>
        public async Task ActivateAsync(string owner)
        {
            Activate(owner);
            await Delays.ReleaseNextAsync();
            await Eventually(() => !Monitor.IsBusy);
        }

        public void ClearActiveProfile() =>
            _preferences.Remove(ActiveProfile.PreferenceKey);

        public void RestoreActiveProfile(string owner) =>
            _preferences.Set(ActiveProfile.PreferenceKey, owner);

        public void Dispose() => Monitor.Dispose();
    }

    private sealed class RecordingSync : INativeSyncReadiness
    {
        private readonly List<string> _owners = [];

        private int _calls;

        public NativeSyncOutcome Outcome { get; set; } = NativeSyncOutcome.Confirmed;
        public Func<int, NativeSyncOutcome>? OutcomeByCall { get; set; }
        public Action<string>? During { get; set; }
        public Task? Gate { get; set; }

        public IReadOnlyList<string> Owners
        {
            get
            {
                lock (_owners)
                    return _owners.ToArray();
            }
        }

        public async Task<NativeSyncOutcome> SynchronizeAsync(
            string userId, CancellationToken cancellationToken)
        {
            lock (_owners)
                _owners.Add(userId);
            var call = Interlocked.Increment(ref _calls);
            if (Gate is { } gate)
                await gate.WaitAsync(cancellationToken);
            During?.Invoke(userId);
            return OutcomeByCall?.Invoke(call) ?? Outcome;
        }
    }

    /// <summary>Waits that end only when the test releases them, so no test sleeps for real.</summary>
    private sealed class ManualDelays
    {
        private readonly object _gate = new();
        private readonly List<(TimeSpan Span, TaskCompletionSource Done)> _waiting = [];

        public int Waiting
        {
            get
            {
                lock (_gate)
                    return _waiting.Count;
            }
        }

        public Task DelayAsync(TimeSpan span, CancellationToken cancellationToken)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
                _waiting.Add((span, done));
            cancellationToken.Register(() =>
            {
                lock (_gate)
                    _waiting.RemoveAll(entry => ReferenceEquals(entry.Done, done));
                done.TrySetCanceled(cancellationToken);
            });
            return done.Task;
        }

        /// <summary>Ends the oldest wait and returns how long it was asked to be.</summary>
        public async Task<TimeSpan> ReleaseNextAsync()
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                lock (_gate)
                {
                    if (_waiting.Count > 0)
                    {
                        var (span, done) = _waiting[0];
                        _waiting.RemoveAt(0);
                        done.TrySetResult();
                        return span;
                    }
                }
                if (watch.Elapsed > TimeSpan.FromSeconds(10))
                    Assert.Fail("No wait was requested within 10 seconds.");
                await Task.Delay(10);
            }
        }
    }
}
