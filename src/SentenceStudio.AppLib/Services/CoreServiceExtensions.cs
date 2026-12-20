using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Abstractions;
using SentenceStudio.Services.LanguageSegmentation;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Speech;

namespace SentenceStudio.Services;

/// <summary>
/// Registers the core SentenceStudio application services shared by all hosts
/// (MAUI Hybrid and server-side Blazor). Platform-specific abstractions
/// (IFileSystemService, IPreferencesService, etc.) must be registered by
/// each host before calling this method. No data store is registered here: the web host adds
/// the EF one (<c>AddSentenceStudioEfData</c> in SentenceStudio.Data.Ef), the MAUI apps the
/// device one (<c>AddSharedUiDeviceData</c>).
/// </summary>
public static class CoreServiceExtensions
{
    public static IServiceCollection AddSentenceStudioCoreServices(this IServiceCollection services)
    {
        // Theme presentation state is NOT registered here. Its correct lifetime differs by host —
        // singleton on MAUI (the process is the device), scoped on the web (the circuit is the
        // browser) — and a shared extension cannot pick one without breaking the other. Hosts call
        // AddDeviceThemePresentation() or AddBrowserThemePresentation() explicitly.
        // See ThemePresentationServiceCollectionExtensions.

        // Activity services
        services.AddSingleton<TeacherService>();
        services.AddSingleton<ConversationService>();
        services.AddSingleton<DiaryService>();
        services.AddSingleton<AiService>();
        services.AddSingleton<IAiService>(sp => sp.GetRequiredService<AiService>());
        services.AddSingleton<ClozureService>();
        services.AddSingleton<WordAssociationService>();
        services.AddSingleton<TranslationService>();
        services.AddSingleton<ShadowingService>();
        services.AddSingleton<VideoWatchingService>();
        services.AddSingleton<AudioAnalyzer>();
        services.AddSingleton<IYouTubeImportService, YouTubeImportService>();
        services.AddSingleton<ElevenLabsSpeechService>();
        
        services.AddSingleton<NameGenerationService>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<DeviceStudySettings>();
        // Voice lists and speech come from the API as the signed-in learner (AddApiClients); the
        // hosts hold no ElevenLabs key.
        services.AddSingleton<IVoiceDiscoveryService, SentenceStudio.Services.Api.ApiVoiceDiscoveryService>();

        // Language segmenters
        services.AddSingleton<KoreanLanguageSegmenter>();
        services.AddSingleton<GenericLatinSegmenter>();
        services.AddSingleton<FrenchLanguageSegmenter>();
        services.AddSingleton<GermanLanguageSegmenter>();
        services.AddSingleton<SpanishLanguageSegmenter>();
        services.AddSingleton<IEnumerable<ILanguageSegmenter>>(provider =>
            new List<ILanguageSegmenter>
            {
                provider.GetRequiredService<KoreanLanguageSegmenter>(),
                provider.GetRequiredService<GenericLatinSegmenter>(),
                provider.GetRequiredService<FrenchLanguageSegmenter>(),
                provider.GetRequiredService<GermanLanguageSegmenter>(),
                provider.GetRequiredService<SpanishLanguageSegmenter>()
            });
        services.AddSingleton<LanguageSegmenterFactory>();
        services.AddSingleton<TranscriptFormattingService>();
        services.AddSingleton<TranscriptSentenceExtractor>();

        services.AddSingleton<VocabQuizLaunchValidator>();

        // Post-login routing decision (issue #187) — keep the rule out of LoginPage
        // and MainLayout so it's testable and consistent.
        services.AddSingleton<IPostLoginRouter, PostLoginRouter>();

        services.AddSingleton<IScenarioService, ScenarioService>();

        services.AddSingleton<EncodingStrengthCalculator>();

        services.AddSingleton<ISearchQueryParser, SearchQueryParser>();

        // Content import
        services.AddScoped<IContentImportService, ContentImportService>();
        services.AddScoped<ITranscriptSentenceHarvestService, TranscriptSentenceHarvestService>();

        // Shared ingest supporting services (cross-platform; queue is iOS-only, registered per head)
        services.AddSingleton<SharedIngestNotifier>();
        services.AddSingleton<SharedIngestDrainGate>();
        services.AddHttpClient<IWebArticleFetcher, WebArticleFetcher>();
        services.AddScoped<ISharedInboxResourceFinder, LearningResourceSharedInboxFinder>();
        services.AddScoped<IActiveUserProfileProvider, UserProfileActiveProvider>();

        // Progress & timing
        services.AddSingleton<ProgressCacheService>();

        // Plan generation — use local DeterministicPlanBuilder for rich narratives
        services.AddSingleton<DeterministicPlanBuilder>();
        services.AddSingleton<GeneratedPlanValidator>();
        services.AddSingleton<ILlmPlanGenerationService, LlmPlanGenerationService>();
        services.AddSingleton<VocabularyExampleGenerationService>();

        // New split: IDeterministicPlanGenerator is ALWAYS registered.
        // ILlmPlanGenerator is registered conditionally below, only if an
        // IChatClient is available. Callers (IPlanService, future thin
        // clients) resolve ILlmPlanGenerator as optional and fall back to
        // the deterministic generator when absent. v1 has no real LLM call;
        // see LlmPlanGenerator XML doc.
        services.AddSingleton<SentenceStudio.Services.Plans.IDeterministicPlanGenerator,
                              SentenceStudio.Services.Plans.DeterministicPlanGenerator>();
        if (services.Any(d => d.ServiceType == typeof(Microsoft.Extensions.AI.IChatClient)))
        {
            services.AddSingleton<SentenceStudio.Services.Plans.ILlmPlanGenerator,
                                  SentenceStudio.Services.Plans.LlmPlanGenerator>();
        }

        // Plan scope + date context (device side).
        //   - DeviceUserScopeProvider wraps the single active user profile id;
        //     auth/sign-in flow calls SetActiveUser(...) after login.
        //   - IPlanDateContext is resolved on-demand from TimeZoneInfo.Local so
        //     DST shifts and travel-induced timezone changes apply immediately
        //     without re-creating the singleton.
        services.AddSingleton<SentenceStudio.Services.DeviceUserScopeProvider>();
        services.AddSingleton<SentenceStudio.Services.Plans.IUserScopeProvider>(sp =>
            sp.GetRequiredService<SentenceStudio.Services.DeviceUserScopeProvider>());
        services.AddSingleton<SentenceStudio.Services.DevicePlanDateContextProvider>();
        services.AddTransient<SentenceStudio.Services.Plans.IPlanDateContext>(sp =>
            sp.GetRequiredService<SentenceStudio.Services.DevicePlanDateContextProvider>().Current());

        // App state
        services.AddSingleton<IAppState, AppState>();


        // Number activity services (Phase 1: Korean)
        services.AddSingleton<INumberItemGenerator, KoreanNumberItemGenerator>();
        services.AddSingleton<INumberAnswerGrader, KoreanNumberAnswerGrader>();
        services.AddSingleton<INumberTtsService>(sp =>
        {
            var elevenLabsService = sp.GetRequiredService<ElevenLabsSpeechService>();
            return new ElevenLabsNumberTtsAdapter(elevenLabsService);
        });
        services.AddSingleton<INumberAudioCache, NumberAudioCache>();

        // Photo viewer presentation seam — reversible abstraction for prototype comparison.
        // Release: always uses DefaultPhotoViewerService (declines native → Razor overlay).
        // Debug: DebugPhotoViewerSelector reads a preference key to choose prototype path.
#if DEBUG
        services.AddSingleton<IPhotoViewerService>(sp =>
            new DebugPhotoViewerSelector(
                sp.GetRequiredService<IPreferencesService>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>()
                    .CreateLogger<DebugPhotoViewerSelector>()));
#else
        services.AddSingleton<IPhotoViewerService, DefaultPhotoViewerService>();
#endif
        services.AddSingleton<PhotoViewerCoordinator>();

        return services;
    }
}
