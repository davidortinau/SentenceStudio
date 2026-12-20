using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Android;

internal static class AndroidPlanServiceRegistrations
{
    internal static void AddProduction(IServiceCollection services)
    {
        services.AddScoped(sp => new DeterministicPlanBuilder(
            sp.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileStore>(),
            sp.GetRequiredService<SentenceStudio.Data.Stores.IVocabularyProgressStore>(),
            sp.GetRequiredService<IPlanBuildQueries>(),
            sp,
            sp.GetRequiredService<ILogger<DeterministicPlanBuilder>>()));
        services.AddSingleton<GeneratedPlanValidator>();
        services.AddScoped<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
    }

    /// <summary>The device data layer's stores and plan service factory come from AddDeviceData.</summary>
    internal static void AddCommon(IServiceCollection services) =>
        services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();

    /// <summary>
    /// The quiz and voice settings on this device (docs/settings-by-language.md, "Quiz and
    /// voice"). DeviceStudySettings is one for the device: it alone writes the two preference
    /// stores and takes one change at a time, and the sign-in, sync and settings code that
    /// applies the learner's rows holds it for the app's lifetime. Its profile store is the
    /// device data layer's, one for the app.
    /// </summary>
    internal static void AddStudySettings(IServiceCollection services)
    {
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton(provider => new DeviceStudySettings(
            provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileStore>(),
            provider.GetRequiredService<VocabularyQuizPreferences>(),
            provider.GetRequiredService<SpeechVoicePreferences>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<ILogger<DeviceStudySettings>>()));
    }
}
