using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Android head's registrations for a signed-in, non-preview app, with the Android platform
/// services stood in for, resolve on the device data layer. Keep the list in the order of
/// AndroidServiceHost.CreateCore.
/// </summary>
public sealed class AndroidDeviceDataCompositionTests
{
    private static readonly Uri Api = new("http://10.0.2.2:5000/");

    [Fact]
    public void Every_registered_service_resolves()
    {
        var services = DeviceHost(Path.Combine(Path.GetTempPath(), "ss-android-device-" + Guid.NewGuid().ToString("N")));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var failures = new List<string>();
        foreach (var type in services.Select(d => d.ServiceType)
                     .Where(t => !t.IsGenericTypeDefinition).Distinct())
        {
            try
            {
                _ = scope.ServiceProvider.GetService(type);
            }
            catch (Exception ex)
            {
                failures.Add($"{type.FullName}: {ex.GetBaseException().Message}");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void The_head_registers_device_stores_and_the_device_sync()
    {
        var services = DeviceHost(Path.Combine(Path.GetTempPath(), "ss-android-device-stores"));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>();
        Assert.StartsWith("SentenceStudio.Native.Device", profiles.GetType().Namespace);
        Assert.StartsWith("SentenceStudio.Native.Device",
            scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileEditStore>().GetType().Namespace);
        Assert.StartsWith("SentenceStudio.Native.Device",
            scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.Stores.IStreamHistoryStore>().GetType().Namespace);
        // Translate's "Save to words" saves through this store; without it every save fails.
        Assert.Equal("DeviceExampleSentenceStore",
            scope.ServiceProvider.GetRequiredService<SentenceStudio.Data.Stores.IExampleSentenceStore>().GetType().Name);
        Assert.Equal("OwnerBoundNativeSyncTrigger",
            scope.ServiceProvider.GetRequiredService<ISyncService>().GetType().Name);
        Assert.DoesNotContain(services, d => d.ServiceType.Assembly.GetName().Name?.StartsWith(
            "Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// The route after sign-in reads the device database only after the readiness sync filled it
    /// (DeviceSyncStartupTests): sign-in awaits the device sync, and the router reads the device
    /// profile store, so an empty database never routes a returning learner to onboarding.
    /// </summary>
    [Fact]
    public void Sign_in_routes_after_the_device_sync()
    {
        var services = DeviceHost(Path.Combine(Path.GetTempPath(), "ss-android-device-startup"));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.Equal("OwnerBoundNativeSyncReadiness",
            scope.ServiceProvider.GetRequiredService<INativeSyncReadiness>().GetType().Name);
        Assert.Equal("DeviceSyncService",
            scope.ServiceProvider.GetRequiredService<IRemoteSyncCompletion>().GetType().Name);
        Assert.Equal("DevicePostLoginRouter",
            scope.ServiceProvider.GetRequiredService<IPostLoginRouter>().GetType().Name);
    }

    /// <summary>
    /// The shell starts the sync monitor before it restores the session, as iOS does: on the
    /// device data layer nothing else pushes the writes the device queues (phase 4: a quiz answer
    /// waited in the outbox until Settings' Sync now).
    /// </summary>
    [Fact]
    public void The_shell_starts_the_sync_monitor_before_restoring_the_session()
    {
        var root = Path.GetFullPath(typeof(AndroidDeviceDataCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var shell = File.ReadAllText(Path.Combine(root, "AndroidSliceShell.cs"));
        var start = shell.IndexOf("private async Task InitializeNormalAsync(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var monitor = shell.IndexOf("GetRequiredService<NativeSyncMonitor>()", start, StringComparison.Ordinal);
        var restore = shell.IndexOf("_auth.RestoreAsync(", start, StringComparison.Ordinal);
        Assert.True(monitor > start && monitor < restore,
            "InitializeNormalAsync must resolve NativeSyncMonitor before it restores the session.");
    }

    private static ServiceCollection DeviceHost(string dataRoot)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton(Stand<IPreferencesService>());
        services.AddSingleton(Stand<ISecureStorageService>());
        services.AddSingleton(Stand<IConnectivityService>());
        services.AddSingleton<IFileSystemService>(new DataFolder(dataRoot));
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(sp => sp.GetRequiredService<DeviceUserScopeProvider>());
        services.AddHttpClient("AuthClient", client => client.BaseAddress = Api);
        services.AddOwnerBoundNativeAiGateway(Api);
        services.AddOwnerBoundNativeSentenceGateway(Api);
        services.AddOwnerBoundNativeSam(Api);
        services.AddOwnerBoundNativeReadingAudio(Api);
        services.AddOwnerBoundNativeQuizSpeech(Api);
        services.AddOwnerBoundNativeYouTubeApi(Api);
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Local));
        AndroidPlanServiceRegistrations.AddProduction(services);
        AndroidPlanServiceRegistrations.AddCommon(services);
        services.AddTransient(_ => Stand<INativeVoiceAudio>());
        services.AddTransient(_ => Stand<INativeShadowingPlayer>());
        services.AddSingleton<ProgressCacheService>();
        services.AddScoped(_ => Stand<SentenceStudio.Services.PlanGeneration.ILlmPlanGenerationService>());
        services.AddScoped<VocabQuizLaunchValidator>();
        AndroidPlanServiceRegistrations.AddStudySettings(services);
        services.AddScoped<IPostLoginRouter, PostLoginRouter>();
        services.AddScoped<INativeQuizChoices, NativeQuizChoicesAdapter>();
        services.AddScoped<INativeQuizEligibility, NativeQuizEligibilityAdapter>();
        services.AddSingleton<INativeQuizGrader, NativeQuizGraderAdapter>();
        services.AddSingleton(Stand<IAudioPlayerFactory>());
        services.AddSentenceStudioNativeSliceCore();
        services.AddSentenceStudioNativeIdentityAuth();
        services.Replace(ServiceDescriptor.Singleton(Stand<INativeQuizMedia>()));
        services.AddSentenceStudioNativeQuizAdapters();
        services.Replace(ServiceDescriptor.Scoped<INativeQuizSentenceGrader, NativeQuizSentenceGrader>());
        AndroidDeviceDataRegistrations.AddDeviceData(services, Path.Combine(dataRoot, "device"), Api);
        return services;
    }

    private static T Stand<T>() where T : class => DispatchProxy.Create<T, Defaults>();

    /// <summary>The app's data folder, which the device sync keeps scene photos under.</summary>
    private sealed class DataFolder(string root) : IFileSystemService
    {
        public string AppDataDirectory => root;
        public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
    }

    /// <summary>A platform service that is resolved but not called: every member returns its default.</summary>
    public class Defaults : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var type = targetMethod?.ReturnType;
            if (type is null || type == typeof(void))
                return null;
            if (type == typeof(Task))
                return Task.CompletedTask;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = type.GetGenericArguments()[0];
                var value = inner.IsValueType ? Activator.CreateInstance(inner) : null;
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [value]);
            }
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }
}
