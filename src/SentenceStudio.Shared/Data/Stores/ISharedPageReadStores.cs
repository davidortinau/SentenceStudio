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

/// <summary>Word Association's finished rounds for the owner passed: the high scores read them, each
/// round adds one (a history row). The web answers it with <see cref="EfWordAssociationScoreStore"/>.</summary>
public interface IWordAssociationScoreStore
{
    /// <summary>The owner's best round score, among rounds at or after <paramref name="sinceUtc"/> when
    /// given; 0 when there is none.</summary>
    Task<int> BestScoreAsync(string owner, DateTime? sinceUtc, CancellationToken cancellationToken);

    Task AddAsync(SentenceStudio.Shared.Models.WordAssociationScore round, CancellationToken cancellationToken);
}

/// <summary>The signed-in learner's example sentences, as the word page and the Vocab Quiz use them.
/// The web answers it with <see cref="ExampleSentenceRepository"/>.</summary>
public interface IExampleSentenceStore
{
    Task<List<SentenceStudio.Shared.Models.ExampleSentence>> GetByVocabularyWordIdAsync(string vocabularyWordId);
    Task<SentenceStudio.Shared.Models.ExampleSentence> CreateAsync(SentenceStudio.Shared.Models.ExampleSentence sentence);
    Task<SentenceStudio.Shared.Models.ExampleSentence> UpdateAsync(SentenceStudio.Shared.Models.ExampleSentence sentence);
    Task<SentenceStudio.Shared.Models.ExampleSentence> SetCoreAsync(string id, bool isCore);
    Task DeleteAsync(string id);

    Task<IReadOnlyList<SentenceStudio.Shared.Models.VocabQuizSentenceHint>> GetQuizHintsForWordsAsync(
        string userId, IEnumerable<string>? vocabularyWordIds, string? targetCefrLevel,
        int maxHintsPerWord = 3, CancellationToken ct = default);

    Task<SentenceStudio.Shared.Models.VocabQuizSentenceHint?> SaveGeneratedQuizHintAsync(
        string userId, SentenceStudio.Shared.Models.ExampleSentence suggestion, CancellationToken ct = default);
}

/// <summary>A word's learning records, as the word page and the Vocab Quiz read them. The web answers
/// it with <see cref="VocabularyLearningContextRepository"/>.</summary>
public interface IVocabularyLearningContextStore
{
    /// <summary>The records of one of the learner's progress rows, newest first, each with its resource.</summary>
    Task<List<SentenceStudio.Shared.Models.VocabularyLearningContext>> GetByProgressIdAsync(string vocabularyProgressId);

    /// <summary>Rule 6 of docs/activity-session-format.md (<see cref="QuizRoundScoring"/>).</summary>
    Task<bool> QuizRoundWasScoredAsync(string userId, IEnumerable<string> roundWordIds, DateTime runStartedAt,
        CancellationToken cancellationToken = default);
}
