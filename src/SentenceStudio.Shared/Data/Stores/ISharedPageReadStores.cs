using SentenceStudio.Services.Progress;

namespace SentenceStudio.Data.Stores;

/// <summary>A Learning Resource's study history (issue #219) for the owner the caller passes. The web
/// answers it with <see cref="ResourceStudySummaryService"/>.</summary>
public interface IResourceStudySummaryStore
{
    Task<ResourceStudySummary?> GetAsync(
        string? userProfileId, string? resourceId, CancellationToken cancellationToken = default);
}

/// <summary>Conversation scenarios for the signed-in learner: the built-ins and the learner's own.
/// The web answers it with <see cref="ScenarioRepository"/>.</summary>
public interface IScenarioStore
{
    Task<List<SentenceStudio.Shared.Models.ConversationScenario>> GetAllAsync();
    Task<SentenceStudio.Shared.Models.ConversationScenario?> GetByIdAsync(string id);
    Task<List<SentenceStudio.Shared.Models.ConversationScenario>> GetPredefinedAsync();
    Task<List<SentenceStudio.Shared.Models.ConversationScenario>> GetUserScenariosAsync();
    Task<SentenceStudio.Shared.Models.ConversationScenario?> GetDefaultAsync();
    Task<SentenceStudio.Shared.Models.ConversationScenario?> FindByNameAsync(string name);
    Task<int> AddMissingBuiltInsAsync(IReadOnlyList<SentenceStudio.Shared.Models.ConversationScenario> builtIns);
    Task<string?> SaveAsync(SentenceStudio.Shared.Models.ConversationScenario scenario);
    Task<bool> DeleteAsync(string id);
}
