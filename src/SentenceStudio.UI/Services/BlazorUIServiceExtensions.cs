using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Services;

namespace SentenceStudio.WebUI.Services;

public static class BlazorUIServiceExtensions
{
    /// <summary>
    /// Registers the shared Blazor UI services used by both MAUI Hybrid and server-side Blazor hosts.
    /// </summary>
    public static IServiceCollection AddBlazorUIServices(
        this IServiceCollection services,
        bool useCircuitScopedActivityTimer = false)
    {
        services.AddSingleton<ToastService>();
        services.AddSingleton<ModalService>();
        services.AddScoped<BlazorLocalizationService>();
        services.AddScoped<DisplayCultureApplier>();
        services.AddScoped<LearnerDeviceSettings>();
        services.AddScoped<DeviceSyncNow>();
        services.AddSingleton<BlazorNavigationService>();
        services.AddScoped<NavigationMemoryService>();
        // One learner's visit to an activity; scoped, so it outlives the pages it goes between.
        services.AddScoped<StudyTimeVisit>();
        // One learner's mountain, kept between the Library, a quiz and a word.
        services.AddScoped<MountainBoard>();
        // What an activity with nothing to work with lets the learner add, from the host's own stores.
        services.AddScoped<IActivityMaterialSource, ActivityMaterialSource>();
        services.AddScoped<ActivityMaterialOffers>();
        // One shared coach workspace per circuit. Scoped (not singleton) so two learners on the
        // server never share a coach session, and so the wide overlay and the /coach route are
        // compositions over the same instance.
        services.AddScoped<CoachScreenSubject>();
        services.AddScoped<CoachScreenContextCollector>();
        services.AddScoped<CoachWorkspaceState>();
        // The conversation shelf the workspace takes a thread from. Scoped for the same reason:
        // one learner's list of conversations is never another's.
        services.AddScoped<CoachFeatureFlags>();
        services.AddScoped<CoachConversationDirectory>();
        services.AddScoped<CoachMemoryDirectory>();
        // The one path that tears all of the above down when the signed-in account changes.
        // Scoped like everything it clears, and holding its own subscription to the
        // AuthenticationStateProvider, because in the MAUI BlazorWebView the scope outlives
        // sign-out and the layout that would otherwise own the subscription is rebuilt around
        // exactly the transition being watched for.
        services.AddScoped<CoachAccountBoundary>();
        // The coach's name, resolved from the language the learner is studying rather than from
        // the interface language. Scoped like everything else that belongs to one learner, and
        // registered after the boundary because it subscribes to it to re-resolve on an account
        // change. TryAdd on the source so a host with a cheaper answer can register its own first.
        services.TryAddScoped<ICoachPersonaLanguageSource, UserProfileCoachPersonaLanguageSource>();
        services.AddScoped<CoachPersona>();
        // How the page header's Sam icon opens the overlay's panel. Scoped with the overlay host
        // that attaches to it, so one learner's header can never open another's Sam.
        services.AddScoped<SentenceStudio.WebUI.Shared.Sam.SamEntryState>();
        if (useCircuitScopedActivityTimer)
        {
            services.AddScoped<SentenceStudio.Services.Timer.IActivityTimerService, SentenceStudio.Services.Timer.ActivityTimerService>();
        }
        else
        {
            services.AddSingleton<SentenceStudio.Services.Timer.IActivityTimerService, SentenceStudio.Services.Timer.ActivityTimerService>();
        }
        services.AddScoped<SentenceStudio.Services.DailyReview.IDailyReviewLanguageHelp, DailyReviewLanguageHelp>();
        // The MAUI heads bring their own recorder; one for each page that records.
        services.TryAddTransient<SentenceStudio.Abstractions.IVoiceRecorder, BrowserVoiceRecorder>();
        services.AddSingleton<IImportResultStore, ImportResultStore>();
        return services;
    }
}
