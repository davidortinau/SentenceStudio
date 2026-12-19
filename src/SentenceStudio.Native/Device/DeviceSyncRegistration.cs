using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Native.Device.Sync;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Device;

public static class DeviceSyncRegistration
{
    /// <summary>
    /// The device databases (one per owner under <paramref name="root"/>) and the device sync
    /// against <paramref name="endpoint"/>, behind the same owner-bound trigger and readiness
    /// the CoreSync build uses. Call after <c>AddSentenceStudioNativeSlice</c>, in place of
    /// <c>AddSyncServices</c> and <c>AddOwnerBoundNativeSyncReadiness</c>.
    /// </summary>
    public static IServiceCollection AddDeviceSync(
        this IServiceCollection services, string root, Uri endpoint)
    {
        services.TryAddSingleton(sp => new DeviceDatabases(root, sp.GetRequiredService<ILoggerFactory>()));
        services.TryAddSingleton<NativeSyncDownloads>();
        services.TryAddSingleton<NativeServerReachability>();
        services.TryAddSingleton<DeviceSyncService>();
        services.Replace(ServiceDescriptor.Singleton<ISyncService>(sp => new OwnerBoundNativeSyncTrigger(
            sp.GetRequiredService<DeviceSyncService>(),
            sp.GetRequiredService<IAuthService>(),
            sp.GetRequiredService<IPreferencesService>(),
            sp.GetRequiredService<DeviceUserScopeProvider>(),
            sp.GetRequiredService<ILogger<OwnerBoundNativeSyncTrigger>>(),
            sp.GetService<NativeServerReachability>(),
            sp.GetRequiredService<NativeSyncDownloads>(),
            () => sp.GetService<DeviceStudySettings>())));
        services.Replace(ServiceDescriptor.Singleton<IRemoteSyncCompletion>(
            sp => sp.GetRequiredService<DeviceSyncService>()));
        services.Replace(ServiceDescriptor.Singleton<IPostLoginRouter, DevicePostLoginRouter>());
        services.TryAddTransient<NativeServerReachabilityHandler>();
        services.AddHttpClient(DeviceSyncService.HttpClientName, client =>
        {
            client.BaseAddress = endpoint;
            client.Timeout = TimeSpan.FromSeconds(60);
        }).AddHttpMessageHandler<NativeServerReachabilityHandler>();
        services.AddHttpClient("AuthClient")
            .AddHttpMessageHandler<NativeServerReachabilityHandler>();
        services.Replace(ServiceDescriptor.Singleton<INativeSyncReadiness, OwnerBoundNativeSyncReadiness>());
        return services;
    }
}
