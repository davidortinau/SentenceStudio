using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

/// <summary>
/// The diary calls the shared pages make, for the signed-in learner. The web answers it with
/// <see cref="DiaryEntryRepository"/>; a device data layer with its own store.
/// </summary>
public interface IDiaryEntryStore
{
    Task<List<DiaryEntry>> ListAsync();
    Task<DiaryEntry?> GetByDateAsync(DateTime date, string language);
    Task<DiaryEntry?> GetByIdAsync(string id);
    Task<DiaryEntry> UpsertAsync(DiaryEntry entry);
    Task<DiaryEntry?> SaveFeedbackAsync(string id, string? recommended, string? notes, string? strengths);
}

/// <summary>Minimal pairs as the shared pages use them; the owner is passed. The web answers it with
/// <see cref="SentenceStudio.Repositories.MinimalPairRepository"/>.</summary>
public interface IMinimalPairStore
{
    Task<MinimalPair?> CreatePairAsync(string userId, string wordAId, string wordBId, string? contrastLabel = null);
    Task<List<MinimalPair>> GetUserPairsAsync(string userId);
    Task<MinimalPair?> GetPairByIdAsync(string userId, string pairId);
    Task<bool> DeletePairAsync(string userId, string pairId);
}

/// <summary>Minimal pair practice sessions as the shared pages use them. The web answers it with
/// <see cref="SentenceStudio.Repositories.MinimalPairSessionRepository"/>.</summary>
public interface IMinimalPairSessionStore
{
    Task<MinimalPairSession?> StartSessionAsync(string userId, string mode, int? plannedTrialCount = null);
    Task<MinimalPairAttempt?> RecordAttemptAsync(string userId, string sessionId, string pairId,
        string promptWordId, string selectedWordId, bool isCorrect);
    Task<bool> EndSessionAsync(string userId, string sessionId);
}

/// <summary>The learner's lookup history: what Reading and Writing record and Recent lookups shows.
/// The web answers it with <see cref="VocabularyLookupRepository"/>.</summary>
public interface IVocabularyLookupStore
{
    Task<VocabularyLookupRecordStatus> RecordAsync(
        string expectedOwner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default);

    Task<VocabularyLookupPage> GetRecentAsync(
        string expectedOwner, int limit = VocabularyLookupRules.DefaultLimit,
        CancellationToken cancellationToken = default);

    Task<ResourceVocabularyWriteStatus> AddToVocabularyAsync(
        string expectedOwner, string lookupId, string resourceId, CancellationToken cancellationToken = default);
}

/// <summary>Saves an activity's UserActivity answer record. The web answers it with
/// <see cref="UserActivityRepository"/>.</summary>
public interface IUserActivityStore
{
    /// <summary>The rows saved, or -1, logged, when nothing was saved.</summary>
    Task<int> SaveAsync(UserActivity item);
}

/// <summary>The learner's audio history as the shared pages use it (How Do You Say, the speech clip
/// cache). The web answers it with <see cref="StreamHistoryRepository"/>.</summary>
public interface IStreamHistoryPageStore : IStreamHistoryStore
{
    /// <summary>The learner this store reads and writes for now, or null when there is none.</summary>
    string? ActiveOwnerId();

    Task<List<StreamHistory>> GetAllStreamHistoryAsync();

    Task<StreamHistory?> GetStreamHistoryAsync(string id);

    /// <summary>1 when deleted, 0 when refused (another learner's or absent), -1 on a database error.</summary>
    Task<int> DeleteStreamHistoryAsync(StreamHistory streamHistory);
}

/// <summary>The learner's Describe a Scene images as the shared Scene page uses them. The web
/// answers it with <see cref="SentenceStudio.Services.SceneImageService"/>.</summary>
public interface ISceneImageStore
{
    Task<List<SceneImage>> ListAsync();
    Task<SceneImage?> GetRandomAsync();

    /// <summary>The rows saved, or -1, logged, when nothing was saved.</summary>
    Task<int> SaveAsync(SceneImage item);

    /// <summary>The rows removed (0 when the image is not the learner's), or -1 on an error.</summary>
    Task<int> DeleteAsync(SceneImage item);
}

/// <summary>
/// What the shared Scene page puts in an image's <c>src</c>. A link image is its own URL; a photo
/// in media storage (<see cref="SentenceStudio.Contracts.Media.ScenePhotos"/>) needs the client's
/// own way to fetch it with the learner's sign-in: the web serves it through its own route, a device
/// from its offline copy.
/// </summary>
public interface ISceneImageSource
{
    /// <summary>A <c>src</c> for the image, or null when this client cannot show it now.</summary>
    Task<string?> SourceAsync(SceneImage image, CancellationToken cancellationToken);
}

/// <summary>Link images only: a stored or device photo has no source here.</summary>
public sealed class LinkSceneImageSource : ISceneImageSource
{
    public static readonly LinkSceneImageSource Instance = new();

    public Task<string?> SourceAsync(SceneImage image, CancellationToken cancellationToken) =>
        Task.FromResult(Link(image));

    /// <summary>The image's own URL when it is a link, else null.</summary>
    public static string? Link(SceneImage image) =>
        string.IsNullOrWhiteSpace(image.Url) || SceneImage.IsDevicePhoto(image.Url)
            || SentenceStudio.Contracts.Media.ScenePhotos.IsStored(image.Url)
            ? null
            : image.Url;
}

/// <summary>The learner's conversation history, for the conversation service. The web answers it
/// with <see cref="ConversationRepository"/>; on a device it stays on that device.</summary>
public interface IConversationStore
{
    Task<List<Conversation>> GetAllConversationsAsync();
    Task<Conversation?> GetMostRecentConversationAsync();
    Task<Conversation?> GetConversationAsync(string id);
    Task<List<ConversationChunk>> GetConversationChunksAsync(string conversationId);

    /// <summary>The conversation's ID, or null when refused or failed.</summary>
    Task<string?> SaveConversationAsync(Conversation conversation);

    Task<bool> SaveConversationChunkAsync(ConversationChunk chunk);
    Task<bool> DeleteConversationAsync(string conversationId);

    /// <summary>Removes one of the learner's messages (a sent message that got no reply).</summary>
    Task<bool> DeleteConversationChunkAsync(string chunkId);
}
