using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services.Speech;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using SettingsPage = SentenceStudio.WebUI.Pages.Settings;

namespace SentenceStudio.UI.Tests.Settings;

/// <summary>
/// The MAUI apps' Sync now in Settings and their sync notice (parity plan, "Later"): offered only
/// where the host registers <see cref="DeviceSyncStatus"/> (never on the web); a confirmed Sync now
/// applies the learner's device settings again; a failure is said under the row and in the notice,
/// for the learner it was for only.
/// </summary>
public sealed class DeviceSyncNowTests
{
    private const string Owner = ActivityPageFixture.OwnerA;
    private const string Other = ActivityPageFixture.OwnerB;

    [Fact]
    public async Task OnTheWeb_ThereIsNoSyncNow_AndNoNotice()
    {
        await using var fixture = await SettingsPageFixture.CreateAsync();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var (noticeId, _) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();

        Has(fixture, id, "settings-sync-now").Should().BeFalse();
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse();
        fixture.Services.GetRequiredService<DeviceSyncNow>().IsOffered.Should().BeFalse();
    }

    [Fact]
    public async Task AConfirmedSyncNow_AppliesWhatCameDown_AndSaysWhenItSynced()
    {
        var sync = new FakeDeviceSync();
        await using var fixture = await MauiFixtureAsync(sync);
        var quiz = fixture.Services.GetRequiredService<VocabularyQuizPreferences>();
        quiz.HideChoicesUntilRevealed.Should().BeFalse();
        // What the server has for the learner, and for another learner on the same device.
        sync.OnSync = async db =>
        {
            db.LearnerSettings.Add(Setting(Owner, LearnerSettings.QuizChoicesHidden, "true"));
            db.LearnerSettings.Add(Setting(Other, LearnerSettings.QuizDirection, "Mixed"));
            await db.SaveChangesAsync();
        };
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await sync.Ran.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitIdleAsync(fixture);

        quiz.HideChoicesUntilRevealed.Should().BeTrue("the learner's row came down and was applied");
        quiz.DisplayDirection.Should().NotBe("Mixed", "the other learner's row is not this learner's");
        var caption = Text(fixture, id, "settings-sync-caption");
        caption.Should().StartWith("Last synced ");
        fixture.Renderer.Unhandled.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, "Couldn't sync: the server isn't answering.", "The server isn't answering.")]
    [InlineData(true, "Couldn't sync: you're offline.", "You're offline.")]
    public async Task AFailedSyncNow_IsSaidUnderTheRow_AndTheNoticeShowsUntilASyncConfirms(
        bool offline, string caption, string noticeStart)
    {
        var sync = new FakeDeviceSync { Fails = true, Offline = offline };
        await using var fixture = await MauiFixtureAsync(sync);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var (noticeId, notice) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse("nothing has failed yet");

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);

        Text(fixture, id, "settings-sync-caption").Should().Be(caption);
        fixture.Renderer.RenderedText(noticeId).Should().Contain("Changes waiting to sync").And.Contain(noticeStart);

        // Another learner signs in on the device: neither the failure nor the notice is theirs.
        fixture.Preferences.ActiveId = Other;
        await fixture.Renderer.InvokeAsync(notice, "StateHasChanged");
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse();
        fixture.Preferences.ActiveId = Owner;
        await fixture.Renderer.InvokeAsync(notice, "StateHasChanged");

        sync.Fails = false;
        await fixture.Renderer.ClickElementAsync(noticeId, "id", "sync-notice-sync-now");
        await WaitIdleAsync(fixture);
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse("a confirmed sync ends the notice");
    }

    [Theory]
    [InlineData(true, 3, "Couldn't sync: you're offline. 3 changes are waiting and will sync when you're back online.")]
    [InlineData(true, 1, "Couldn't sync: you're offline. 1 change is waiting and will sync when you're back online.")]
    [InlineData(false, 2, "Couldn't sync: the server isn't answering. 2 changes are waiting and will sync when the server answers.")]
    public async Task AFailedSync_SaysHowManyChangesWait_UnderTheRowAndInTheNotice(bool offline, int waiting, string words)
    {
        var sync = new FakeDeviceSync { Fails = true, Offline = offline, Waiting = waiting };
        await using var fixture = await MauiFixtureAsync(sync);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var (noticeId, _) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);

        Text(fixture, id, "settings-sync-caption").Should().Be(words);
        fixture.Renderer.RenderedText(noticeId).Should().Contain("Changes waiting to sync").And.Contain(words);
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeTrue("Sync now stays on the notice");
    }

    [Theory]
    [InlineData(true, "Couldn't sync: you're offline. Nothing is waiting to sync.")]
    [InlineData(false, "Couldn't sync: the server isn't answering. Nothing is waiting to sync.")]
    public async Task AFailedSync_WithNothingWaiting_IsSaidUnderTheRow_ButIsNoNotice(bool offline, string words)
    {
        var sync = new FakeDeviceSync { Fails = true, Offline = offline, Waiting = 0 };
        await using var fixture = await MauiFixtureAsync(sync);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var (noticeId, _) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);

        Text(fixture, id, "settings-sync-caption").Should().Be(words);
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse("nothing of the learner's is at risk");
    }

    // Failures that go on, and a failed download, are not silent or misnamed.

    [Fact]
    public async Task FailuresThatGoOn_WithNothingWaiting_BecomeANotice_ThatOtherDevicesChangesMayBeMissing()
    {
        var sync = new FakeDeviceSync { Fails = true, Waiting = 0 };
        await using var fixture = await MauiFixtureAsync(sync);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var (noticeId, _) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();

        for (var attempt = 1; attempt < SyncNoticeText.PersistentFailureAttempts; attempt++)
        {
            await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
            await WaitIdleAsync(fixture);
        }
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse("nothing waits, and failures have not gone on long");

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);

        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeTrue();
        fixture.Renderer.RenderedText(noticeId).Should().Contain(
            "Couldn't get the latest changes from the server. Changes from your other devices may not be showing here yet.");
    }

    [Fact]
    public async Task AFailedDownload_AfterTheServerTookTheUpload_IsNotSaidAsTheServerNotAnswering()
    {
        var sync = new FakeDeviceSync { Fails = true, Download = true, Waiting = 0 };
        await using var fixture = await MauiFixtureAsync(sync);
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);

        Text(fixture, id, "settings-sync-caption").Should().Be(
            "Couldn't get the latest changes from the server. Changes from your other devices may not be showing here yet.");
    }

    [Fact]
    public async Task TheNotice_ReadsInKorean_WithTheCountOfChanges()
    {
        var sync = new FakeDeviceSync { Fails = true, Offline = true, Waiting = 3 };
        await using var fixture = await MauiFixtureAsync(sync);
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture("ko");
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();
        var (noticeId, _) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);

        const string words = "동기화하지 못했습니다. 이 기기가 오프라인 상태입니다. 변경 사항 3건이 대기 중이며, 다시 연결되면 동기화됩니다.";
        Text(fixture, id, "settings-sync-caption").Should().Be(words);
        fixture.Renderer.RenderedText(noticeId).Should().Contain("동기화 대기 중인 변경 사항").And.Contain(words);
    }

    [Fact]
    public async Task AFailedSyncNow_GivesWay_WhenALaterBackgroundSyncConfirms()
    {
        var sync = new FakeDeviceSync { Fails = true };
        await using var fixture = await MauiFixtureAsync(sync);
        var status = fixture.Services.GetRequiredService<DeviceSyncStatus>();
        var (id, _) = await fixture.Renderer.RenderAsync<SettingsPage>();

        await fixture.Renderer.ClickElementAsync(id, "id", "settings-sync-now");
        await WaitIdleAsync(fixture);
        Text(fixture, id, "settings-sync-caption").Should().Be("Couldn't sync: the server isn't answering.");

        // The app's own sync, not this row's, confirms a moment later.
        await Task.Delay(10);
        status.Started(Owner);
        status.Finished(Owner, DeviceSyncOutcome.Confirmed);
        await fixture.Renderer.Dispatcher.InvokeAsync(() => { });

        Text(fixture, id, "settings-sync-caption").Should().StartWith("Last synced ");
    }

    [Fact]
    public async Task ClosingTheNotice_HidesItForThisRunOfFailures_AndALaterRunShowsItAgain()
    {
        var sync = new FakeDeviceSync { Fails = true };
        await using var fixture = await MauiFixtureAsync(sync);
        var status = fixture.Services.GetRequiredService<DeviceSyncStatus>();
        var (noticeId, notice) = await fixture.Renderer.RenderAsync<DeviceSyncNotice>();
        status.Started(Owner);
        status.Finished(Owner, DeviceSyncOutcome.Failed);
        await fixture.Renderer.InvokeAsync(notice, "StateHasChanged");

        await fixture.Renderer.ClickElementAsync(noticeId, "id", "sync-notice-dismiss");
        status.Finished(Owner, DeviceSyncOutcome.Failed);
        await fixture.Renderer.InvokeAsync(notice, "StateHasChanged");
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeFalse("the same run of failures");

        status.Finished(Owner, DeviceSyncOutcome.Confirmed);
        status.Finished(Owner, DeviceSyncOutcome.Offline);
        await fixture.Renderer.InvokeAsync(notice, "StateHasChanged");
        Has(fixture, noticeId, "sync-notice-sync-now").Should().BeTrue("a new run of failures");
    }

    // ---- Fixture ------------------------------------------------------------------------------

    private static async Task<ActivityPageFixture> MauiFixtureAsync(FakeDeviceSync sync)
    {
        var fixture = await SettingsPageFixture.CreateAsync(services =>
        {
            services.AddSingleton<DeviceSyncStatus>();
            services.AddSingleton<ISyncService>(sync);
        });
        fixture.Services.GetRequiredService<BlazorLocalizationService>().SetCulture("en");
        await SettingsPageFixture.StudyAsync(fixture, "Korean", "Korean");
        sync.Services = fixture.Services;
        return fixture;
    }

    private static LearnerSetting Setting(string owner, string name, string value) => new()
    {
        Id = SyncIds.LearnerSetting(owner, null, name), UserProfileId = owner, Language = LearnerSettings.AllLanguages,
        Name = name, Value = value, UpdatedAt = DateTime.UtcNow,
    };

    private static async Task WaitIdleAsync(ActivityPageFixture fixture)
    {
        var syncNow = fixture.Services.GetRequiredService<DeviceSyncNow>();
        for (var i = 0; i < 100 && syncNow.IsRunning; i++)
            await Task.Delay(20);
        syncNow.IsRunning.Should().BeFalse();
        // The pages redraw on the dispatcher after the run's events.
        await fixture.Renderer.Dispatcher.InvokeAsync(() => { });
    }

    private static bool Has(ActivityPageFixture fixture, int id, string elementId) =>
        fixture.Renderer.TryGetAttribute(id, "id", elementId, "id", out _);

    private static string? Text(ActivityPageFixture fixture, int id, string elementId) =>
        fixture.Renderer.ElementTexts(id, "div", "id", value => value == elementId).SingleOrDefault();

    /// <summary>
    /// The MAUI sync as the shared pages see it: records its run as <see cref="SyncService"/> does
    /// (tested on its own in the unit tests), and on a confirmed run writes what "came down".
    /// </summary>
    private sealed class FakeDeviceSync : ISyncService, IRemoteSyncCompletion
    {
        public IServiceProvider Services { get; set; } = default!;
        public bool Fails { get; set; }
        public bool Offline { get; set; }
        /// <summary>The upload went through; bringing the server's changes down failed.</summary>
        public bool Download { get; set; }
        /// <summary>The learner's changes still on the device after a failure, as the device sync counts them.</summary>
        public int? Waiting { get; set; }
        public Func<ApplicationDbContext, Task>? OnSync { get; set; }
        public TaskCompletionSource Ran { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SynchronizeForReadinessAsync(CancellationToken cancellationToken)
        {
            var status = Services.GetRequiredService<DeviceSyncStatus>();
            var owner = Services.GetRequiredService<SentenceStudio.Abstractions.IPreferencesService>()
                .Get(SentenceStudio.WebUI.Pages.Auth.ActiveProfileIdKey, string.Empty);
            status.Started(owner);
            await Task.Yield();
            if (Fails)
            {
                status.Finished(owner,
                    Offline ? DeviceSyncOutcome.Offline
                    : Download ? DeviceSyncOutcome.DownloadFailed
                    : DeviceSyncOutcome.Failed, Waiting);
                throw new HttpRequestException("Synthetic failure.");
            }
            if (OnSync is { } write)
            {
                await using var scope = Services.CreateAsyncScope();
                await write(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
            }
            status.Finished(owner, DeviceSyncOutcome.Confirmed);
            Ran.TrySetResult();
        }

        public Task InitializeDatabaseAsync() => Task.CompletedTask;
        public Task TriggerSyncAsync() => SynchronizeForReadinessAsync(CancellationToken.None);
        public bool IsInitialSyncInProgress => false;
        public event Action? InitialSyncCompleted { add { } remove { } }
        public void BeginInitialSync() { }
    }
}
