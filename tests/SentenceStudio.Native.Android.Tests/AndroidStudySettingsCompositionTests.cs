using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// The Android head validates scopes, and its repositories are scoped. DeviceStudySettings is a
/// singleton that sign-in resolves at launch: registered as a plain singleton it asked for the
/// scoped profile repository, and the app stopped at its first screen with "An unexpected error
/// occurred" (found running the app, 2026-12-17). These build the head's own registrations
/// (AndroidPlanServiceRegistrations is the head's file, compiled into this project).
/// </summary>
public sealed class AndroidStudySettingsCompositionTests : IDisposable
{
    private const string Owner = "android-study-settings-owner";
    private readonly string _database = Path.Combine(Path.GetTempPath(), $"android-study-settings-{Guid.NewGuid():N}.sqlite");

    [Fact]
    public async Task TheDevicesStudySettingsResolveUnderScopeValidation_AndApplyTheOwnersRows()
    {
        await using var provider = Services().BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using (var setup = provider.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.UserProfiles.Add(new UserProfile
            {
                Id = Owner, Name = "Learner", Email = "learner@example.invalid",
                NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // One for the device, from the root and from a scope (the shell's presenters are scoped).
        var study = provider.GetRequiredService<DeviceStudySettings>();
        using var scope = provider.CreateScope();
        Assert.Same(study, scope.ServiceProvider.GetRequiredService<DeviceStudySettings>());
        // The scoped repository of a screen is another one: this head keeps its repositories scoped.
        Assert.NotSame(Dependency<UserProfileRepository>(study, "_profiles"),
            scope.ServiceProvider.GetRequiredService<UserProfileRepository>());

        // The real path: a row is stored for the owner and reaches the quiz's preferences.
        Assert.True(await study.SetAsync(Owner, null, LearnerSettings.QuizDirection, "NativeToTarget"));
        Assert.True(await study.ApplyAsync(Owner));
        Assert.Equal("NativeToTarget", provider.GetRequiredService<VocabularyQuizPreferences>().DisplayDirection);
        using var check = provider.CreateScope();
        var rows = await check.ServiceProvider.GetRequiredService<ApplicationDbContext>().LearnerSettings
            .AsNoTracking().Where(row => row.Name == LearnerSettings.QuizDirection).ToListAsync();
        var stored = Assert.Single(rows);
        Assert.Equal(Owner, stored.UserProfileId);
        Assert.Equal("NativeToTarget", stored.Value);
        // No owner, nothing applied.
        Assert.False(await study.ApplyAsync(null));
    }

    [Fact]
    public void APlainSingletonIsRejected_AsItWasAtLaunch()
    {
        var services = Services();
        services.AddSingleton<DeviceStudySettings>();
        var exception = Assert.Throws<AggregateException>(() => services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }));
        Assert.Contains("Cannot consume scoped service 'SentenceStudio.Data.Stores.IUserProfileStore' from singleton "
            + "'SentenceStudio.Services.DeviceStudySettings'", exception.ToString());
    }

    [Fact]
    public void TheHeadRegistersThemThroughThatMethodOnly()
    {
        var root = Path.GetFullPath(typeof(AndroidStudySettingsCompositionTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!);
        var host = File.ReadAllText(Path.Combine(root, "AndroidServiceHost.cs"));
        Assert.Contains("AndroidPlanServiceRegistrations.AddStudySettings(services, deviceData);", host);
        foreach (var service in new[] { "DeviceStudySettings", "VocabularyQuizPreferences", "SpeechVoicePreferences" })
            Assert.DoesNotContain($"services.AddSingleton<{service}>", host);
        // The host validates scopes in every configuration.
        Assert.Contains("new ServiceProviderOptions { ValidateScopes = true }", host);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _database, _database + "-wal", _database + "-shm" })
            File.Delete(file);
    }

    private ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite($"Data Source={_database}"));
        services.AddSingleton<IPreferencesService>(new ScratchPreferences());
        services.AddSingleton<IFileSystemService>(new NoFiles());
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<IUserScopeProvider>(provider => provider.GetRequiredService<DeviceUserScopeProvider>());
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Local));
        AndroidPlanServiceRegistrations.AddProduction(services);
        AndroidPlanServiceRegistrations.AddCommon(services);
        AndroidPlanServiceRegistrations.AddStudySettings(services);
        return services;
    }

    private static T Dependency<T>(object service, string name) =>
        Assert.IsAssignableFrom<T>(service.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service));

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
