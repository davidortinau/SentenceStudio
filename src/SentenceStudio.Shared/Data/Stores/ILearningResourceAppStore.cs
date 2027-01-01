using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

/// <summary>
/// The resource and vocabulary calls the shared Razor pages and AppLib services make
/// (docs/maui-device-layer-plan.md). The web and the API keep the EF
/// <see cref="LearningResourceRepository"/>; a device implements it in plain SQL on the owner's
/// database. An absent owner reads nothing and writes nothing. A device never computes smart lists
/// (the server owns them); a word delete hides the word and keeps its history.
/// </summary>
public interface ILearningResourceAppStore : ILearningResourceStore
{
    // Resources.

    Task<List<LearningResource>> GetAllResourcesLightweightAsync(
        string filterType = null!, List<string> filterLanguages = null!, string? userProfileId = null);

    Task<bool> StarterResourceExistsAsync(string? targetLanguage = null, string? userProfileId = null);

    Task<List<LearningResource>> GetResourcesForVocabularyWordAsync(string wordId, string? userProfileId = null);

    Task<List<LearningResource>> SearchResourcesAsync(string query);

    Task<string> SaveResourceAsync(LearningResource resource, string? userProfileId = null);

    Task<ResourceCreationResult> CreateOwnedResourceWithVocabularyAsync(
        LearningResource resource, IReadOnlyList<VocabularyWord> words, string userProfileId,
        CancellationToken cancellationToken = default, bool triggerSync = true);

    Task<int> DeleteResourceAsync(
        LearningResource resource, string? userProfileId = null, bool allowSmartResource = true, bool triggerSync = true);

    Task<bool> AddVocabularyToResourceAsync(string resourceId, string vocabularyWordId, string? userProfileId = null);

    Task<bool> RemoveVocabularyFromResourceAsync(string resourceId, string vocabularyWordId, string? userProfileId = null);

    Task<bool> BulkAssociateWordsWithResourceAsync(
        string resourceId, List<string> vocabularyWordIds, string? userProfileId = null);

    /// <summary>
    /// Puts each of the learner's words that is in none of their resources (smart lists do not
    /// count) into My Words (<see cref="SentenceStudio.Services.MyWords"/>). A page that saves a word
    /// and links it itself calls this when it is done. <paramref name="resourceLanguage"/> is the
    /// language of the resource the words were meant for, for a word without one. False when it
    /// could not be saved.
    /// </summary>
    Task<bool> EnsureWordsHaveResourceAsync(IReadOnlyCollection<string> wordIds, string? userProfileId = null,
        string? resourceLanguage = null);

