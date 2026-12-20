// The Release device build compiles no EF registration (see AndroidServiceHost.cs).
#if DEVICE_DATA && !DEBUG
#define DEVICE_ONLY
#endif
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Android;

internal static class AndroidPlanServiceRegistrations
{
    internal static void AddProduction(IServiceCollection services)
    {
#if DEVICE_ONLY
        // The builder's EF query fallback is never constructed: the device layer's queries are given.
        services.AddScoped(sp => new DeterministicPlanBuilder(
            sp.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
            sp.GetRequiredService<IPlanBuildQueries>(),
            sp,
            sp.GetRequiredService<ILogger<DeterministicPlanBuilder>>()));
#else
        services.AddScoped<DeterministicPlanBuilder>();
#endif
        services.AddSingleton<GeneratedPlanValidator>();
        services.AddScoped<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
    }

#if DEVICE_ONLY
    /// <summary>The Release device build's share of <see cref="AddCommon"/>: no EF repository.</summary>
    internal static void AddDeviceCommon(IServiceCollection services) =>
        services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();
#endif

    /// <param name="efStores">False on the device data layer, whose stores and plan service replace EF's.</param>
    internal static void AddCommon(IServiceCollection services, bool efStores = true)
    {
        services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();
        // The device data layer has no IPlanService: DevicePlanServiceFactory makes its plan service.
        if (efStores)
            services.AddScoped<IPlanService, PlanService>();
        services.AddScoped<UserProfileRepository>();
        services.AddScoped<LearningResourceRepository>();
        services.AddScoped<SkillProfileRepository>();
        services.AddScoped<VocabularyProgressRepository>();
        if (efStores)
            SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Scoped);
    }

    /// <summary>
    /// The quiz and voice settings on this device (docs/settings-by-language.md, "Quiz and
    /// voice"). DeviceStudySettings is one for the device: it alone writes the two preference
    /// stores and takes one change at a time, and the sign-in, sync and settings code that
    /// applies the learner's rows holds it for the app's lifetime. The repositories are scoped
    /// in this head, so it has a profile repository of its own on the root provider, which opens
    /// a scope for each call.
    /// </summary>
    /// <param name="deviceData">True on the device data layer, whose profile store is one for the app.</param>
    internal static void AddStudySettings(IServiceCollection services, bool deviceData = false)
    {
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton(provider => new DeviceStudySettings(
#if DEVICE_ONLY
            provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
#else
            deviceData
                ? provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>()
                : ActivatorUtilities.CreateInstance<UserProfileRepository>(provider),
#endif
            provider.GetRequiredService<VocabularyQuizPreferences>(),
            provider.GetRequiredService<SpeechVoicePreferences>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<ILogger<DeviceStudySettings>>()));
    }
}
