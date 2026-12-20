using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Notices;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The store behind Sam's notifications (Captain, 2026-11-30): a notice is announced once,
/// counted until read, kept as history when it resolves, and never shown to another owner.
/// </summary>
public sealed class NativeNoticeCenterTests
{
    private const string OwnerA = "owner-a";
    private const string OwnerB = "owner-b";

    [Fact]
    public void ACondition_IsAnnouncedOnce_CountedUntilRead_AndKeptAsHistoryWhenItEnds()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);

        rig.RaiseSync(OwnerA, "body.server");

        var notice = Assert.Single(rig.Center.State.NeedsAttention);
        Assert.Equal(("sync.waiting", true, false), (notice.Key, notice.Active, notice.Read));
        Assert.Equal(1, rig.Center.State.Unread);
        Assert.Equal(["sync.waiting"], rig.Announced);
        var raisedAt = notice.At;

        // The same condition, still true, with a different reason: the text follows it, and
        // nothing is announced or counted again.
        rig.Clock.Advance(TimeSpan.FromSeconds(30));
        rig.Center.MarkAllRead();
        rig.RaiseSync(OwnerA, "body.offline");
        notice = Assert.Single(rig.Center.State.NeedsAttention);
        Assert.Equal("body.offline", notice.BodyKey);
        Assert.Equal(raisedAt, notice.At);
        Assert.True(notice.Read);
        Assert.Equal(0, rig.Center.State.Unread);
        Assert.Equal(["sync.waiting"], rig.Announced);

        rig.Clock.Advance(TimeSpan.FromMinutes(2));
        rig.Center.Resolve(OwnerA, "sync.waiting", "title.synced", "body.synced");
        Assert.Empty(rig.Center.State.NeedsAttention);
        var resolved = Assert.Single(rig.Center.State.Earlier);
        Assert.Equal(("title.synced", "body.synced", false, true),
            (resolved.TitleKey, resolved.BodyKey, resolved.Active, resolved.Read));
        Assert.Equal(rig.Clock.GetUtcNow(), resolved.At);
        Assert.Empty(resolved.Actions);
        Assert.Equal(0, rig.Center.State.Unread);
    }

    [Fact]
    public void AConditionThatComesBack_IsAnnouncedAndCountedAgain()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);
        rig.RaiseSync(OwnerA, "body.server");
        rig.Center.Resolve(OwnerA, "sync.waiting", "title.synced");

        rig.RaiseSync(OwnerA, "body.server");

        Assert.Single(rig.Center.State.NeedsAttention);
        Assert.Empty(rig.Center.State.Earlier);
        Assert.Equal(1, rig.Center.State.Unread);
        Assert.Equal(["sync.waiting", "sync.waiting"], rig.Announced);
    }

    [Fact]
    public void ResolvingAConditionThatIsNotActive_ChangesNothing()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);
        var changes = 0;
        rig.Center.Changed += _ => changes++;

        rig.Center.Resolve(OwnerA, "sync.waiting", "title.synced");

        Assert.Equal(NativeNoticeState.Empty.Unread, rig.Center.State.Unread);
        Assert.Empty(rig.Center.State.Earlier);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void NoticesAndTheirReadState_SurviveARestart()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);
        rig.RaiseSync(OwnerA, "body.server", key: "first");
        rig.Clock.Advance(TimeSpan.FromMinutes(1));
        rig.Center.Resolve(OwnerA, "first", "title.synced", "body.synced");
        rig.Clock.Advance(TimeSpan.FromMinutes(1));
        rig.RaiseSync(OwnerA, "body.offline");

        var restarted = rig.NewCenter();

        Assert.Equal(1, restarted.State.Unread);
        Assert.Equal(rig.Center.State, restarted.State);
        Assert.Equal(["sync.waiting"], restarted.State.NeedsAttention.Select(n => n.Key));
        var history = Assert.Single(restarted.State.Earlier);
        Assert.Equal(("first", "title.synced", true), (history.Key, history.TitleKey, history.Read));
        Assert.Equal([NativeNoticeAction.SyncNow],
            restarted.State.NeedsAttention[0].Actions.AsEnumerable());
    }

    [Fact]
    public void AnotherOwnerOnTheSameDevice_SeesNoneOfThem_AndEachKeepsTheirOwn()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);
        rig.RaiseSync(OwnerA, "body.server");

        rig.Activate(OwnerB);
        Assert.Equal(NativeNoticeState.Empty, rig.Center.State);
        rig.RaiseSync(OwnerB, "body.offline", key: "other");
        Assert.Equal(["other"], rig.Center.State.NeedsAttention.Select(n => n.Key));

        rig.Activate(OwnerA);
        Assert.Equal(["sync.waiting"], rig.Center.State.NeedsAttention.Select(n => n.Key));
        Assert.Empty(rig.Center.State.Earlier);
    }

    [Fact]
    public void ANoticeForAnOwnerWhoIsNotSignedIn_IsDropped()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);

        rig.RaiseSync(OwnerB, "body.server");
        rig.Center.Resolve(OwnerB, "sync.waiting", "title.synced");

        Assert.Equal(NativeNoticeState.Empty, rig.Center.State);
        Assert.Empty(rig.Announced);
        rig.Activate(OwnerB);
        Assert.Equal(NativeNoticeState.Empty, rig.Center.State);
    }

    [Fact]
    public void WithNobodySignedIn_ThereIsNothingAndNothingIsStored()
    {
        var rig = new Rig();

        rig.RaiseSync(OwnerA, "body.server");
        rig.Center.MarkAllRead();

        Assert.Equal(NativeNoticeState.Empty, rig.Center.State);
        Assert.Equal(string.Empty,
            rig.Preferences.Get(NativeNoticeCenter.StoreKeyPrefix + OwnerA, string.Empty));
    }

    [Fact]
    public void TheHistoryKeepsItsNewestEntries_AndEveryActiveCondition()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);
        rig.RaiseSync(OwnerA, "body.server");
        for (var index = 0; index < NativeNoticeCenter.EarlierLimit + 5; index++)
        {
            rig.Clock.Advance(TimeSpan.FromMinutes(1));
            rig.RaiseSync(OwnerA, "body.server", key: $"past.{index}");
            rig.Center.Resolve(OwnerA, $"past.{index}", "title.synced");
        }

        Assert.Single(rig.Center.State.NeedsAttention);
        Assert.Equal(NativeNoticeCenter.EarlierLimit, rig.Center.State.Earlier.Length);
        Assert.Equal($"past.{NativeNoticeCenter.EarlierLimit + 4}", rig.Center.State.Earlier[0].Key);
        Assert.DoesNotContain(rig.Center.State.Earlier, notice => notice.Key == "past.0");
    }

    [Fact]
    public void AStoredHistoryThatCannotBeRead_StartsAgainInsteadOfFailing()
    {
        var rig = new Rig();
        rig.Activate(OwnerA);
        rig.Preferences.Set(NativeNoticeCenter.StoreKeyPrefix + OwnerA, "{ not json");

        Assert.Equal(NativeNoticeState.Empty, rig.Center.State);
        rig.RaiseSync(OwnerA, "body.server");
        Assert.Single(rig.NewCenter().State.NeedsAttention);
    }

    [Fact]
    public void ANoticesTime_IsOnTheLearnersClock_TheTimeForToday_TheDayOtherwise()
    {
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        // 7:41 PM in St. Louis on November 29 is 01:41 UTC on November 30.
        var central = TimeSpan.FromHours(-6);
        var now = new DateTimeOffset(2026, 11, 29, 21, 0, 0, central);
        var raisedUtc = new DateTimeOffset(2026, 11, 30, 1, 41, 0, TimeSpan.Zero);

        Assert.Equal("7:41\u202fPM", NativeNoticeFormat.When(raisedUtc, now, english));
        Assert.Equal("November 28",
            NativeNoticeFormat.When(new DateTimeOffset(2026, 11, 28, 15, 0, 0, TimeSpan.Zero), now, english));
        Assert.Equal("11월 28일", NativeNoticeFormat.When(
            new DateTimeOffset(2026, 11, 28, 15, 0, 0, TimeSpan.Zero), now,
            System.Globalization.CultureInfo.GetCultureInfo("ko-KR")));
    }

    private sealed class Rig
    {
        private readonly DeviceUserScopeProvider _scope = new();

        public Rig()
        {
            Center = NewCenter();
            Center.Announced += notice => Announced.Add(notice.Key);
        }

        public NativeSliceFixture.ScratchPreferences Preferences { get; } = new();
        public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 11, 30, 16, 0, 0, TimeSpan.Zero));
        public NativeNoticeCenter Center { get; }
        public List<string> Announced { get; } = [];

        public NativeNoticeCenter NewCenter() =>
            new(_scope, Preferences, NullLogger<NativeNoticeCenter>.Instance, Clock);

        public void Activate(string owner)
        {
            Preferences.Set(ActiveProfile.PreferenceKey, owner);
            _scope.SetActiveUser(owner);
        }

        public void RaiseSync(string owner, string bodyKey, string key = "sync.waiting") =>
            Center.Raise(owner, key, NativeNoticeKind.Sync, NativeNoticeSeverity.Warning,
                "title.waiting", bodyKey, actions: [NativeNoticeAction.SyncNow]);
    }

    internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}

