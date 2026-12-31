using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

public interface IActivitySessionService
{
    Task<ActivitySession?> GetResumableAsync(string userId, string activityType, string launchContextKey);

    /// <summary>
    /// The newest unfinished run of a plan step, whatever words it was launched with. The server's plan drops
    /// the words that are not due any more, so the step's launch key changes while its round is being practised.
    /// A device's plan keeps its words: there the launch key finds the run.
    /// </summary>
    Task<ActivitySession?> GetResumableForPlanItemAsync(string userId, string activityType, string planItemId) =>
        Task.FromResult<ActivitySession?>(null);

    Task<ActivitySession?> SaveSnapshotAsync(string userId, string activityType, string launchContextKey, string stateJson);
    Task CompleteAsync(string userId, string activityType, string launchContextKey);
    Task AbandonAsync(string userId, string sessionId);
}
