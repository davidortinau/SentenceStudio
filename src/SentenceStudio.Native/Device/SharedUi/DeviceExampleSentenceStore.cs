using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.SharedUi;

/// <summary>
/// <see cref="IExampleSentenceStore"/> on the device: the word editor's sentence writes of
/// <see cref="DeviceResourceStore"/> (each saved at once and queued as a row change) and the quiz
/// hints of <see cref="DeviceQuizQueries"/>, for the signed-in learner only. A refused write throws,
/// as the EF repository does for a sentence it cannot find.
/// </summary>
public sealed class DeviceExampleSentenceStore(
    DeviceResourceStore resources, DeviceQuizQueries quiz, IUserScopeProvider scope) : IExampleSentenceStore
{
    private const int MaxQuizHintsPerWord = 3;

    public Task<List<ExampleSentence>> GetByVocabularyWordIdAsync(string vocabularyWordId) =>
        scope.TryGetUserProfileId(out var owner)
            ? resources.OwnedExamplesOfWordAsync(owner, vocabularyWordId, CancellationToken.None)
            : Task.FromResult(new List<ExampleSentence>());

    public async Task<ExampleSentence> CreateAsync(ExampleSentence sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        return await resources.CreateOwnedExampleAsync(Owner(), sentence.VocabularyWordId, Draft(sentence),
                sentence.Source, sentence.Status, sentence.IsCore, CancellationToken.None).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The example sentence was not saved.");
    }

    public async Task<ExampleSentence> UpdateAsync(ExampleSentence sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        var owner = Owner();
        var stored = await StoredAsync(owner, sentence.Id).ConfigureAwait(false);
        var edited = await resources.EditOwnedExampleAsync(owner, stored.VocabularyWordId, stored.Id, Draft(sentence),
            CancellationToken.None).ConfigureAwait(false);
        if (!edited.Saved)
            throw new InvalidOperationException($"Example sentence {sentence.Id} was not saved ({edited.Status}).");
        if (stored.IsFlagged != sentence.IsFlagged)
        {
            var flagged = await resources.SetOwnedExampleFlagAsync(owner, stored.VocabularyWordId, stored.Id,
                sentence.IsFlagged, CancellationToken.None).ConfigureAwait(false);
            if (!flagged.Saved)
                throw new InvalidOperationException($"Example sentence {sentence.Id} was not flagged ({flagged.Status}).");
        }
        return await StoredAsync(owner, sentence.Id).ConfigureAwait(false);
    }

    public async Task<ExampleSentence> SetCoreAsync(string id, bool isCore)
    {
        var owner = Owner();
        var stored = await StoredAsync(owner, id).ConfigureAwait(false);
        var result = await resources.SetOwnedExampleCoreAsync(owner, stored.VocabularyWordId, id, isCore,
            CancellationToken.None).ConfigureAwait(false);
        if (!result.Saved)
            throw new InvalidOperationException($"Example sentence {id} was not saved ({result.Status}).");
        return await StoredAsync(owner, id).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id)
    {
        if (!scope.TryGetUserProfileId(out var owner))
            return;
        // Not the learner's (or gone): nothing to delete, as the EF repository does.
        if (await resources.OwnedExampleAsync(owner, id, CancellationToken.None).ConfigureAwait(false) is not { } stored)
            return;
        var result = await resources.DeleteOwnedExampleAsync(owner, stored.VocabularyWordId, id, CancellationToken.None)
            .ConfigureAwait(false);
        if (!result.Saved)
            throw new InvalidOperationException($"Example sentence {id} was not deleted ({result.Status}).");
    }

    public Task<IReadOnlyList<VocabQuizSentenceHint>> GetQuizHintsForWordsAsync(string userId,
        IEnumerable<string>? vocabularyWordIds, string? targetCefrLevel, int maxHintsPerWord = MaxQuizHintsPerWord,
        CancellationToken ct = default) =>
        IsSignedIn(userId)
            ? quiz.GetQuizHintsForWordsAsync(userId, vocabularyWordIds ?? [], targetCefrLevel, maxHintsPerWord, ct)
            : Task.FromResult<IReadOnlyList<VocabQuizSentenceHint>>([]);

    /// <summary>The quiz's written sentence, kept as an AI suggestion on the learner's own word.</summary>
    public async Task<VocabQuizSentenceHint?> SaveGeneratedQuizHintAsync(string userId, ExampleSentence suggestion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        if (!IsSignedIn(userId) || string.IsNullOrWhiteSpace(suggestion.VocabularyWordId))
            return null;
        // A generated sentence longer than the column is cut, as the EF repository does.
        var draft = Draft(suggestion) with
        {
            TargetSentence = Clip(suggestion.TargetSentence?.Trim() ?? string.Empty),
            NativeSentence = suggestion.NativeSentence?.Trim() is { Length: > 0 } native ? Clip(native) : null,
        };
        var saved = await resources.CreateOwnedExampleAsync(userId, suggestion.VocabularyWordId, draft,
            ExampleSentenceSource.AiGenerated, ExampleSentenceStatus.Suggested, coreWhenFirst: false, ct)
            .ConfigureAwait(false);
        return saved is null ? null : new VocabQuizSentenceHint(saved.Id, saved.VocabularyWordId, saved.TargetSentence);
    }

    private bool IsSignedIn(string? userId) =>
        !string.IsNullOrWhiteSpace(userId) && scope.TryGetUserProfileId(out var owner)
        && string.Equals(owner, userId.Trim(), StringComparison.Ordinal);

    private string Owner() => scope.TryGetUserProfileId(out var owner)
        ? owner
        : throw new UnauthorizedAccessException("Example sentences are saved only for the signed-in learner.");

    private async Task<ExampleSentence> StoredAsync(string owner, string id) =>
        await resources.OwnedExampleAsync(owner, id, CancellationToken.None).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Example sentence {id} not found");

    private static string Clip(string text) =>
        text.Length <= NativeExampleSentenceDraft.MaxLength ? text : text[..NativeExampleSentenceDraft.MaxLength];

    private static NativeExampleSentenceDraft Draft(ExampleSentence sentence) =>
        new(sentence.TargetSentence ?? string.Empty, sentence.NativeSentence, sentence.Register, sentence.DifficultyLevel);
}
