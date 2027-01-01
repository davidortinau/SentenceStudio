using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SentenceStudio.Data.Stores;

public static class EfStoreRegistration
{
    /// <summary>
    /// The store interfaces answered by the EF repositories the host already registers, at the
    /// repositories' own lifetime. TryAdd: a device data layer registered first keeps its stores.
    /// </summary>
    public static IServiceCollection AddEfStores(this IServiceCollection services, ServiceLifetime lifetime)
    {
        services.TryAdd(ServiceDescriptor.Describe(typeof(IUserProfileStore),
            sp => sp.GetRequiredService<UserProfileRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ILearningResourceStore),
            sp => sp.GetRequiredService<LearningResourceRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ISkillProfileStore),
            sp => sp.GetRequiredService<SkillProfileRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IUserProfileWriteStore),
            sp => sp.GetRequiredService<UserProfileRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IUserProfileAppStore),
            sp => sp.GetRequiredService<UserProfileRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ISkillProfileEditStore),
            sp => sp.GetRequiredService<SkillProfileRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IVocabularyProgressStore),
            sp => sp.GetRequiredService<VocabularyProgressRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IMountainWordStore), typeof(MountainWordRepository), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ITodaysMountainStore), typeof(MountainWordRepository), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IMountainHistoryStore), typeof(MountainWordRepository), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(SentenceStudio.Services.Starting.IStartStore), typeof(StartRepository), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IStreamHistoryStore),
            sp => sp.GetRequiredService<StreamHistoryRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ILearningResourceAppStore),
            sp => sp.GetRequiredService<LearningResourceRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IDiaryEntryStore),
            sp => sp.GetRequiredService<DiaryEntryRepository>(), lifetime));
        // The minimal pair repositories are scoped wherever a host registers them.
        services.TryAdd(ServiceDescriptor.Describe(typeof(IMinimalPairStore),
            sp => sp.GetRequiredService<SentenceStudio.Repositories.MinimalPairRepository>(), ServiceLifetime.Scoped));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IMinimalPairSessionStore),
            sp => sp.GetRequiredService<SentenceStudio.Repositories.MinimalPairSessionRepository>(), ServiceLifetime.Scoped));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IVocabularyLookupStore),
            sp => sp.GetRequiredService<VocabularyLookupRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IUserActivityStore),
            sp => sp.GetRequiredService<UserActivityRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IStreamHistoryPageStore),
            sp => sp.GetRequiredService<StreamHistoryRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ISceneImageStore),
            sp => sp.GetRequiredService<SentenceStudio.Services.SceneImageService>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IConversationStore),
            sp => sp.GetRequiredService<ConversationRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IResourceStudySummaryStore),
            sp => sp.GetRequiredService<SentenceStudio.Services.Progress.ResourceStudySummaryService>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IScenarioStore),
            sp => sp.GetRequiredService<ScenarioRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IWordAssociationScoreStore),
            typeof(EfWordAssociationScoreStore), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IVocabularyLearningContextStore),
            sp => sp.GetRequiredService<VocabularyLearningContextRepository>(), lifetime));
        // The sentence repository holds a context: scoped wherever a host registers it.
        services.TryAdd(ServiceDescriptor.Describe(typeof(IExampleSentenceStore),
            sp => sp.GetRequiredService<ExampleSentenceRepository>(), ServiceLifetime.Scoped));
        services.TryAdd(ServiceDescriptor.Describe(typeof(INumberDrillReadStore), typeof(EfNumberDrillReadStore), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IDataHealthProbe), typeof(EfDataHealthProbe), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IStudyDayStore), typeof(EfStudyDayStore), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(IDailyReviewStore), typeof(EfDailyReviewStore), lifetime));
        // Opens its own scope per query, so any lifetime suits it.
        services.TryAdd(ServiceDescriptor.Describe(typeof(SentenceStudio.Services.PlanGeneration.IPlanBuildQueries),
            typeof(SentenceStudio.Services.PlanGeneration.EfPlanBuildQueries), lifetime));
        return services;
    }
}
