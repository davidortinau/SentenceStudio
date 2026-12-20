using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Native;

/// <summary>
/// The presenter tests' EF fixture for <see cref="INativeConversationScenarios"/>; the apps use
/// DeviceConversationScenarios. It seeds the predefined list through the source ScenarioService
/// on first use, with a provider that has no ISyncService, so seeding starts no sync.
/// </summary>
public sealed class NativeConversationScenarios(
    IServiceProvider services,
    NativeActivityOwner owner,
    ILoggerFactory loggers) : INativeConversationScenarios
{
    public async Task<IReadOnlyList<ConversationScenario>> GetAllAsync(
        string userId, CancellationToken cancellationToken)
    {
        if (!owner.IsActive(userId))
            return [];
        var repository = new ScenarioRepository(new WithoutSync(services),
            loggers.CreateLogger<ScenarioRepository>());
        var scenarios = await repository.GetAllAsync();
        if (scenarios.Any(scenario => scenario.IsPredefined))
            return scenarios;
        cancellationToken.ThrowIfCancellationRequested();
        if (!owner.IsActive(userId))
            return [];
        await new ScenarioService(repository, loggers.CreateLogger<ScenarioService>())
            .SeedPredefinedScenariosAsync();
        return owner.IsActive(userId) ? await repository.GetAllAsync() : [];
    }

    private sealed class WithoutSync(IServiceProvider inner) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(ISyncService) ? null : inner.GetService(serviceType);
    }
}
