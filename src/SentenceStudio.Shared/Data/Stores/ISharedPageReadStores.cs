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

/// <summary>The Number Drill's reference content and the learner's number mastery, as its pages read them.</summary>
public interface INumberDrillReadStore
{
    /// <summary>The active contexts in sort order.</summary>
    Task<List<SentenceStudio.Shared.Models.Numbers.NumberContext>> ListActiveContextsAsync(CancellationToken ct = default);

    /// <summary>The active sub-modes of <paramref name="maxPhase"/> or earlier, in no set order.</summary>
    Task<List<SentenceStudio.Shared.Models.Numbers.NumberSubMode>> ListActiveSubModesAsync(int maxPhase, CancellationToken ct = default);

    /// <summary>The learner's mastery rows in one language; none without a learner.</summary>
    Task<List<SentenceStudio.Shared.Models.Numbers.NumberMasteryProgress>> GetMasteryAsync(
        string userProfileId, string languageCode, CancellationToken ct = default);
}

/// <summary>What the debug health page shows of the app's database.</summary>
public sealed record DataHealthReport(
    bool CanConnect, string Provider, int TableCount, IReadOnlyList<string> AppliedMigrations, int PendingMigrations,
    int WordCount, int WordsWithProgress, int ResourceCount);

/// <summary>Reads <see cref="DataHealthReport"/> from the database this host uses.</summary>
public interface IDataHealthProbe
{
    Task<DataHealthReport> CheckAsync(CancellationToken ct = default);
}

/// <summary>A learner's resource with a transcript, as the transcript sentence harvest reads it.</summary>
public sealed record TranscriptHarvestResource(string Id, string? Title, string? Language, string Transcript);

/// <summary>What the transcript sentence harvest reads and writes, for one learner.</summary>
public interface ITranscriptHarvestStore
{
    Task<SentenceStudio.Shared.Models.UserProfile?> GetProfileAsync(string userId, CancellationToken ct);

    /// <summary>The learner's resources with a transcript.</summary>
    Task<List<TranscriptHarvestResource>> ListTranscriptResourcesAsync(string userId, CancellationToken ct);

    /// <summary>The learner's own words in the resource.</summary>
    Task<List<SentenceStudio.Shared.Models.VocabularyWord>> ListResourceWordsAsync(string userId, string resourceId, CancellationToken ct);

    /// <summary>The sentences of the learner's words.</summary>
    Task<List<SentenceStudio.Shared.Models.ExampleSentence>> ListExamplesForWordsAsync(
        string userId, IReadOnlyCollection<string> wordIds, CancellationToken ct);

    /// <summary>Keeps a transcript sentence as the word's reading example unless the word has it, the
    /// resource gave the word its cap, or it is blank, too long or lacks the word; null when not kept.</summary>
    Task<SentenceStudio.Shared.Models.ExampleSentence?> AddReadingSentenceIfNewAsync(
        SentenceStudio.Shared.Models.VocabularyWord word, string? learningResourceId, string targetSentence,
        string? nativeSentence, IReadOnlyCollection<SentenceStudio.Shared.Models.ExampleSentence> existingForWord,
        SentenceStudio.Shared.Models.ExampleSentenceStatus status, int capPerWordPerResource, CancellationToken ct);
}
