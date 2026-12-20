using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Android head validates scopes. DeviceStudySettings is a singleton that sign-in resolves at
/// launch; it reads the device data layer's profile store, one for the app. These build the head's
/// own registrations (AndroidPlanServiceRegistrations and AndroidDeviceDataRegistrations are the
/// head's files, compiled into this project).
/// </summary>
public sealed class AndroidStudySettingsCompositionTests : IDisposable
{
    private const string Owner = "3c9e7a10-2b4d-4f8e-9a61-5d7c0b2e4f18";
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"android-study-settings-{Guid.NewGuid():N}");

    [Fact]
    public async Task TheDevicesStudySettingsResolveUnderScopeValidation_AndApplyTheOwnersRows()
    {
        await using var provider = Services().BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        var database = await provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(Owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "UserProfile" ("Id", "Name", "Email", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt")
            VALUES (@owner, 'Learner', 'learner@example.invalid', 'English', 'Korean', 20, @now)
            """, default, ("@owner", Owner), ("@now", DateTime.UtcNow)), default);

        // One for the device, from the root and from a scope (the shell's presenters are scoped).
        var study = provider.GetRequiredService<DeviceStudySettings>();
        using var scope = provider.CreateScope();
        Assert.Same(study, scope.ServiceProvider.GetRequiredService<DeviceStudySettings>());

        // The real path: a row is stored for the owner and reaches the quiz's preferences.
        Assert.True(await study.SetAsync(Owner, null, LearnerSettings.QuizDirection, "NativeToTarget"));
        Assert.True(await study.ApplyAsync(Owner));
        Assert.Equal("NativeToTarget", provider.GetRequiredService<VocabularyQuizPreferences>().DisplayDirection);
        await using var connection = await database.OpenAsync(default);
        var rows = await connection.QueryAsync(
            "SELECT \"UserProfileId\", \"Value\" FROM \"LearnerSetting\" WHERE \"Name\" = @name",
            reader => (Owner: reader.GetString(0), Value: reader.GetString(1)), default,
            ("@name", LearnerSettings.QuizDirection));
        var stored = Assert.Single(rows);
        Assert.Equal(Owner, stored.Owner);
        Assert.Equal("NativeToTarget", stored.Value);
        // No owner, nothing applied.
        Assert.False(await study.ApplyAsync(null));
    }

    [Fact]
    public void TheHeadRegistersThemThroughThatMethodOnly()
    {
        var root = Path.GetFullPath(typeof(AndroidStudySettingsCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var host = File.ReadAllText(Path.Combine(root, "AndroidServiceHost.cs"));
        Assert.Contains("AndroidPlanServiceRegistrations.AddStudySettings(services);", host);
        foreach (var service in new[] { "DeviceStudySettings", "VocabularyQuizPreferences", "SpeechVoicePreferences" })
            Assert.DoesNotContain($"services.AddSingleton<{service}>", host);
        // The host validates scopes in every configuration.
        Assert.Contains("new ServiceProviderOptions { ValidateScopes = true }", host);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IPreferencesService>(new ScratchPreferences());
        services.AddSingleton<IFileSystemService>(new NoFiles());
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(provider => provider.GetRequiredService<DeviceUserScopeProvider>());
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Local));
        AndroidPlanServiceRegistrations.AddProduction(services);
        AndroidPlanServiceRegistrations.AddCommon(services);
        AndroidPlanServiceRegistrations.AddStudySettings(services);
        AndroidDeviceDataRegistrations.AddDeviceData(services, _root, apiUri: null);
        return services;
    }

    private sealed class NoFiles : IFileSystemService
    {
        public string AppDataDirectory => throw new NotSupportedException();
        public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
    }

    private sealed class ScratchPreferences : IPreferencesService
    {
        private readonly ConcurrentDictionary<string, object> _values = new();
        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        public void Set<T>(string key, T value) => _values[key] = value!;
        public void Remove(string key) => _values.TryRemove(key, out _);
        public void Clear() => _values.Clear();
    }
}
