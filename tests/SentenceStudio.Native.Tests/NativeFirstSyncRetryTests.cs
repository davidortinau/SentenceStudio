using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native.Adapters;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Issue 856: a first sync after sign-in timed out and showed "Cannot reach the server"; Retry,
/// tapped right away, repeated that failure without asking the server, because a timeout keeps
/// blocking readiness failing fast for 45 seconds.
/// </summary>
public sealed class NativeFirstSyncRetryTests
{
    [Fact]
    public async Task RetryAfterAFirstSyncTimeout_ReachesTheServer_AndEndsOnTheDashboard()
    {
        using var fixture = new NativeSliceFixture(ownerBoundReadiness: true);
        var reachability = fixture.Provider.GetRequiredService<NativeServerReachability>();
        var serverAnswers = false;
        fixture.RemoteSync.RunAsync = async cancellationToken =>
        {
            if (!serverAnswers)
            {
                // What NativeSyncResponseTimeoutHandler does when the server does not answer.
                reachability.RecordFailure();
                throw new HttpRequestException("The sync server did not respond.",
                    new TimeoutException());
            }
            await fixture.SeedProfileAsync(NativeSliceFixture.UserA);
            cancellationToken.ThrowIfCancellationRequested();
        };
        var auth = fixture.Auth;

        var failed = await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password");
        Assert.Equal(NativePhase.PendingSync, failed.Phase);
        Assert.Equal(NativeText.ConnectionError, failed.ErrorKey);
        Assert.Equal(NativeSliceFixture.UserA, failed.UserId);
        Assert.Equal(1, fixture.RemoteSync.Calls);

        // The server answers again, and the learner taps Retry within the 45-second window.
        serverAnswers = true;
        var phases = new List<NativePhase>();
        auth.StateChanged += state => phases.Add(state.Phase);
        var retried = await auth.RetryReadinessAsync();

        Assert.Equal(2, fixture.RemoteSync.Calls);
        Assert.Contains(NativePhase.Loading, phases);
        Assert.Equal(NativePhase.Ready, retried.Phase);
        Assert.Equal(NativeDestination.Dashboard, retried.Destination);
        Assert.Null(retried.ErrorKey);
    }

    [Fact]
    public async Task RetryAgainstAServerStillDown_TriesOnce_AndSaysSoAgain()
    {
        using var fixture = new NativeSliceFixture(ownerBoundReadiness: true);
        var reachability = fixture.Provider.GetRequiredService<NativeServerReachability>();
        fixture.RemoteSync.RunAsync = _ =>
        {
            reachability.RecordFailure();
            throw new HttpRequestException("The sync server did not respond.",
                new TimeoutException());
        };
        var auth = fixture.Auth;

        Assert.Equal(NativePhase.PendingSync,
            (await auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
        var retried = await auth.RetryReadinessAsync();

        Assert.Equal(2, fixture.RemoteSync.Calls);
        Assert.Equal(NativePhase.PendingSync, retried.Phase);
        Assert.Equal(NativeText.ConnectionError, retried.ErrorKey);
        // The new failure is remembered again for the steps that follow it.
        Assert.True(reachability.IsRecentlyUnreachable);
    }
}
