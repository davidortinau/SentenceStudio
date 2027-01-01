using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.Sync;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Tests.Device.Starting;

/// <summary>The start asks the sync, and does not wait on a request that nobody answers.</summary>
public sealed class NativeStartConfirmationTests
{
    [Theory]
    [InlineData(NativeSyncOutcome.Confirmed, true)]
    [InlineData(NativeSyncOutcome.Offline, false)]
    [InlineData(NativeSyncOutcome.Unconfirmed, false)]
    public async Task OnlyAConfirmedSyncConfirms(NativeSyncOutcome outcome, bool confirms) =>
        Assert.Equal(confirms, await new NativeStartConfirmation(new Sync(_ => Task.FromResult(outcome))).ConfirmAsync("a"));

    [Fact]
    public async Task ARequestNobodyAnswers_IsEndedAtTheLimit_SoThatRetrySendsANewOne()
    {
        var ended = false;
        var confirmation = new NativeStartConfirmation(new Sync(async token =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                ended = true;
            }
            return NativeSyncOutcome.Confirmed;
        })) { Limit = TimeSpan.FromMilliseconds(50) };
        Assert.False(await confirmation.ConfirmAsync("a"));
        Assert.True(ended);

        // Who leaves is not told that the server is away.
        using var left = new CancellationTokenSource(10);
        var waiting = new NativeStartConfirmation(new Sync(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return NativeSyncOutcome.Confirmed;
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.ConfirmAsync("a", left.Token));
    }

    [Fact]
    public async Task TryingAgain_ReachesTheServer_AndDoesNotRepeatARememberedFailure()
    {
        var reachability = new NativeServerReachability();
        var confirmation = new NativeStartConfirmation(new Sync(_ => Task.FromResult(
            reachability.IsRecentlyUnreachable ? NativeSyncOutcome.Unconfirmed : NativeSyncOutcome.Confirmed)), reachability);
        reachability.RecordFailure();
        Assert.False(await confirmation.ConfirmAsync("a"));
        confirmation.TryAgain();
        Assert.True(await confirmation.ConfirmAsync("a"));
    }

    [Fact]
    public async Task OnlyTheLearnersRetry_TriesAgain()
    {
        using var host = new StartHost { Online = false };
        await host.RegisteredAsync(StartHost.A, "Jamie", null, string.Empty);
        var start = await host.OpenSignedInAsync(StartHost.A, StartHost.EmailA);
        Assert.Equal((StartProblem.Offline, 0), (start.State.Problem, host.TriesAgain));
        await start.RetryAsync();
        Assert.Equal(1, host.TriesAgain);
    }

    private sealed class Sync(Func<CancellationToken, Task<NativeSyncOutcome>> answer) : INativeSyncReadiness
    {
        public Task<NativeSyncOutcome> SynchronizeAsync(string userId, CancellationToken cancellationToken) => answer(cancellationToken);
    }
}
