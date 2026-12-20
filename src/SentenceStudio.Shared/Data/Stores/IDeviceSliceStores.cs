using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

// The storage seam of the native apps (docs/nativeaot-data-plan-2026-12.md): what the shared
// presenters and plan code read and write, with two implementations. The EF repositories
// implement these for the server, the web app, the MAUI apps and the native apps' current build;
// the device data layer implements them in plain SQL for the NativeAOT build. Each interface holds
// only what a caller uses through it; a method is added when a caller moves onto the seam.
// Semantics are the EF repositories' (owner scoping, target-language filters, ordering), and one
// test suite runs against both implementations.

/// <summary>The learner's profile and language settings (<see cref="UserProfileRepository"/>).</summary>
public interface IUserProfileStore
{
    Task<UserProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default);

    Task<LearnerSettingsOverview?> GetLanguageSettingsAsync(
        string? owner, CancellationToken cancellationToken = default);

    Task<bool> SetLanguageSettingAsync(
        string? owner, string? language, string name, string? value,
        CancellationToken cancellationToken = default);

    Task<bool> AddDeviceSettingsWhereAbsentAsync(
        string? owner, IReadOnlyCollection<(string Language, string Name, string Value)> values,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The active profile when the caller names no owner: the single-user EF path (MAUI) reads
    /// it from preferences. Every other store has no such form and returns null.
    /// </summary>
    Task<UserProfile?> GetActiveProfileAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<UserProfile?>(null);

    /// <summary>
    /// Makes sure the learner's smart resources exist (plan generation). The EF repository seeds
    /// them; on the device data layer the server owns smart resources, so this does nothing.
    /// </summary>
    Task EnsureSmartResourcesAsync(UserProfile profile, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>Resources and their words (<see cref="LearningResourceRepository"/>).</summary>
public interface ILearningResourceStore
{
    Task<List<LearningResource>> GetResourcesInTargetLanguageAsync(
        string? userProfileId = null, string? filterType = null, CancellationToken cancellationToken = default);

    Task<List<VocabularyWord>> GetVocabularyWordsInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default);

    Task<List<VocabularyWord>> GetAllVocabularyWordsWithResourcesAsync(string? userProfileId = null);

    Task<LearningResource?> GetResourceAsync(string resourceId, string? userProfileId = null);
}

/// <summary>Words' progress and its summaries (<see cref="VocabularyProgressRepository"/>).</summary>
public interface IVocabularyProgressStore
{
    Task<(int New, int Learning, int Familiar, int Review, int Known)> GetVocabSummaryCountsAsync(string userId = "");

    Task<double> GetSuccessRate7dAsync(string userId = "");

    Task<List<VocabularyProgress>> GetDueVocabularyAsync(DateTime asOfDate, string userId = "");

    Task<List<VocabularyProgress>> GetUnseenMappedVocabularyAsync(
        string userId = "", int limit = 15, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, ResourceWordStats>> GetResourceWordStatsAsync(
        string userProfileId, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken = default);

    Task<List<VocabularyProgress>> GetByWordIdsForUserAsync(List<string> vocabularyWordIds, string? userId = null);

    Task<LearningMode> GetLearningModeAsync(string userId = "", CancellationToken ct = default);
}

/// <summary>Skills (<see cref="SkillProfileRepository"/>).</summary>
public interface ISkillProfileStore
{
    Task<List<SkillProfile>> ListInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default);

    Task<SkillProfile?> GetAsync(string skillId, string? userProfileId = null, bool includeArchived = false);

    Task<SkillProfile?> GetSkillProfileAsync(
        string skillID, string? userProfileId = null, bool includeArchived = false);
}

/// <summary>Spoken phrases cached on this device (<see cref="StreamHistoryRepository"/>), for the active owner.</summary>
public interface IStreamHistoryStore
{
    Task<StreamHistory?> GetStreamHistoryByPhraseAndVoiceAsync(string phrase, string voiceId);

    Task<int> SaveStreamHistoryAsync(StreamHistory streamHistory);
}
