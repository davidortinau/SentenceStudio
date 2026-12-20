using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Progress;

/// <summary>
/// <see cref="IVocabularyProgressService"/> on the owner's device database: the answer path every
/// activity shares. An answer is scored with <see cref="VocabularyProgressService"/>'s own rules
/// (<see cref="DeviceAnswerScoring"/>) and queued as history; progress is the device's calculated
/// copy until the server's arrives. No owner, or a word that is not the owner's, writes nothing
/// and throws, as an answer must never look saved when it was not.
/// </summary>
public sealed class DeviceVocabularyProgressService(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    ILogger<DeviceVocabularyProgressService> logger) : IVocabularyProgressService
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<VocabularyProgress> RecordAttemptAsync(VocabularyAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var owner = _access.Resolve(attempt.UserId);
        var database = await RequireDatabaseAsync(owner, nameof(RecordAttemptAsync)).ConfigureAwait(false);
        attempt.UserId = owner;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var lexical = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"LexicalUnitType\" FROM \"VocabularyWord\" WHERE \"Id\" = @word AND \"UserProfileId\" = @owner",
                r => (LexicalUnitType?)r.Int("LexicalUnitType"), default,
                ("@word", attempt.VocabularyWordId), ("@owner", owner)).ConfigureAwait(false)
                ?? throw new InvalidOperationException("An answer was given to a word that is not the learner's own.");
            var scored = await DeviceAnswerScoring.RecordAsync(connection, transaction, owner, attempt, lexical, default)
                .ConfigureAwait(false);
            return scored.Progress;
        }, default).ConfigureAwait(false);
    }

    /// <summary>
    /// The stored row, or a new one that is not saved: the EF service saves an empty row here, but
    /// on the device that row would be a calculated copy with no answer behind it, which no pull
    /// would ever replace.
    /// </summary>
    public async Task<VocabularyProgress> GetProgressAsync(string vocabularyWordId, string userId = "")
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetProgressAsync), default)
            .ConfigureAwait(false);
        var stored = connection is null
            ? null
            : await DeviceQuizRows.FindProgressAsync(connection, null, owner, vocabularyWordId, default)
                .ConfigureAwait(false);
        return stored ?? VocabularyProgressService.CreateNewProgress(owner, vocabularyWordId, DateTime.UtcNow);
    }

    public Task<VocabularyProgress> GetOrCreateProgressAsync(string vocabularyWordId) =>
        GetProgressAsync(vocabularyWordId);

    public async Task<List<VocabularyProgress>> GetReviewCandidatesAsync(string userId = "")
    {
        var owner = _access.Resolve(userId);
        var all = await GetAllProgressAsync(owner).ConfigureAwait(false);
        if (all.Count == 0)
            return all;
        var mode = await GetLearningModeAsync(owner).ConfigureAwait(false);
        return all.Where(p => p.IsDueForReview && !VocabularyKnownRule.IsKnown(p, mode)).ToList();
    }

    public async Task<List<VocabularyProgress>> GetAllProgressAsync(string userId = "")
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetAllProgressAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(DeviceQuizRows.SelectProgress + " WHERE \"UserId\" = @owner",
            DeviceQuizRows.ReadProgress, default, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<Dictionary<string, VocabularyProgress>> GetProgressForWordsAsync(
        List<string> vocabularyWordIds, string userId = "")
    {
        if (vocabularyWordIds.Count == 0)
            return [];
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetProgressForWordsAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var result = new Dictionary<string, VocabularyProgress>(StringComparer.Ordinal);
        // SQLite allows a limited number of parameters per statement.
        foreach (var chunk in vocabularyWordIds.Distinct(StringComparer.Ordinal).Chunk(500))
        {
            var words = Sql.InList("w", chunk);
            var rows = await connection.QueryAsync(
                DeviceQuizRows.SelectProgress
                    + $" WHERE \"UserId\" = @owner AND \"VocabularyWordId\" IN ({words.Placeholders})",
                DeviceQuizRows.ReadProgress, default, [("@owner", owner), .. words.Args]).ConfigureAwait(false);
            foreach (var row in rows)
                result[row.VocabularyWordId] = row;
        }
        return result;
    }

    public async Task<Dictionary<string, VocabularyProgress>> GetAllProgressDictionaryAsync(string userId = "")
    {
        var result = new Dictionary<string, VocabularyProgress>(StringComparer.Ordinal);
        foreach (var row in await GetAllProgressAsync(userId).ConfigureAwait(false))
            result[row.VocabularyWordId] = row;
        return result;
    }

    public Task<VocabularyProgress> RecordCorrectAnswerAsync(string vocabularyWordId, InputMode inputMode,
        string activity = "VocabularyQuiz", string? learningResourceId = null) =>
        RecordAttemptAsync(LegacyAttempt(vocabularyWordId, inputMode, activity, learningResourceId, wasCorrect: true));

    public Task<VocabularyProgress> RecordIncorrectAnswerAsync(string vocabularyWordId, InputMode inputMode,
        string activity = "VocabularyQuiz", string? learningResourceId = null) =>
        RecordAttemptAsync(LegacyAttempt(vocabularyWordId, inputMode, activity, learningResourceId, wasCorrect: false));

    public async Task<LearningMode> GetLearningModeAsync(string userId = "")
    {
        var owner = _access.Resolve(userId);
        await using var connection = await _access.OpenAsync(owner, nameof(GetLearningModeAsync), default)
            .ConfigureAwait(false);
        return connection is null
            ? LearningMode.LearnerLed
            : await DeviceQuizRows.LearningModeAsync(connection, null, owner, default).ConfigureAwait(false);
    }

    public async Task<VocabularyMarkResult> SetLearnerMarkAsync(IReadOnlyCollection<string> vocabularyWordIds,
        VocabularyLearnerAction action, string userId = "", CancellationToken ct = default)
    {
        var owner = _access.Resolve(userId);
        var database = await _access.DatabaseAsync(owner, nameof(SetLearnerMarkAsync), ct).ConfigureAwait(false);
        if (database is null)
            return VocabularyMarkResult.Refused("Vocabulary_MarkRefusedNotYours");
        return await database.WriteAsync((connection, transaction) => DeviceLearnerMarks.ApplyAsync(
            connection, transaction, owner, vocabularyWordIds, action, logger, ct), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the row as the device's calculated copy (provisional): the server derives progress
    /// from history, so this change lasts on this device until the next pull brings the server's.
    /// </summary>
    public async Task UpdateProgressAsync(VocabularyProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var owner = _access.Resolve(progress.UserId);
        if (progress.UserId != owner)
            throw new UnauthorizedAccessException("A progress row is saved only for its own learner.");
        var database = await RequireDatabaseAsync(owner, nameof(UpdateProgressAsync)).ConfigureAwait(false);
        progress.UpdatedAt = DateTime.UtcNow;
        await database.WriteAsync(async (connection, transaction) =>
        {
            if (!await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @word AND \"UserProfileId\" = @owner",
                    default, ("@word", progress.VocabularyWordId), ("@owner", owner)).ConfigureAwait(false))
                throw new InvalidOperationException("A progress row was saved for a word that is not the learner's own.");
            var exists = await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"VocabularyProgress\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
                default, ("@id", progress.Id), ("@owner", owner)).ConfigureAwait(false);
            await DeviceQuizRows.SaveProgressAsync(connection, transaction, progress, exists, default)
                .ConfigureAwait(false);
        }, default).ConfigureAwait(false);
    }

    public async Task<List<VocabScoringResult>> ExtractAndScoreVocabularyAsync(
        List<VocabularyAnalysis>? vocabularyAnalysis, List<VocabularyWord> userVocabulary, string userId,
        string activity, float difficultyWeight, float? penaltyOverride = null)
    {
        var results = new List<VocabScoringResult>();
        foreach (var (word, attempt, analysis) in VocabularyProgressService.MatchGradedVocabulary(
                     vocabularyAnalysis, userVocabulary, userId, activity, difficultyWeight, penaltyOverride))
        {
            results.Add(new VocabScoringResult
            {
                Word = word,
                UpdatedProgress = await RecordAttemptAsync(attempt).ConfigureAwait(false),
                WasCorrect = analysis.UsageCorrect,
                UsedForm = analysis.UsedForm,
                UsageExplanation = analysis.UsageExplanation,
            });
        }
        return results;
    }

    public async Task RecordPassiveExposureAsync(string vocabularyWordId, string userId, string activity)
    {
        var owner = _access.Resolve(userId);
        var database = await RequireDatabaseAsync(owner, nameof(RecordPassiveExposureAsync)).ConfigureAwait(false);
        await database.WriteAsync(async (connection, transaction) =>
        {
            if (!await connection.ExistsAsync(transaction,
                    "SELECT 1 FROM \"VocabularyWord\" WHERE \"Id\" = @word AND \"UserProfileId\" = @owner",
                    default, ("@word", vocabularyWordId), ("@owner", owner)).ConfigureAwait(false))
                throw new InvalidOperationException("An exposure was recorded for a word that is not the learner's own.");
            var mode = await DeviceQuizRows.LearningModeAsync(connection, transaction, owner, default)
                .ConfigureAwait(false);
            await DeviceAnswerScoring.ExposeAsync(connection, transaction, owner, vocabularyWordId, activity, mode,
                default).ConfigureAwait(false);
        }, default).ConfigureAwait(false);
    }

    private async Task<DeviceDatabase> RequireDatabaseAsync(string owner, string operation) =>
        await _access.DatabaseAsync(owner, operation, default).ConfigureAwait(false)
        ?? throw new InvalidOperationException("No signed-in learner: nothing was saved.");

    // VocabularyProgressService's legacy answers: the difficulty and context it gives them.
    private VocabularyAttempt LegacyAttempt(string wordId, InputMode inputMode, string activity,
        string? learningResourceId, bool wasCorrect) => new()
    {
        VocabularyWordId = wordId,
        UserId = _access.ActiveOwner,
        Activity = activity,
        InputMode = inputMode.ToString(),
        LearningResourceId = learningResourceId,
        WasCorrect = wasCorrect,
        DifficultyWeight = VocabularyProgressService.CalculateLegacyDifficultyWeight(inputMode),
        ResponseTimeMs = 0,
        ContextType = "Isolated",
    };
}
