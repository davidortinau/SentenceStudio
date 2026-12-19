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
        services.AddScoped<DeterministicPlanBuilder>();
        services.AddSingleton<GeneratedPlanValidator>();
        services.AddScoped<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
    }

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
            deviceData
                ? provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>()
                : ActivatorUtilities.CreateInstance<UserProfileRepository>(provider),
            provider.GetRequiredService<VocabularyQuizPreferences>(),
            provider.GetRequiredService<SpeechVoicePreferences>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<ILogger<DeviceStudySettings>>()));
    }
}
