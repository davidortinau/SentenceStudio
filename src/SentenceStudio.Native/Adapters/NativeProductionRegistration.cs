using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace SentenceStudio.Native.Adapters;

/// <summary>The quiz ports that read no database, registered by every head.</summary>
public static class NativeProductionRegistration
{
    public static IServiceCollection AddSentenceStudioNativeQuizAdapters(
        this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Scoped<
            INativeQuizChoices, NativeQuizChoicesAdapter>());
        services.Replace(ServiceDescriptor.Scoped<
            INativeQuizEligibility, NativeQuizEligibilityAdapter>());
        services.Replace(ServiceDescriptor.Singleton<
            INativeQuizGrader, NativeQuizGraderAdapter>());
        return services;
    }
}