    /// <summary>
    /// How many of the learner's words (or whether <paramref name="wordId"/>) are in this resource
    /// and no other. While there are any, My Words is not deleted and such a word is not taken out of it.
    /// </summary>
    Task<int> CountWordsOnlyInResourceAsync(string resourceId, string? wordId = null, string? userProfileId = null);

    Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string userProfileId,
        CancellationToken cancellationToken = default);

    Task GetStarterVocabulary(string nativeLanguage, string targetLanguage);

    /// <summary>
    /// Starter words in <paramref name="targetLanguage"/> written by the AI, not saved
    /// (<see cref="SentenceStudio.Services.StarterVocabulary"/>). Empty when the AI answered nothing
    /// it could read; a failed request throws.
    /// </summary>
    Task<List<VocabularyWord>> GenerateStarterVocabularyAsync(
        string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default);

    // Words.

    Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string? userProfileId = null);

    Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string? userProfileId = null);

    Task<List<VocabularyWord>> GetAllVocabularyWordsAsync();

    Task<VocabularyWord?> FindDuplicateVocabularyWordAsync(string targetTerm, string nativeTerm, CancellationToken ct = default);

    Task<List<VocabularyWord>> SearchVocabularyWordsForResourceAsync(
        string query, string language, string resourceId, int limit = 20, string? userProfileId = null,
        CancellationToken cancellationToken = default);

    Task<VocabularyWord?> GetVocabularyWordForLearnerAsync(string wordId, string? userProfileId, CancellationToken ct = default);

    Task<string?> GetTargetLanguageAsync(string? userProfileId = null, CancellationToken cancellationToken = default);

    Task<List<VocabularyWord>> GetOrphanedVocabularyWordsAsync(string? userProfileId = null);

    /// <param name="resourceIds">
    /// For a new word, the learner's resources it goes into, linked in the same write: a sync never
    /// sees the word without them. Empty: it goes into My Words. Null: the caller links it. Nothing
    /// is saved (<see cref="ResourceGone"/>) when one is not the learner's or is a smart list. An
    /// existing word keeps its links.
    /// </param>
    Task<int> SaveWordAsync(VocabularyWord word, string? userProfileId = null,
        IReadOnlyCollection<string>? resourceIds = null);

    /// <summary><see cref="SaveWordAsync"/>'s answer when a resource for a new word is not there.</summary>
    const int ResourceGone = -2;

    Task<VocabularyWordTermsUpdateResult> UpdateVocabularyWordTermsAsync(
        string wordId, string targetTerm, string nativeTerm, string? userProfileId = null);

    /// <summary>The parts of the learner's phrase that are the learner's own words.</summary>
    Task<List<VocabularyWord>> GetPhraseConstituentsForLearnerAsync(
        string phraseWordId, string? userProfileId, CancellationToken ct = default);

    /// <summary>Up to <paramref name="limit"/> of the learner's words in <paramref name="language"/> (any when
    /// empty) whose target or native term contains <paramref name="query"/>, case ignored, by target term;
    /// <paramref name="excludeWordId"/> left out.</summary>
    Task<List<VocabularyWord>> SearchLearnersWordsAsync(
        string query, string? language, string? excludeWordId, int limit, string? userProfileId, CancellationToken ct = default);

    Task<bool> SetPhraseConstituentsForLearnerAsync(
        string phraseWordId, IReadOnlyCollection<string> constituentIds, string? userProfileId, CancellationToken ct = default);

    Task<VocabularyWordSaveResult> SaveLearnersVocabularyWordAsync(
        VocabularyWord word, string? userProfileId, CancellationToken ct = default,
        IReadOnlyCollection<string>? resourceIds = null);

    Task<VocabularyWordDeleteResult> DeleteVocabularyWordAsync(
        string wordId, string? userProfileId = null, CancellationToken ct = default);

    Task<VocabularyBulkDeleteResult> BulkDeleteVocabularyWordsAsync(
        List<string> vocabularyWordIds, string? userProfileId = null, CancellationToken ct = default);

    Task<int> BulkUpdateLemmasAsync(Dictionary<string, string> wordIdToLemma, string? userProfileId = null);

    Task<int> BulkSetLanguageAsync(List<string> vocabularyWordIds, string language, string? userProfileId = null);

    Task<int> BulkAddTagsAsync(List<string> vocabularyWordIds, IEnumerable<string> tagsToAdd, string? userProfileId = null);

    // Duplicates.

    Task<VocabularyDuplicateScanResult> FindDuplicateVocabularyGroupsAsync(
        string? focusTerm = null, int skip = 0, int take = 20, CancellationToken ct = default, string? userProfileId = null);

    Task<VocabularyMergeResult> MergeVocabularyWordsWithResultAsync(
        string keeperWordId, List<string> deleteWordIds, CancellationToken ct = default, string? userProfileId = null);

    Task<VocabularyMergeAllResult> MergeSafeDuplicateGroupsAsync(
        CancellationToken ct = default, string? userProfileId = null, string? focusTerm = null,
        IReadOnlyCollection<string>? leaveOut = null, IReadOnlyCollection<string>? keepers = null);

    Task<bool> KeepDuplicatesApartAsync(
        IReadOnlyCollection<string> copyIds, VocabularyDuplicateDecider decidedBy, string? reason,
        CancellationToken ct = default, string? userProfileId = null);

    Task<IReadOnlyList<VocabularyDuplicateDecisionSummary>> GetStandingDuplicateDecisionsAsync(
        CancellationToken ct = default, string? userProfileId = null, string? focusTerm = null);

    Task<bool> UndoDuplicateDecisionAsync(string decisionId, CancellationToken ct = default, string? userProfileId = null);

    /// <summary>The groups the rules could not merge, for the AI to judge by meaning.</summary>
    Task<IReadOnlyList<VocabularyDuplicateAiGroup>> GetDuplicateGroupsForAiAsync(
        CancellationToken ct = default, string? userProfileId = null);

    Task<VocabularyDuplicateApplyResult> ApplyDuplicateResolutionAsync(
        IReadOnlyList<VocabularyDuplicateAiGroup> asked, IReadOnlyList<VocabularyDuplicateAiResult> results,
        CancellationToken ct = default, string? userProfileId = null, IReadOnlyCollection<string>? keepers = null);
}
