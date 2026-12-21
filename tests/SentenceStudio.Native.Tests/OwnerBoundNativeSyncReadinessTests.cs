using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Shared.Models;
using SentenceStudio.Contracts.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Tests;

public sealed class OwnerBoundNativeSyncReadinessTests
{
    private const string Owner = "native-owner-a";
    private const string OtherOwner = "native-owner-b";

    [Fact]
    public async Task ConfirmsOnlyAfterAwaitedSyncAndAuthenticatedExactOwnerResponse()
    {
        using var scenario = new Scenario();
        var releaseSync = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scenario.Sync.Run = cancellationToken => releaseSync.Task.WaitAsync(cancellationToken);

        var pending = scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None);
        Assert.False(pending.IsCompleted);
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);

        releaseSync.SetResult();
        Assert.Equal(NativeSyncOutcome.Confirmed, await pending);
        Assert.Equal(1, scenario.Server.Calls);
        Assert.Equal($"/api/v1/profile/{Owner}", scenario.Server.Path);
        Assert.Equal("Bearer", scenario.Server.AuthorizationScheme);
        Assert.Equal(scenario.Auth.Token, scenario.Server.AuthorizationToken);
    }

    [Fact]
    public async Task PublishedDashboardOwner_GetsTemporaryLeaseForRefreshAndReleasesIt()
    {
        using var scenario = new Scenario();
        scenario.Sync.Run = _ =>
        {
            Assert.True(scenario.Scope.TryGetPublishedReadinessOwner(out var owner));
            Assert.Equal(Owner, owner);
            return Task.CompletedTask;
        };
        scenario.Server.Reply = _ =>
        {
            Assert.True(scenario.Scope.TryGetPublishedReadinessOwner(out var owner));
            Assert.Equal(Owner, owner);
            return Task.FromResult(ProfileResponse(Owner));
        };

        Assert.False(scenario.Scope.TryGetPublishedReadinessOwner(out _));
        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.False(scenario.Scope.TryGetPublishedReadinessOwner(out _));
        Assert.True(scenario.Scope.TryGetUserProfileId(out var publishedOwner));
        Assert.Equal(Owner, publishedOwner);
    }

    [Fact]
    public async Task UnpublishedTransition_ConfirmsOnlyWithinAuthenticatedReadinessLease()
    {
        using var scenario = new Scenario();
        scenario.Scope.SetActiveUser(null);
        Assert.True(scenario.Scope.TryBeginAuthentication(null, out var transition));

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(0, scenario.Sync.Calls);

        using (scenario.Scope.TryBeginReadiness(Owner, transition)!)
        {
            Assert.True(scenario.Scope.TryGetLeasedReadinessOwner(out var owner));
            Assert.Equal(Owner, owner);
            Assert.False(scenario.Scope.TryGetPublishedReadinessOwner(out _));
            Assert.Equal(NativeSyncOutcome.Confirmed,
                await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        }

        Assert.Null(scenario.Scope.CaptureStamp().PublishedOwner);
        Assert.False(scenario.Scope.TryGetUserProfileId(out _));
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(1, scenario.Server.Calls);
    }

    [Fact]
    public async Task OfflineDoesNotStartSyncOrProbe()
    {
        using var scenario = new Scenario();
        scenario.Connectivity.Available = false;

        Assert.Equal(NativeSyncOutcome.Offline,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(0, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Fact]
    public async Task EmptyOwnerFailsClosedWithoutStartingSync()
    {
        using var scenario = new Scenario();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scenario.Readiness.SynchronizeAsync("", CancellationToken.None));
        Assert.Equal(0, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OtherOwner)]
    public async Task MissingOrForeignDeviceScopeCannotStartSync(string? activeOwner)
    {
        using var scenario = new Scenario();
        var originalToken = scenario.Auth.Token;
        scenario.Scope.SetActiveUser(activeOwner);

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(0, scenario.Auth.TokenRequests);
        Assert.Equal(0, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
        Assert.Equal(Owner,
            scenario.Preferences.Get(ActiveProfile.PreferenceKey, string.Empty));
        Assert.Equal(originalToken, scenario.Auth.Token);
    }

    [Fact]
    public async Task ForeignLocalOwnerOrJwtClaimCannotStartSync()
    {
        using var scenario = new Scenario();
        scenario.Preferences.Set(ActiveProfile.PreferenceKey, OtherOwner);
        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));

        scenario.Preferences.Set(ActiveProfile.PreferenceKey, Owner);
        scenario.Auth.Token = TokenFor(OtherOwner);
        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(0, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Fact]
    public async Task MissingExpiredOrUnauthenticatedJwtCannotStartSync()
    {
        using var scenario = new Scenario();
        scenario.Auth.Token = TokenFor(null);
        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));

        scenario.Auth.Token = TokenFor(Owner, DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));

        scenario.Auth.Token = TokenFor(Owner);
        scenario.Auth.SignedIn = false;
        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(0, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task Non200ProfileResponseNeverConfirms(HttpStatusCode status)
    {
        using var scenario = new Scenario();
        scenario.Server.Reply = _ => Task.FromResult(new HttpResponseMessage(status));

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(1, scenario.Server.Calls);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"id\":\"native-owner-b\"}")]
    [InlineData("{\"id\":\"\"}")]
    [InlineData("{\"id\":null}")]
    [InlineData("{\"Id\":\"native-owner-a\"}")]
    [InlineData("{broken-json")]
    public async Task UnmatchedOrMissingProfileIdNeverConfirms(string body)
    {
        using var scenario = new Scenario();
        scenario.Server.Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(1, scenario.Server.Calls);
    }

    [Fact]
    public async Task FailedSyncCannotBeMistakenForTheLegacySwallowedSuccess()
    {
        using var scenario = new Scenario();
        scenario.Sync.Run = _ => throw new InvalidOperationException(
            "Synthetic sync failure, not a completion receipt.");

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Fact]
    public async Task ADownloadThatFailsAfterTheUpload_IsAFailedDownload_OrOfflineWhenTheConnectionDropped()
    {
        using var scenario = new Scenario();
        var failure = new HttpRequestException("Synthetic pull failure.");
        SentenceStudio.DeviceData.Sync.DeviceSyncFailure.MarkDownload(failure, CancellationToken.None);
        scenario.Sync.Run = _ => throw failure;

        Assert.Equal(NativeSyncOutcome.DownloadFailed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));

        // The connection went while the pull ran: offline, as the MAUI path says it.
        scenario.Sync.Run = _ =>
        {
            scenario.Connectivity.Available = false;
            throw failure;
        };
        Assert.Equal(NativeSyncOutcome.Offline,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
    }

    [Fact]
    public async Task NetworkFailureAfterSyncDoesNotConfirm()
    {
        using var scenario = new Scenario();
        scenario.Server.Reply = _ => throw new HttpRequestException("Synthetic network failure.");

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
    }

    [Fact]
    public async Task OwnerSwitchDuringSyncPreventsTheRemoteProbe()
    {
        using var scenario = new Scenario();
        scenario.Sync.Run = _ =>
        {
            scenario.Auth.Token = TokenFor(OtherOwner);
            return Task.CompletedTask;
        };

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OtherOwner)]
    public async Task DeviceScopeSwitchDuringAwaitedSyncPreventsProbe(string? activeOwner)
    {
        using var scenario = new Scenario();
        var originalToken = scenario.Auth.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scenario.Sync.Run = async cancellationToken =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
        };

        var pending = scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scenario.Scope.SetActiveUser(activeOwner);
        release.SetResult();

        Assert.Equal(NativeSyncOutcome.Unconfirmed, await pending);
        Assert.Equal(1, scenario.Auth.TokenRequests);
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
        Assert.Equal(Owner,
            scenario.Preferences.Get(ActiveProfile.PreferenceKey, string.Empty));
        Assert.Equal(originalToken, scenario.Auth.Token);
    }

    [Fact]
    public async Task SameOwnerJwtRefreshDuringSyncStillUsesTheAuthenticatedNewToken()
    {
        using var scenario = new Scenario();
        scenario.Sync.Run = _ =>
        {
            scenario.Auth.Token = TokenFor(Owner);
            scenario.Server.ExpectedToken = scenario.Auth.Token;
            return Task.CompletedTask;
        };

        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(scenario.Auth.Token, scenario.Server.AuthorizationToken);
    }

    [Fact]
    public async Task OwnerSwitchDuringRemoteProbePreventsConfirmation()
    {
        using var scenario = new Scenario();
        scenario.Server.Reply = _ =>
        {
            scenario.Preferences.Set(ActiveProfile.PreferenceKey, OtherOwner);
            return Task.FromResult(ProfileResponse(Owner));
        };

        Assert.Equal(NativeSyncOutcome.Unconfirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OtherOwner)]
    public async Task DeviceScopeSwitchDuringAwaitedProbeCannotConfirm(string? activeOwner)
    {
        using var scenario = new Scenario();
        var originalToken = scenario.Auth.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scenario.Server.Reply = async cancellationToken =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return ProfileResponse(Owner);
        };

        var pending = scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scenario.Scope.SetActiveUser(activeOwner);
        release.SetResult();

        Assert.Equal(NativeSyncOutcome.Unconfirmed, await pending);
        Assert.Equal(2, scenario.Auth.TokenRequests);
        Assert.Equal(1, scenario.Sync.Calls);
        Assert.Equal(1, scenario.Server.Calls);
        Assert.Equal(Owner,
            scenario.Preferences.Get(ActiveProfile.PreferenceKey, string.Empty));
        Assert.Equal(originalToken, scenario.Auth.Token);
    }

    [Fact]
    public async Task CancellationBeforeSyncIsPropagated()
    {
        using var scenario = new Scenario();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scenario.Readiness.SynchronizeAsync(Owner, cancellation.Token));
        Assert.Equal(0, scenario.Sync.Calls);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Fact]
    public async Task CancellationInsideSyncIsPropagatedWithoutProbing()
    {
        using var scenario = new Scenario();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scenario.Sync.Run = async cancellationToken =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        };
        using var cancellation = new CancellationTokenSource();

        var pending = scenario.Readiness.SynchronizeAsync(Owner, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, scenario.Server.Calls);
    }

    [Fact]
    public async Task CancellationInsideProbeIsPropagatedWithoutConfirmation()
    {
        using var scenario = new Scenario();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scenario.Server.Reply = async cancellationToken =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return ProfileResponse(Owner);
        };
        using var cancellation = new CancellationTokenSource();

        var pending = scenario.Readiness.SynchronizeAsync(Owner, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    private static HttpResponseMessage ProfileResponse(string owner) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $"{{\"id\":\"{owner}\"}}", Encoding.UTF8, "application/json")
        };

    private static string TokenFor(string? owner, DateTime? expiry = null)
    {
        Claim[] claims = owner is null
            ? []
            : [new Claim(AuthClaimTypes.UserProfileId, owner)];
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: claims, expires: expiry ?? DateTime.UtcNow.AddHours(1)));
    }

    // docs/settings-by-language.md, "Quiz and voice": the rows a sync brought down may be the
    // learner's quiz settings, so the device's preferences follow a confirmed sync.
    [Fact]
    public async Task ConfirmedSync_CopiesTheOwnersDownloadedSettingsOntoTheDevice()
    {
        using var device = await StudyDevice.CreateAsync();
        using var scenario = new Scenario(device.Register);
        var quiz = scenario.Services.GetRequiredService<VocabularyQuizPreferences>();
        var downloads = scenario.Services.GetRequiredService<NativeSyncDownloads>();

        // The first confirmed sync of an owner applies what the device holds for them.
        await device.DownloadAsync(Owner, LearnerSettings.QuizDirection, "Mixed");
        await device.DownloadAsync(OtherOwner, LearnerSettings.QuizDirection, "NativeToTarget");
        Assert.Equal("TargetToNative", quiz.DisplayDirection);
        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal("Mixed", quiz.DisplayDirection);

        // A sync that brought no rows down changes nothing and reads nothing again.
        await device.DownloadAsync(Owner, LearnerSettings.QuizAdvanceMs, "6000");
        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(2000, quiz.AutoAdvanceDuration);

        // One that did brings the device in step.
        downloads.Applied();
        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal(6000, quiz.AutoAdvanceDuration);
        Assert.Equal("Mixed", quiz.DisplayDirection);
    }

    [Fact]
    public async Task ASyncTheServerDoesNotConfirm_StillAppliesTheRowsItBroughtDown()
    {
        using var device = await StudyDevice.CreateAsync();
        using var scenario = new Scenario(device.Register);
        var quiz = scenario.Services.GetRequiredService<VocabularyQuizPreferences>();
        await device.DownloadAsync(Owner, LearnerSettings.QuizDirection, "Mixed");

        scenario.Server.Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        Assert.NotEqual(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));

        // The rows are on this device whatever the server check said.
        Assert.Equal("Mixed", quiz.DisplayDirection);
    }

    [Fact]
    public async Task AFailedApply_DoesNotFailTheSync_AndTheNextSyncApplies()
    {
        using var device = await StudyDevice.CreateAsync();
        using var scenario = new Scenario(device.Register);
        var quiz = scenario.Services.GetRequiredService<VocabularyQuizPreferences>();
        await device.DownloadAsync(Owner, LearnerSettings.QuizDirection, "Mixed");

        // The settings cannot be read: the sync is still confirmed, and the next one applies.
        scenario.Server.Reply = _ => Task.FromResult(ProfileResponse(Owner));
        await device.TakeSettingsAwayAsync();
        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal("TargetToNative", quiz.DisplayDirection);
        await device.PutSettingsBackAsync();
        Assert.Equal(NativeSyncOutcome.Confirmed,
            await scenario.Readiness.SynchronizeAsync(Owner, CancellationToken.None));
        Assert.Equal("Mixed", quiz.DisplayDirection);
    }

    /// <summary>A device database with both owners' profiles, and the study settings over it.</summary>
    private sealed class StudyDevice : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");

        internal static async Task<StudyDevice> CreateAsync()
        {
            var device = new StudyDevice();
            device._connection.Open();
            await using var db = device.Context();
            await db.Database.EnsureCreatedAsync();
            foreach (var owner in new[] { Owner, OtherOwner })
                db.UserProfiles.Add(new UserProfile
                {
                    Id = owner, Name = owner, Email = owner + "@example.invalid", NativeLanguage = "English",
                    TargetLanguage = "Korean", CreatedAt = DateTime.UtcNow,
                });
            await db.SaveChangesAsync();
            return device;
        }

        internal void Register(IServiceCollection services)
        {
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            services.AddSingleton<UserProfileRepository>();
            services.AddSingleton<SpeechVoicePreferences>();
            services.AddSingleton<VocabularyQuizPreferences>();
            services.AddSingleton<DeviceStudySettings>();
            services.TryAddSingleton<SentenceStudio.Data.Stores.IUserProfileStore>(sp => sp.GetRequiredService<SentenceStudio.Data.UserProfileRepository>());
            services.TryAddSingleton<SentenceStudio.Data.Stores.IUserProfileWriteStore>(sp => sp.GetRequiredService<SentenceStudio.Data.UserProfileRepository>());
            services.TryAddSingleton<SentenceStudio.Data.Stores.ISkillProfileEditStore>(sp => sp.GetRequiredService<SentenceStudio.Data.SkillProfileRepository>());
        }

        /// <summary>A row as a sync download leaves it: in the table, with no apply.</summary>
        internal async Task DownloadAsync(string owner, string name, string value)
        {
            await using var db = Context();
            Assert.True(await LearnerSettingStore.SetAsync(db, owner, LearnerSettings.AllLanguages, name, value,
                DateTime.UtcNow, NullLogger.Instance));
        }

        /// <summary>The settings table cannot be read until it is put back.</summary>
        internal async Task TakeSettingsAwayAsync()
        {
            await using var db = Context();
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "LearnerSetting" RENAME TO "LearnerSettingAway";""");
        }

        internal async Task PutSettingsBackAsync()
        {
            await using var db = Context();
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "LearnerSettingAway" RENAME TO "LearnerSetting";""");
        }

        private ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).Options);

        public void Dispose() => _connection.Dispose();
    }

    private sealed class Scenario : IDisposable
    {
        private readonly HttpClient _client;
        private readonly ServiceProvider _services;

        /// <param name="configure">More services of the host, such as its database and study settings.</param>
        public Scenario(Action<IServiceCollection>? configure = null)
        {
            Auth.Token = TokenFor(Owner);
            Preferences.Set(ActiveProfile.PreferenceKey, Owner);
            Scope.SetActiveUser(Owner);
            Server.ExpectedToken = Auth.Token;
            _client = new HttpClient(Server)
            {
                BaseAddress = new Uri("https://api.example.invalid/")
            };
            var services = new ServiceCollection();
            services.AddSingleton<IAuthService>(Auth);
            services.AddSingleton<IPreferencesService>(Preferences);
            services.AddSingleton<DeviceUserScopeProvider>(Scope);
            services.AddSingleton<IUserScopeProvider>(provider =>
                provider.GetRequiredService<DeviceUserScopeProvider>());
            services.AddSingleton<IConnectivityService>(Connectivity);
            services.AddSingleton<IRemoteSyncCompletion>(Sync);
            services.AddSingleton<IHttpClientFactory>(new SingleClientFactory(_client));
            services.AddSingleton<ILogger<OwnerBoundNativeSyncReadiness>>(
                NullLogger<OwnerBoundNativeSyncReadiness>.Instance);
            configure?.Invoke(services);
            // As the heads register it (DeviceSyncRegistration.AddDeviceSync).
            services.TryAddSingleton<NativeSyncDownloads>();
            services.TryAddSingleton<NativeServerReachability>();
            services.Replace(ServiceDescriptor.Singleton<INativeSyncReadiness, OwnerBoundNativeSyncReadiness>());
            _services = services.BuildServiceProvider(validateScopes: true);
            Assert.Same(Scope, _services.GetRequiredService<IUserScopeProvider>());
            Readiness = _services.GetRequiredService<INativeSyncReadiness>();
        }

        public MutableAuth Auth { get; } = new();
        public MutablePreferences Preferences { get; } = new();
        public DeviceUserScopeProvider Scope { get; } = new();
        public MutableConnectivity Connectivity { get; } = new();
        public FakeRemoteSyncCompletion Sync { get; } = new();
        public ProfileHandler Server { get; } = new();
        public INativeSyncReadiness Readiness { get; }
        public IServiceProvider Services => _services;

        public void Dispose()
        {
            _services.Dispose();
            _client.Dispose();
        }
    }

    private sealed class FakeRemoteSyncCompletion : IRemoteSyncCompletion
    {
        public Func<CancellationToken, Task> Run { get; set; } = _ => Task.CompletedTask;
        public int Calls { get; private set; }

        public async Task SynchronizeForReadinessAsync(CancellationToken cancellationToken)
        {
            Calls++;
            await Run(cancellationToken);
        }
    }

    private sealed class ProfileHandler : HttpMessageHandler
    {
        public string? ExpectedToken { get; set; }
        public Func<CancellationToken, Task<HttpResponseMessage>> Reply { get; set; } =
            _ => Task.FromResult(ProfileResponse(Owner));
        public int Calls { get; private set; }
        public string? Path { get; private set; }
        public string? AuthorizationScheme { get; private set; }
        public string? AuthorizationToken { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Path = request.RequestUri?.AbsolutePath;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationToken = request.Headers.Authorization?.Parameter;
            if (AuthorizationScheme != "Bearer" || AuthorizationToken != ExpectedToken)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

            return Reply(cancellationToken);
        }
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("AuthClient", name);
            return client;
        }
    }

    private sealed class MutableAuth : IAuthService
    {
        public string? Token { get; set; }
        public bool SignedIn { get; set; } = true;
        public bool IsSignedIn => SignedIn;
        public string? UserName => null;
        public int TokenRequests { get; private set; }
        public Task<string?> GetAccessTokenAsync(string[] scopes)
        {
            TokenRequests++;
            return Task.FromResult(Token);
        }
        public Task<bool> HasStoredSessionAsync() => Task.FromResult(SignedIn);
        public Task<AuthResult?> SignInAsync() => throw new NotSupportedException();
        public Task<AuthResult?> SignInAsync(string email, string password) =>
            throw new NotSupportedException();
        public Task<AuthResult?> RegisterAsync(string email, string password, string displayName) =>
            throw new NotSupportedException();
        public Task SignOutAsync() => throw new NotSupportedException();
        public Task<bool> DeleteAccountAsync() => throw new NotSupportedException();
        public Task<bool> ChangePasswordAsync(string currentPassword, string newPassword) =>
            throw new NotSupportedException();
    }

    private sealed class MutablePreferences : IPreferencesService
    {
        private readonly Dictionary<string, object> _values = new();

        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        public void Set<T>(string key, T value) => _values[key] = value!;
        public void Remove(string key) => _values.Remove(key);
        public void Clear() => _values.Clear();
    }

    private sealed class MutableConnectivity : IConnectivityService
    {
        public bool Available { get; set; } = true;
        public bool IsInternetAvailable => Available;
    }

}
