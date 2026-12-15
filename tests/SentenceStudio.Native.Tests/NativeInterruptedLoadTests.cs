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
        new IOException("Unable to read data from the transport connection", new SocketException(53)),
        new SocketException(53),
        // A request's timeout arrives as a cancellation around the timeout.
        new TaskCanceledException("The request was canceled", new TimeoutException()),
        new OperationCanceledException("cut off", new IOException("abort", new SocketException(53))),
        new InvalidOperationException("wrapper", new IOException("abort", new SocketException(53))),
        new AggregateException(new ArgumentException("first"), new SocketException(53)),
        new AggregateException(new TimeoutException()),
        new Exception("outer", new Exception("middle", new HttpRequestException("inner"))),
    };

    [Theory]
    [MemberData(nameof(CutOff))]
    public void ARequestThatWasCutOffIsRecognisedInWhateverShapeItArrives(Exception exception) =>
        Assert.True(NativeConnectionFailure.Is(exception, CancellationToken.None));

    public static TheoryData<Exception?> NotCutOff => new()
    {
        null,
        // The server answered: the connection worked, whatever else is wrong.
        new HttpRequestException("server error", null, System.Net.HttpStatusCode.InternalServerError),
        new HttpRequestException("not allowed", null, System.Net.HttpStatusCode.Forbidden),
        // An IOException with no socket error behind it is a file, a disk or a stream.
        new IOException("There is not enough space on the disk"),
        new EndOfStreamException(),
        new FileNotFoundException("no such clip"),
        new DirectoryNotFoundException("no such folder"),
        new InvalidOperationException("wrapper", new FileNotFoundException("no such clip")),
        // A cancellation or a timeout nobody can explain is not called a connection problem.
        new TaskCanceledException(),
        new OperationCanceledException(),
        new TimeoutException("a local lock"),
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
        Assert.False(NativeConnectionFailure.Is(
            new TaskCanceledException("stopped", new TimeoutException()), cancelled.Token));
        // A dropped connection is still one, cancelled or not.
        Assert.True(NativeConnectionFailure.Is(
            new IOException("abort", new SocketException(53)), cancelled.Token));
    }

    [Fact]
    public void AFailureIsDescribedByItsTypesFromTheOutsideIn_AndNeverByItsMessage()
    {
        var failure = new InvalidOperationException("request to https://example.test/secret failed",
            new HttpRequestException("token abc", new IOException("abort")));

        var described = NativeConnectionFailure.Describe(failure);

        Assert.Equal("InvalidOperationException > HttpRequestException > IOException", described);
        Assert.DoesNotContain("secret", described);
        Assert.DoesNotContain("abc", described);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStudyLoadCutOffMidRequest_SaysSo_OffersTheStatisticsItHas_AndLeavesNothingLoading(
        bool wrapped)
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        var loaded = await dashboard.LoadAsync();
        Assert.Equal(NativePhase.Ready, loaded.Phase);
        Assert.NotNull(loaded.VocabSummary);

        // The app is suspended while the refresh's sync is in flight; iOS drops the connection.
        fixture.Sync.DuringSynchronization = _ => throw (wrapped
            ? new IOException("Unable to read data from the transport connection", new SocketException(53))
            : new SocketException(53));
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
    public async Task AFailureTheHeadCaught_BecomesThePresentersOwnState_SoNoLaterReadBringsTheLoadBack()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA);
        fixture.Activate(NativeSliceFixture.UserA);
        var dashboard = fixture.Dashboard;
        await dashboard.LoadAsync();
        // A refresh leaves a loaded board on screen (issue 847); one after a failed load shows
        // the loading state, so the failure comes first.
        fixture.Sync.DuringSynchronization = _ => throw new HttpRequestException("offline");
        Assert.Equal(NativePhase.Error, (await dashboard.RefreshAsync()).Phase);
        // An action throws something the presenter does not handle while its load is running:
        // its own state is still "loading" when the head catches the failure.
        fixture.Sync.DuringSynchronization = _ => throw new NullReferenceException();
        await Assert.ThrowsAsync<NullReferenceException>(() => dashboard.RefreshAsync());
        Assert.Equal(NativePhase.Loading, dashboard.State.Phase);
        Assert.True(dashboard.State.StatisticsLoading);

        var reported = dashboard.ReportFailure(NativeText.SomethingWentWrong);

        Assert.Equal(NativePhase.Error, reported.Phase);
        Assert.Equal(NativeText.SomethingWentWrong, reported.ErrorKey);
        Assert.False(reported.StatisticsLoading);
        Assert.NotNull(reported.VocabSummary);
        // A later quiet read (coming back to the Study tab) keeps the failure, not a spinner.
        var afterRead = await dashboard.RefreshVocabularyAsync();
        Assert.Equal(NativePhase.Error, afterRead.Phase);
        Assert.False(afterRead.StatisticsLoading);

        // With nobody signed in the failure is the owner's block, as everywhere else.
        fixture.LoseOwner();
        Assert.Equal(NativePhase.Blocked, dashboard.ReportFailure(NativeText.SomethingWentWrong).Phase);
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
