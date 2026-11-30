using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Notices;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Captain, 2026-11-30: Study showed "Unable to load plan: An unexpected error occurred" after
/// the phone suspended the app mid-request and iOS dropped the connection. A cut-off request is
/// recognised whatever shape it arrives in, the Study load names it and leaves nothing spinning,
/// and an error nothing recognises is kept as a notice.
/// </summary>
public sealed class NativeInterruptedLoadTests
{
    public static TheoryData<Exception> CutOff => new()
    {
        new HttpRequestException("connection lost"),
        new IOException("Software caused connection abort"),
        new SocketException(53),
        new TimeoutException(),
        new TaskCanceledException(),
        new OperationCanceledException(),
        new InvalidOperationException("wrapper", new IOException("abort")),
        new AggregateException(new ArgumentException("first"), new SocketException(53)),
        new Exception("outer", new Exception("middle", new HttpRequestException("inner"))),
    };

    [Theory]
    [MemberData(nameof(CutOff))]
    public void ARequestThatWasCutOffIsRecognisedInWhateverShapeItArrives(Exception exception) =>
        Assert.True(NativeConnectionFailure.Is(exception, CancellationToken.None));

    public static TheoryData<Exception?> NotCutOff => new()
    {
        null,
        new InvalidOperationException("a real bug"),
        new ArgumentNullException("value"),
        new NullReferenceException(),
        new UnauthorizedAccessException(),
        new Exception("outer", new InvalidOperationException("inner")),
    };

    [Theory]
    [MemberData(nameof(NotCutOff))]
    public void AnyOtherErrorIsNotCalledAConnectionFailure(Exception? exception) =>
        Assert.False(NativeConnectionFailure.Is(exception, CancellationToken.None));

    [Fact]
    public void ACancelTheCallerAskedForIsNotAFailure()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.False(NativeConnectionFailure.Is(new OperationCanceledException(), cancelled.Token));
        Assert.False(NativeConnectionFailure.Is(new TaskCanceledException(), cancelled.Token));
        // A dropped connection is still one, cancelled or not.
        Assert.True(NativeConnectionFailure.Is(new IOException("abort"), cancelled.Token));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(SocketException))]
    public async Task AStudyLoadCutOffMidRequest_SaysSo_OffersTheStatisticsItHas_AndLeavesNothingLoading(
        Type failure)
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        var loaded = await dashboard.LoadAsync();
        Assert.Equal(NativePhase.Ready, loaded.Phase);
        Assert.NotNull(loaded.VocabSummary);

        // The app is suspended while the refresh's sync is in flight; iOS drops the connection.
        fixture.Sync.DuringSynchronization = _ => throw (Exception)Activator.CreateInstance(failure)!;
        var failed = await dashboard.RefreshAsync();

        Assert.Equal(NativePhase.Error, failed.Phase);
        Assert.Equal(NativeText.ConnectionInterrupted, failed.ErrorKey);
        Assert.False(failed.StatisticsLoading);
        // What was read before stays on screen, and the section shows no error of its own.
        Assert.NotNull(failed.VocabSummary);
        Assert.Null(NativeDashboardPresenter.VocabularySectionErrorKey(failed));

        // Retry (or the automatic reload on return) loads it again.
        fixture.Sync.DuringSynchronization = null;
        var again = await dashboard.RefreshAsync();
        Assert.Equal(NativePhase.Ready, again.Phase);
    }

    [Fact]
    public void AProblemAScreenAlreadyShowed_IsKeptOnceWithItsLatestDetail_Unread_AndNotAnnounced()
    {
        var preferences = new NativeSliceFixture.ScratchPreferences();
        var scope = new DeviceUserScopeProvider();
        var clock = new NativeNoticeCenterTests.ManualClock(new DateTimeOffset(2026, 11, 30, 18, 46, 47, TimeSpan.Zero));
        var center = new NativeNoticeCenter(scope, preferences, NullLogger<NativeNoticeCenter>.Instance, clock);
        var announced = 0;
        center.Announced += _ => announced++;

        // Nobody signed in: nothing is kept.
        center.Record("problem.study", NativeNoticeKind.Problem, "title", "body", "IOException");
        Assert.Equal(NativeNoticeState.Empty, center.State);

        preferences.Set(UserProfileRepository.ActiveProfileIdKey, "owner-a");
        scope.SetActiveUser("owner-a");
        center.Record("problem.study", NativeNoticeKind.Problem, "title", "body", "InvalidOperationException");
        clock.Advance(TimeSpan.FromMinutes(5));
        center.Record("problem.study", NativeNoticeKind.Problem, "title", "body", "NullReferenceException");

        Assert.Empty(center.State.NeedsAttention);
        var kept = Assert.Single(center.State.Earlier);
        Assert.Equal((NativeNoticeKind.Problem, "NullReferenceException", false, false),
            (kept.Kind, kept.Argument, kept.Active, kept.Read));
        Assert.Equal(clock.GetUtcNow(), kept.At);
        Assert.Equal(1, center.State.Unread);
        // The screen already said it: no toast repeats it.
        Assert.Equal(0, announced);

        // It survives a restart with its kind.
        var restarted = new NativeNoticeCenter(scope, preferences, NullLogger<NativeNoticeCenter>.Instance, clock);
        Assert.Equal(NativeNoticeKind.Problem, Assert.Single(restarted.State.Earlier).Kind);
    }
}