/// <summary>
/// The rule that turns the sync monitor's status into the one sync notice: quiet while a sync
/// is retried, a notice after about a minute of failures, resolved by a confirmed sync.
/// </summary>
public sealed class NativeSyncNoticesTests
{
    private const string Owner = "owner-a";
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AFailingSyncBecomesANoticeOnlyAfterSeveralAttempts_AndAConfirmedSyncResolvesIt()
    {
        var (center, notices, announced) = Rig();

        for (var attempt = 1; attempt < NativeSyncNotices.AnnounceAfterFailedAttempts; attempt++)
            notices.Apply(Owner, Failing(attempt, NativeSyncOutcome.Unconfirmed));
        Assert.Equal(NativeNoticeState.Empty, center.State);

        notices.Apply(Owner, Failing(NativeSyncNotices.AnnounceAfterFailedAttempts, NativeSyncOutcome.Unconfirmed));
        var notice = Assert.Single(center.State.NeedsAttention);
        Assert.Equal((NativeSyncNotices.WaitingKey, "NativeNotice_SyncWaitingTitle", "NativeNotice_SyncWaitingServer"),
            (notice.Key, notice.TitleKey, notice.BodyKey));
        Assert.Equal([NativeNoticeAction.SyncNow], notice.Actions.AsEnumerable());
        Assert.Equal(1, center.State.Unread);

        // The reason changes; the attempt in progress changes nothing.
        notices.Apply(Owner, Failing(5, NativeSyncOutcome.Offline));
        notices.Apply(Owner, Failing(5, NativeSyncOutcome.Offline) with { Syncing = true });
        Assert.Equal("NativeNotice_SyncWaitingOffline", Assert.Single(center.State.NeedsAttention).BodyKey);
        Assert.Single(announced);

        notices.Apply(Owner, new NativeSyncStatus(false, false, NativeSyncOutcome.Confirmed, Start, null, 0));
        Assert.Empty(center.State.NeedsAttention);
        Assert.Equal("NativeNotice_SyncedTitle", Assert.Single(center.State.Earlier).TitleKey);
        Assert.Equal(0, center.State.Unread);
    }

