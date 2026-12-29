using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native;

/// <summary>
/// The EF Core implementations of the native slice's data ports. No app registers them: the native
/// heads and the MAUI apps run on the device data layer. The presenter tests use them as a fixture.
/// </summary>
public static class NativeEfFixtureRegistration
{
    /// <summary>The presentation slice over the EF data fixture.</summary>
    public static IServiceCollection AddSentenceStudioNativeSlice(this IServiceCollection services) =>
        services.AddSentenceStudioNativeSliceCore().AddEfNativeSliceData();

    /// <summary>The EF Core implementations of the slice's data ports, for the tests' fixture.</summary>
    public static IServiceCollection AddEfNativeSliceData(this IServiceCollection services)
    {
        services.TryAddScoped<ExampleSentenceRepository>();
        services.TryAddSingleton<INativeQuizQueries, EfNativeQuizQueries>();
        services.TryAddSingleton<VocabularyLookupRepository>();
        services.TryAddSingleton<INativeLookupStore, EfNativeLookupStore>();
        // The activities' answer record, owned-word, lookup, round and gallery storage (EF here; the
        // device data layer replaces them in AddDeviceActivityStores).
        services.AddEfNativeActivityStores();
        services.TryAddScoped<SentenceStudio.Services.Numbers.NumberContentSeeder>();
        services.TryAddScoped<SentenceStudio.Services.Numbers.NumberSessionService>();
        services.AddTransient<NativeDiaryStore>();
        // Video Watching: the shared YouTube id extraction the source page uses
        // (transient: it resolves the scoped repositories of the activity scope).
        services.TryAddTransient<VideoWatchingService>();
        services.AddTransient<NativeMinimalPairStore>();
        services.AddNativeActivityTableDefaults();
        services.AddEfNativeStudyQueries();
        services.TryAddTransient<INativeConversationScenarios, NativeConversationScenarios>();
        services.TryAddTransient<SentenceStudio.Native.Features.ActivityLog.IActivityLogSource>(sp =>
            new SentenceStudio.Native.Features.ActivityLog.EfActivityLogSource(sp));
        services.TryAddTransient<ILibraryCountSource>(sp => new EfLibraryCountSource(sp));
        services.TryAddSingleton<INativePlanLeaseSource, EfPlanLeaseSource>();
        services.TryAddSingleton<SentenceStudio.Services.PlanGeneration.IPlanBuildQueries,
            SentenceStudio.Services.PlanGeneration.EfPlanBuildQueries>();
        services.TryAddTransient<INativeQuizLearnerWrites, EfNativeQuizLearnerWrites>();
        services.TryAddSingleton<INativeResourceStore, NativeResourceStore>();
        services.TryAddSingleton<SentenceStudio.Data.Stores.IDailyReviewStore, SentenceStudio.Data.Stores.EfDailyReviewStore>();
        // A Learning Resource's study history (issue #219): the shared owner-scoped read.
        services.TryAddSingleton<SentenceStudio.Services.Progress.ResourceStudySummaryService>();
        services.TryAddSingleton<INativeResourceStudySummaries, EfNativeResourceStudySummaries>();
        // Import Content: the shared ContentImportService for the verified owner.
        services.TryAddSingleton<SentenceStudio.Native.Features.Import.INativeContentImport,
            NativeContentImport>();
        services.TryAddSingleton<SentenceStudio.Services.IContentImportCommitter,
            SentenceStudio.Services.EfContentImportCommitter>();
        services.TryAddSingleton<SentenceStudio.Native.Features.Import.INativeYouTubeResources,
            EfNativeYouTubeResources>();
        return services;
    }

    public static IServiceCollection AddSentenceStudioNativeProductionAdapters(
        this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<
            INativePlanCreation, NativePlanCreationAdapter>());
        services.Replace(ServiceDescriptor.Singleton<
            INativeQuizAttemptCommitter, NativeQuizAttemptCommitterAdapter>());
        return services.AddSentenceStudioNativeQuizAdapters();
    }
}

/// <summary>The EF context a fixture lease holds.</summary>
internal static class NativePlanLeaseEf
{
    public static ApplicationDbContext? Database(this NativePlanLease lease) =>
        lease.DataContext as ApplicationDbContext;

    public static ApplicationDbContext RequireDatabase(this NativePlanLease lease) =>
        lease.Database() ?? throw new NotSupportedException("This plan lease is on the device database, which has no EF context.");
}

/// <summary>The fixture's plan service for a lease, on EF's <see cref="PlanService"/>.</summary>
internal sealed class EfPlanLeaseSource : INativePlanLeaseSource
{
    public NativePlanLease Create(IServiceScope scope, IUserScopeProvider owner, IPlanDateContext date,
        DateTime dayStartUtc)
    {
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var plan = new PlanService(
            db,
            owner,
            date,
            services.GetRequiredService<IDeterministicPlanGenerator>(),
            services.GetRequiredService<IPlanCopyProvider>(),
            services.GetRequiredService<ILogger<PlanService>>(),
            services.GetService<ILlmPlanGenerator>());
        return new NativePlanLease(scope, db, plan, plan.GenerateNativeTodayAsync, date.UserLocalDate, dayStartUtc);
    }
}

