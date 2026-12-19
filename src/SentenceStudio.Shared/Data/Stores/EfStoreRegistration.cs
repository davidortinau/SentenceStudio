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
        services.TryAdd(ServiceDescriptor.Describe(typeof(IStreamHistoryStore),
            sp => sp.GetRequiredService<StreamHistoryRepository>(), lifetime));
        services.TryAdd(ServiceDescriptor.Describe(typeof(ILearningResourceAppStore),
            sp => sp.GetRequiredService<LearningResourceRepository>(), lifetime));
        return services;
    }
}