    [Fact]
    public void TheNotice_SaysHowManyChangesWait_AndIsNotRaisedWhenNothingWaits()
    {
        var (center, notices, announced) = Rig();
        var after = NativeSyncNotices.AnnounceAfterFailedAttempts;

        // Nothing of the learner's is waiting: a failed sync puts no work at risk.
        notices.Apply(Owner, Failing(after, NativeSyncOutcome.Offline) with { WaitingChanges = 0 });
        Assert.Equal(NativeNoticeState.Empty, center.State);

        notices.Apply(Owner, Failing(after + 1, NativeSyncOutcome.Offline) with { WaitingChanges = 1 });
        var one = Assert.Single(center.State.NeedsAttention);
        Assert.Equal(("NativeNotice_SyncOfflineOneWaiting", "1"), (one.BodyKey, one.Argument));

        notices.Apply(Owner, Failing(after + 2, NativeSyncOutcome.Unconfirmed) with { WaitingChanges = 3 });
        var several = Assert.Single(center.State.NeedsAttention);
        Assert.Equal(("NativeNotice_SyncServerManyWaiting", "3"), (several.BodyKey, several.Argument));
        Assert.Single(announced);

        // A screen's own sync sent everything, and the next background attempt failed: nothing
        // waits, so it is over, said as what happened (the changes went up), not "Synced".
        notices.Apply(Owner, Failing(after + 3, NativeSyncOutcome.Offline) with { WaitingChanges = 0 });
        Assert.Empty(center.State.NeedsAttention);
        var sent = Assert.Single(center.State.Earlier);
        Assert.Equal(("NativeNotice_SyncSentTitle", "NativeNotice_SyncSentBody"), (sent.TitleKey, sent.BodyKey));
    }

