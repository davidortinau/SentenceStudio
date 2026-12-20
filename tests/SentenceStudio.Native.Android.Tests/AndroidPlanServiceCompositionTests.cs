using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The head's plan graph on the device data layer: a scope gets its own generator and builder,
/// and the builder reads the device stores.
/// </summary>
public sealed class AndroidPlanServiceCompositionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"android-plan-graph-{Guid.NewGuid():N}");

    [Fact]
    public void ProductionPlanGraphResolvesInDistinctValidatedScopes()
    {
        using var provider = CreateProductionServices().BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var firstGenerator = firstScope.ServiceProvider.GetRequiredService<IDeterministicPlanGenerator>();
        var secondGenerator = secondScope.ServiceProvider.GetRequiredService<IDeterministicPlanGenerator>();
        var firstBuilder = firstScope.ServiceProvider.GetRequiredService<DeterministicPlanBuilder>();
        var secondBuilder = secondScope.ServiceProvider.GetRequiredService<DeterministicPlanBuilder>();

        Assert.Same(firstGenerator, firstScope.ServiceProvider.GetRequiredService<IDeterministicPlanGenerator>());
        Assert.Same(firstBuilder, Dependency<DeterministicPlanBuilder>(firstGenerator, "_builder"));
        Assert.Same(secondBuilder, Dependency<DeterministicPlanBuilder>(secondGenerator, "_builder"));
        Assert.NotSame(firstGenerator, secondGenerator);
        Assert.NotSame(firstBuilder, secondBuilder);
        var profiles = Dependency<SentenceStudio.Data.Stores.IUserProfileStore>(firstBuilder, "_userProfileRepo");
        Assert.StartsWith("SentenceStudio.Native.Device", profiles.GetType().Namespace);
        Assert.Same(profiles, provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ServiceCollection CreateProductionServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IPreferencesService>(new UnusedPreferences());
        services.AddSingleton<IFileSystemService>(new UnusedFiles());
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(provider =>
            provider.GetRequiredService<DeviceUserScopeProvider>());
        services.AddTransient<IPlanDateContext>(_ =>
            new PlanDateContext(TimeZoneInfo.Local));
        AndroidPlanServiceRegistrations.AddProduction(services);
        AndroidPlanServiceRegistrations.AddCommon(services);
        AndroidDeviceDataRegistrations.AddDeviceData(services, _root, apiUri: null);
        return services;
    }

    private static T Dependency<T>(object service, string name)
    {
        var field = service.GetType().GetField(
            name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                $"Missing {service.GetType().Name}.{name} dependency.");
        return Assert.IsAssignableFrom<T>(field.GetValue(service));
    }

    private sealed class UnusedPreferences : IPreferencesService
    {
        public T Get<T>(string key, T defaultValue) => defaultValue;
        public void Set<T>(string key, T value) => throw new NotSupportedException();
        public void Remove(string key) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
    }

    private sealed class UnusedFiles : IFileSystemService
    {
        public string AppDataDirectory => throw new NotSupportedException();
        public Task<Stream> OpenAppPackageFileAsync(string filename) =>
            throw new NotSupportedException();
    }
}
