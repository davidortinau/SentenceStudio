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
    /// against <paramref name="endpoint"/>, behind the owner-bound trigger and readiness. Call
    /// after <c>AddSentenceStudioNativeSliceCore</c>, which registers the offline defaults this
    /// replaces.
    /// </summary>
    public static IServiceCollection AddDeviceSync(
        this IServiceCollection services, string root, Uri endpoint)
    {
        services.TryAddSingleton(sp => CreateDatabases(sp, root));
        services.TryAddSingleton(CreateScenePhotos);
        services.TryAddSingleton<SentenceStudio.DeviceData.Media.IDeviceScenePhotoLoader>(
            sp => sp.GetRequiredService<DeviceSyncService>());
        services.TryAddSingleton<NativeSyncDownloads>();
        services.TryAddSingleton<NativeServerReachability>();
        services.TryAddSingleton<NativeConnections>();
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
        }).ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<NativeConnections>().CreateHandler())
            .AddHttpMessageHandler<NativeServerReachabilityHandler>();
        services.AddHttpClient("AuthClient")
            .ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<NativeConnections>().CreateHandler())
            .AddHttpMessageHandler<NativeServerReachabilityHandler>();
        services.Replace(ServiceDescriptor.Singleton<INativeSyncReadiness, OwnerBoundNativeSyncReadiness>());
        return services;
    }

    /// <summary>
    /// Scene photos in the app's data folder, where the native heads have always kept the photos
    /// taken on the device (<see cref="SentenceStudio.DeviceData.Media.DeviceScenePhotos.FolderName"/>).
    /// </summary>
    public static SentenceStudio.DeviceData.Media.DeviceScenePhotos CreateScenePhotos(IServiceProvider services) =>
        new(Path.Combine(services.GetRequiredService<IFileSystemService>().AppDataDirectory,
                SentenceStudio.DeviceData.Media.DeviceScenePhotos.FolderName),
            services.GetRequiredService<ILogger<SentenceStudio.DeviceData.Media.DeviceScenePhotos>>());

    /// <summary>
    /// The device databases under <paramref name="root"/>, wired so a write that queues a change for
    /// the server marks the owner's writes pending; <see cref="NativeSyncMonitor"/> then syncs a few
    /// seconds later, as the EF repositories' own sync trigger did.
    /// </summary>
    public static DeviceDatabases CreateDatabases(IServiceProvider services, string root)
    {
        var databases = new DeviceDatabases(root, services.GetRequiredService<ILoggerFactory>());
        if (services.GetService<NativePendingWrites>() is { } pending)
            databases.OutboxQueued += pending.MarkPending;
        return databases;
    }
}