    [Fact]
    public void FailuresThatGoOn_WithNothingWaiting_SayOtherDevicesChangesMayBeMissing()
    {
        var (center, notices, _) = Rig();
        var shows = SyncNoticeText.PersistentFailureAttempts;

        notices.Apply(Owner, Failing(shows - 1, NativeSyncOutcome.Unconfirmed) with { WaitingChanges = 0 });
        Assert.Empty(center.State.NeedsAttention);

        notices.Apply(Owner, Failing(shows, NativeSyncOutcome.Unconfirmed) with { WaitingChanges = 0 });
        Assert.Equal("NativeNotice_SyncNotArriving", Assert.Single(center.State.NeedsAttention).BodyKey);

        notices.Apply(Owner, Failing(shows + 1, NativeSyncOutcome.Offline) with { WaitingChanges = 0 });
        Assert.Equal("NativeNotice_SyncNotArrivingOffline", Assert.Single(center.State.NeedsAttention).BodyKey);
    }

    [Fact]
    public void AFailedDownload_IsNotSaidAsTheServerNotAnswering()
    {
        var (center, notices, _) = Rig();

        notices.Apply(Owner, Failing(SyncNoticeText.PersistentFailureAttempts, NativeSyncOutcome.DownloadFailed)
            with { WaitingChanges = 0 });

        Assert.Equal("NativeNotice_SyncNotArriving", Assert.Single(center.State.NeedsAttention).BodyKey);
        Assert.Equal("NativeNotice_SyncNotArriving", NativeSyncNowText.FailureKey(NativeSyncOutcome.DownloadFailed));
        Assert.Equal("NativeNotice_SyncNotArriving",
            NativeSyncNowText.Failure(NativeSyncOutcome.DownloadFailed, Start, waitingChanges: 0)!.Key);
    }

    [Fact]
    public void TheMonitor_CountsWhatWaitsForTheSignedInOwner_AfterAFailedAttempt()
    {
        var preferences = new NativeSliceFixture.ScratchPreferences();
        var scope = new DeviceUserScopeProvider();
        var pending = new NativePendingWrites().UsePersistentStore(preferences);
        var center = new NativeNoticeCenter(scope, preferences, NullLogger<NativeNoticeCenter>.Instance);
        var counted = new List<string>();
        using var monitor = new NativeSyncMonitor(pending, new AlwaysOffline(), scope, preferences,
            NullLogger<NativeSyncMonitor>.Instance, delay: (_, _) => Task.CompletedTask,
            waitingChanges: (owner, _) =>
            {
                lock (counted)
                    counted.Add(owner);
                return Task.FromResult<int?>(owner == Owner ? 2 : 9);
            });
        using var notices = new NativeSyncNotices(monitor, center);
        preferences.Set(ActiveProfile.PreferenceKey, Owner);
        scope.SetActiveUser(Owner);

        pending.MarkPending(Owner);

        SpinWait.SpinUntil(() => center.State.NeedsAttention.Length == 1, TimeSpan.FromSeconds(10));
        var notice = Assert.Single(center.State.NeedsAttention);
        Assert.Equal(("NativeNotice_SyncOfflineManyWaiting", "2"), (notice.BodyKey, notice.Argument));
        Assert.Equal(2, monitor.Status.WaitingChanges);
        lock (counted)
            Assert.All(counted, owner => Assert.Equal(Owner, owner));
    }

    [Fact]
    public void AnOrdinaryConfirmedSync_LeavesNoNotice()
    {
        var (center, notices, announced) = Rig();

        notices.Apply(Owner, NativeSyncStatus.Idle with { HasPendingWrites = true });
        notices.Apply(Owner, NativeSyncStatus.Idle with { HasPendingWrites = true, Syncing = true });
        notices.Apply(Owner, new NativeSyncStatus(false, false, NativeSyncOutcome.Confirmed, Start, null, 0));
        notices.Apply(string.Empty, NativeSyncStatus.Idle);

        Assert.Equal(NativeNoticeState.Empty, center.State);
        Assert.Empty(announced);
    }

    [Fact]
    public void ANoticeKeptFromAnEarlierRun_IsResolvedOnceNothingIsPending()
    {
        var (center, notices, _) = Rig();
        // The app was closed while the notice was up; this run has seen no sync outcome.
        notices.Apply(Owner, Failing(NativeSyncNotices.AnnounceAfterFailedAttempts, NativeSyncOutcome.Offline));
        Assert.Single(center.State.NeedsAttention);

        // Still pending and nothing known: it stays.
        notices.Apply(Owner, NativeSyncStatus.Idle with { HasPendingWrites = true });
        Assert.Single(center.State.NeedsAttention);

        // Nothing pending (only a confirmed sync clears that flag): it is over.
        notices.Apply(Owner, NativeSyncStatus.Idle);
        Assert.Empty(center.State.NeedsAttention);
        Assert.Equal("NativeNotice_SyncedTitle", Assert.Single(center.State.Earlier).TitleKey);
    }

