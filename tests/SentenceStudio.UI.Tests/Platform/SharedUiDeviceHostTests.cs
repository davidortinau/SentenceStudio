using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.SharedUi;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Theme;
using SentenceStudio.UI.Tests.Activities;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.UI.Tests.Platform;

/// <summary>
/// The MAUI apps' composition on the device data layer (docs/maui-device-layer-plan.md): every
/// service a shared page injects resolves, and nothing it reaches is EF Core. "Reaches" is read from
/// the compiled types: a type whose fields, constructor parameters or method locals (async state
/// machines included) are an EF context, set, factory or options, or another of our types that is.
/// </summary>
public sealed class SharedUiDeviceHostTests : IDisposable
{
    private static readonly Uri Api = new("https://api.invalid/");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ss-shared-ui-device-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ServiceProvider Build() => BuildServices().BuildServiceProvider();

    private ServiceCollection BuildServices()
    {
        Directory.CreateDirectory(_root);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Settings:OpenAIKey"] = "fixture-only",
                ["AI:OpenAI:Endpoint"] = "https://localhost.invalid/openai/v1"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.ClearProviders());
        services.AddSingleton<IConfiguration>(configuration);
        // The platform services a MAUI head registers (SentenceStudioAppBuilder.RegisterServices).
        services.AddSingleton<IPreferencesService>(new MemoryPreferences());
        services.AddSingleton<IFileSystemService>(new TemplateFiles(_root));
        services.AddSingleton<IConnectivityService>(new OnlineConnectivity());
        services.AddSingleton(ThrowingStub<ISecureStorageService>.Create());
        services.AddSingleton(ThrowingStub<IFilePickerService>.Create());
        services.AddSingleton(ThrowingStub<IAudioPlaybackService>.Create());
        services.AddSingleton(ThrowingStub<IAudioPlayerFactory>.Create());
        services.AddSingleton(ThrowingStub<IWebViewErrorSink>.Create());
        services.AddSingleton(ThrowingStub<IJSRuntime>.Create());
        services.AddSingleton<NavigationManager>(new TestNavigationManager());
        services.AddSingleton<ReleaseNotesService>();
        services.AddTieredChatClients(configuration, "fixture-only");
        services.AddSentenceStudioCoreServices();
        services.AddDeviceThemePresentation();
        services.AddAuthServices(configuration, Api);
        services.AddApiClients(Api);
        services.AddBlazorUIServices();
        services.AddSharedUiDeviceData(Path.Combine(_root, "device"), Api);
        return services;
    }

    /// <summary>
    /// What the MAUI move has still to put behind a store (docs/maui-device-layer-plan.md). It only
    /// shrinks: a gap that closes must come off, and a new one fails.
    /// </summary>
    private static readonly HashSet<string> OpenGaps = new(StringComparer.Ordinal)
    {
    };

    private static string GapKey(string failure)
    {
        var end = failure.IndexOf(" itself", StringComparison.Ordinal) is var own and > 0
            && (failure.IndexOf(' ') is var space && space == own)
            ? own + " itself".Length
            : failure.IndexOf(" (", StringComparison.Ordinal);
        return end > 0 ? failure[..end] : failure;
    }

    [Fact]
    public async Task Every_injection_of_every_shared_page_resolves_to_a_service_that_never_reaches_EF()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var failures = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var component in typeof(ToastService).Assembly.GetTypes()
                     .Where(t => typeof(IComponent).IsAssignableFrom(t) && !t.IsAbstract && !t.IsGenericTypeDefinition))
        {
            if (EfReach.Of(component) is { } own)
                failures.Add($"{component.Name} itself reaches EF through {own}");
            foreach (var property in InjectedProperties(component))
            {
                object? service;
                try
                {
                    service = scope.ServiceProvider.GetService(property.PropertyType);
                }
                catch (Exception ex)
                {
                    failures.Add($"{component.Name}.{property.Name} ({property.PropertyType.Name}): {ex.GetType().Name}: {FirstLine(ex.Message)}");
                    continue;
                }
                if (service is null)
                {
                    failures.Add($"{component.Name}.{property.Name} ({property.PropertyType.Name}): not registered");
                    continue;
                }
                if (EfReach.Of(service.GetType()) is { } path)
                    failures.Add($"{component.Name}.{property.Name} ({property.PropertyType.Name}) is {service.GetType().Name}, which reaches EF through {path}");
            }
        }
        var found = failures.Select(GapKey).ToHashSet(StringComparer.Ordinal);
        var unexpected = failures.Where(failure => !OpenGaps.Contains(GapKey(failure))).ToList();
        var closed = OpenGaps.Where(gap => !found.Contains(gap)).ToList();
        Assert.True(unexpected.Count == 0 && closed.Count == 0,
            "New: " + string.Join(Environment.NewLine, unexpected)
            + Environment.NewLine + "Closed (take them off OpenGaps): " + string.Join(", ", closed));
    }

    [Fact]
    public void The_owner_is_the_signed_in_profile_and_sync_is_the_device_sync()
    {
        using var provider = Build();
        var preferences = provider.GetRequiredService<IPreferencesService>();
        var scope = provider.GetRequiredService<IUserScopeProvider>();
        Assert.False(scope.TryGetUserProfileId(out _));
        Assert.Throws<UnauthorizedAccessException>(() => scope.UserProfileId);

        preferences.Set(ActiveProfile.PreferenceKey, "owner-a");
        Assert.Equal("owner-a", scope.UserProfileId);
        Assert.IsType<ActiveProfileDeviceSync>(provider.GetRequiredService<ISyncService>());
    }

    /// <summary>
    /// Every service of ours the composition registers can be built: a dependency only a deeper
    /// call resolves (a plan's copy provider, say) fails here, not on the device.
    /// </summary>
    [Fact]
    public async Task Every_registered_service_of_ours_resolves()
    {
        var services = BuildServices();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var failures = new List<string>();
        foreach (var serviceType in services
                     .Where(d => !d.IsKeyedService && !d.ServiceType.ContainsGenericParameters
                         && d.ServiceType.Assembly.GetName().Name?.StartsWith("SentenceStudio", StringComparison.Ordinal) == true
                         // The native heads' own presenter contracts: their registrations complete them.
                         && !(d.ServiceType.Name.StartsWith("INative", StringComparison.Ordinal)
                             && d.ServiceType.Namespace?.StartsWith("SentenceStudio.Native", StringComparison.Ordinal) == true))
                     .Select(d => d.ServiceType).Distinct())
        {
            try
            {
                scope.ServiceProvider.GetService(serviceType);
            }
            catch (Exception ex)
            {
                failures.Add($"{serviceType.Name}: {FirstLine(ex.Message)}");
            }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>What an empty activity adds in the MAUI apps goes into the signed-in learner's own database, and into nobody else's.</summary>
    [Fact]
    public async Task What_an_empty_activity_adds_is_the_signed_in_learners()
    {
        const string ownerA = "11111111-1111-4111-8111-111111111111", ownerB = "22222222-2222-4222-8222-222222222222";
        await using var provider = Build();
        var databases = provider.GetRequiredService<DeviceDatabases>();
        foreach (var owner in new[] { ownerA, ownerB })
            await (await databases.ForOwnerAsync(owner, default)).WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
                """
                INSERT INTO "UserProfile" ("Id", "Name", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt", "LearningMode")
                VALUES (@owner, 'Learner', 'English', 'Korean', 20, @now, 'LearnerLed')
                """, default, ("@owner", owner), ("@now", DateTime.UtcNow)), default);
        var preferences = provider.GetRequiredService<IPreferencesService>();
        preferences.Set(ActiveProfile.PreferenceKey, ownerA);
        await using var scope = provider.CreateAsyncScope();
        var offers = scope.ServiceProvider.GetRequiredService<ActivityMaterialOffers>();
        var source = scope.ServiceProvider.GetRequiredService<IActivityMaterialSource>();
        var offer = await offers.OpenAsync("cloze");
        offer!.Adding.Levels!.Count(1).Should().Be(881);
        offer.Adding.Written = "바다, sea";

        preferences.Set(ActiveProfile.PreferenceKey, ownerB);
        (await offer.AddAsync(adding => adding.AddWordsAsync())).Should().BeNull("another learner signed in");
        (await source.HasWordsAsync(ownerB, default)).Should().BeFalse();
        await source.Invoking(each => each.HasWordsAsync(ownerA, default)).Should().ThrowAsync<UnauthorizedAccessException>();

        preferences.Set(ActiveProfile.PreferenceKey, ownerA);
        (await source.HasWordsAsync(ownerA, default)).Should().BeFalse();
        var made = await offer.AddAsync(adding => adding.AddWordsAsync());
        made.Should().ContainSingle();
        (await offers.OpenAsync("cloze")).Should().BeNull("there are words now");
        var resources = provider.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceAppStore>();
        (await resources.GetResourceAsync(made![0], ownerA))!.Vocabulary!.Single().TargetLanguageTerm.Should().Be("바다");

        preferences.Set(ActiveProfile.PreferenceKey, ownerB);
        (await resources.GetResourceAsync(made[0], ownerB)).Should().BeNull();
        var theirs = await offers.OpenAsync("cloze");
        (await theirs!.AddAsync(adding => adding.AddLevelsAsync())).Should().ContainSingle();
        (await resources.GetVocabularyWordsInTargetLanguageAsync(ownerB)).Should().HaveCount(881);
    }

    private static IEnumerable<PropertyInfo> InjectedProperties(Type component)
    {
        for (var type = component; type is not null && type != typeof(object); type = type.BaseType)
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (property.GetCustomAttribute<InjectAttribute>() is not null)
                    yield return property;
    }

    private sealed class MemoryPreferences : IPreferencesService
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
        public T Get<T>(string key, T defaultValue) => _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        public void Set<T>(string key, T value) => _values[key] = value;
        public void Remove(string key) => _values.Remove(key);
        public void Clear() => _values.Clear();
    }

    private static string FirstLine(string message) => message.Split('\n')[0].Trim();

    /// <summary>Whether a type reaches EF Core, and the first path that shows it.</summary>
    private static class EfReach
    {
        private static readonly Dictionary<Type, string?> Known = new();
        private static readonly HashSet<Type> Visiting = new();

        public static string? Of(Type type)
        {
            if (Known.TryGetValue(type, out var known))
                return known;
            if (!Visiting.Add(type))
                return null;
            string? path = null;
            foreach (var used in Uses(type))
            {
                if (IsEf(used))
                {
                    path = $"{type.Name} -> {used.Name}";
                    break;
                }
                if (Ours(used) && used.IsClass && Of(used) is { } inner)
                {
                    path = $"{type.Name} -> {inner}";
                    break;
                }
            }
            Visiting.Remove(type);
            Known[type] = path;
            return path;
        }

        private static bool Ours(Type type) =>
            type.Assembly.GetName().Name?.StartsWith("SentenceStudio", StringComparison.Ordinal) == true
            && type.Assembly != typeof(SharedUiDeviceHostTests).Assembly;

        private static bool IsEf(Type type)
        {
            if (typeof(DbContext).IsAssignableFrom(type) || typeof(DbContextOptions).IsAssignableFrom(type))
                return true;
            if (type.IsGenericType)
            {
                var definition = type.GetGenericTypeDefinition();
                if (definition == typeof(DbSet<>) || definition == typeof(IDbContextFactory<>))
                    return true;
            }
            return false;
        }

        private static IEnumerable<Type> Uses(Type type)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var types = new List<Type> { type };
            types.AddRange(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            for (var baseType = type.BaseType; baseType is not null && Ours(baseType); baseType = baseType.BaseType)
                types.Add(baseType);
            foreach (var declaring in types)
            {
                foreach (var field in declaring.GetFields(all))
                    foreach (var t in Flatten(field.FieldType))
                        yield return t;
                foreach (var constructor in declaring.GetConstructors(all))
                    foreach (var parameter in constructor.GetParameters())
                        foreach (var t in Flatten(parameter.ParameterType))
                            yield return t;
                foreach (var method in declaring.GetMethods(all).Cast<MethodBase>().Concat(declaring.GetConstructors(all)))
                {
                    MethodBody? body;
                    try { body = method.GetMethodBody(); }
                    catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException) { body = null; }
                    if (body is null)
                        continue;
                    foreach (var local in body.LocalVariables)
                        foreach (var t in Flatten(local.LocalType))
                            yield return t;
                }
            }
        }

        private static IEnumerable<Type> Flatten(Type type)
        {
            if (type.HasElementType && type.GetElementType() is { } element)
            {
                foreach (var t in Flatten(element))
                    yield return t;
                yield break;
            }
            yield return type;
            // A logger's category names a type; it does not use it.
            if (type.IsGenericType && type.GetGenericTypeDefinition() != typeof(ILogger<>))
                foreach (var argument in type.GetGenericArguments())
                    foreach (var t in Flatten(argument))
                        yield return t;
        }
    }
}
