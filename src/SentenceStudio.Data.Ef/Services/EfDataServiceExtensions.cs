using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Repositories;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Services;

/// <summary>
/// The EF Core data layer for a host that runs the shared services on the server's database (the
/// web app): the repositories, the store interfaces they answer and the services built on them.
/// Call after <c>AddSentenceStudioCoreServices</c> and after the host registers
/// <see cref="ApplicationDbContext"/>.
/// </summary>
public static class EfDataServiceExtensions
{
    public static IServiceCollection AddSentenceStudioEfData(this IServiceCollection services)
    {
        services.AddSingleton<SceneImageService>();
        services.AddSingleton<StorytellerService>();
        // YouTube channel monitoring services
        services.AddSingleton<ChannelMonitorService>();
        services.TryAddSingleton<IChannelMonitor>(sp => sp.GetRequiredService<ChannelMonitorService>());
        services.AddSingleton<VideoImportPipelineService>();
        services.AddSingleton<IVideoImportPipeline>(sp => sp.GetRequiredService<VideoImportPipelineService>());
        // Repositories
        services.AddSingleton<StoryRepository>();
        services.AddSingleton<UserProfileRepository>();
        services.TryAddSingleton<SentenceStudio.Data.Stores.IUserProfileAppStore>(sp => sp.GetRequiredService<UserProfileRepository>());
        services.AddSingleton<UserActivityRepository>();
        services.AddSingleton<DiaryEntryRepository>();
        services.AddSingleton<ConversationRepository>();
        // Account export/deletion contributor for the legacy conversation activity.
        // Registered against the interface so the auth/account layer never has to
        // reference the repository (or know how ownership is enforced).
        services.AddSingleton<IConversationOwnerDataService>(sp =>
            sp.GetRequiredService<ConversationRepository>());
        services.AddSingleton<SkillProfileRepository>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<StreamHistoryRepository>();
        services.AddSingleton<VocabularyLookupRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Singleton);
        services.AddSingleton<VocabularyLearningContextRepository>();
        services.AddSingleton<VocabularyProgressService>();
        services.AddSingleton<IVocabularyProgressService>(provider =>
            provider.GetRequiredService<VocabularyProgressService>());
        services.AddSingleton<SmartResourceService>();
        // A Learning Resource's study history (issue #219), owner-scoped per call.
        services.AddSingleton<ResourceStudySummaryService>();
        services.AddScoped<MinimalPairRepository>();
        services.AddScoped<MinimalPairSessionRepository>();
        services.AddSingleton<ActivitySessionService>();
        services.AddSingleton<IActivitySessionService>(provider =>
            provider.GetRequiredService<ActivitySessionService>());

        services.AddSingleton<ScenarioRepository>();
        services.AddScoped<ExampleSentenceRepository>();
        services.AddScoped<VocabularyEncodingRepository>();
        services.AddScoped<VocabularyFilterService>();
        services.TryAddSingleton<IContentImportCommitter, EfContentImportCommitter>();
        services.TryAddScoped<SentenceStudio.Data.Stores.ITranscriptHarvestStore, SentenceStudio.Data.Stores.EfTranscriptHarvestStore>();
        services.AddSingleton<IProgressService, ProgressService>();
        // Backfill services
        services.AddSingleton<VocabularyClassificationBackfillService>();
        
        // Mobile schema sanity check service (DEBUG only on mobile)
        services.AddSingleton<MigrationSanityCheckService>();
        services.AddScoped<NumberContentSeeder>();
        services.AddScoped<NumberSessionService>();
        services.TryAddScoped<INumberSessionService>(sp => sp.GetRequiredService<NumberSessionService>());
        return services;
    }
}