    [Fact]
    public void ANudgeWithNothingPending_EndsANoticeKeptFromAnEarlierRun()
    {
        var preferences = new NativeSliceFixture.ScratchPreferences();
        var scope = new DeviceUserScopeProvider();
        var pending = new NativePendingWrites().UsePersistentStore(preferences);
        var center = new NativeNoticeCenter(scope, preferences, NullLogger<NativeNoticeCenter>.Instance);
        preferences.Set(ActiveProfile.PreferenceKey, Owner);
        scope.SetActiveUser(Owner);
        // Left by the last run of the app; this run's sign-in synced and nothing is pending.
        center.Raise(Owner, NativeSyncNotices.WaitingKey, NativeNoticeKind.Sync,
            NativeNoticeSeverity.Warning, "NativeNotice_SyncWaitingTitle", "NativeNotice_SyncWaitingServer",
            actions: [NativeNoticeAction.SyncNow]);
        var sync = new AlwaysOffline();
        using var monitor = new NativeSyncMonitor(pending, sync, scope, preferences,
            NullLogger<NativeSyncMonitor>.Instance, delay: (_, token) => Task.Delay(Timeout.Infinite, token));
        using var notices = new NativeSyncNotices(monitor, center);

        // What the head does after the first Study load.
        monitor.Nudge();

        SpinWait.SpinUntil(() => center.State.NeedsAttention.Length == 0, TimeSpan.FromSeconds(10));
        Assert.Empty(center.State.NeedsAttention);
        Assert.Equal("NativeNotice_SyncedTitle", Assert.Single(center.State.Earlier).TitleKey);
    }

    [Fact]
    public void TheMonitorsOwnFailuresReachTheNotice()
    {
        var preferences = new NativeSliceFixture.ScratchPreferences();
        var scope = new DeviceUserScopeProvider();
        var pending = new NativePendingWrites().UsePersistentStore(preferences);
        var center = new NativeNoticeCenter(scope, preferences, NullLogger<NativeNoticeCenter>.Instance);
        var sync = new AlwaysOffline();
        using var monitor = new NativeSyncMonitor(pending, sync, scope, preferences,
            NullLogger<NativeSyncMonitor>.Instance, delay: (_, _) => Task.CompletedTask);
        using var notices = new NativeSyncNotices(monitor, center);
        preferences.Set(ActiveProfile.PreferenceKey, Owner);
        scope.SetActiveUser(Owner);

        pending.MarkPending(Owner);

        // No wait is real here, so the retries run back to back until the notice appears.
        SpinWait.SpinUntil(() => center.State.NeedsAttention.Length == 1, TimeSpan.FromSeconds(10));
        Assert.Equal("NativeNotice_SyncWaitingOffline", Assert.Single(center.State.NeedsAttention).BodyKey);

        sync.Outcome = NativeSyncOutcome.Confirmed;
        SpinWait.SpinUntil(() => center.State.NeedsAttention.Length == 0, TimeSpan.FromSeconds(10));
        Assert.Empty(center.State.NeedsAttention);
        Assert.Equal("NativeNotice_SyncedTitle", Assert.Single(center.State.Earlier).TitleKey);
    }

    private static NativeSyncStatus Failing(int attempts, NativeSyncOutcome outcome) =>
        new(true, false, outcome, null, Start, attempts);

    private static (NativeNoticeCenter Center, NativeSyncNotices Notices, List<string> Announced) Rig()
    {
        var preferences = new NativeSliceFixture.ScratchPreferences();
        var scope = new DeviceUserScopeProvider();
        preferences.Set(ActiveProfile.PreferenceKey, Owner);
        scope.SetActiveUser(Owner);
        var center = new NativeNoticeCenter(scope, preferences, NullLogger<NativeNoticeCenter>.Instance);
        var announced = new List<string>();
        center.Announced += notice => announced.Add(notice.Key);
        var monitor = new NativeSyncMonitor(new NativePendingWrites().UsePersistentStore(preferences),
            new AlwaysOffline(), scope, preferences, NullLogger<NativeSyncMonitor>.Instance,
            delay: (_, token) => Task.Delay(Timeout.Infinite, token));
        return (center, new NativeSyncNotices(monitor, center), announced);
    }

    private sealed class AlwaysOffline : INativeSyncReadiness
    {
        public volatile NativeSyncOutcome Outcome = NativeSyncOutcome.Offline;

        public async Task<NativeSyncOutcome> SynchronizeAsync(string userId, CancellationToken cancellationToken)
        {
            // Yields so back-to-back retries do not starve the test's own thread.
            await Task.Delay(5, cancellationToken);
            return Outcome;
        }
    }
}
