using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="ITranscriptHarvestStore"/> on the signed-in learner's device database. A kept sentence
/// is saved at once and queued as a row of ExampleSentence, with the same checks as
/// <see cref="ExampleSentenceRepository"/>.
/// </summary>
public sealed class DeviceTranscriptHarvestStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceTranscriptHarvestStore> logger)
    : ITranscriptHarvestStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<UserProfile?> GetProfileAsync(string userId, CancellationToken ct)
    {
        await using var connection = await _access.OpenAsync(userId, nameof(GetProfileAsync), ct).ConfigureAwait(false);
        return connection is null ? null : await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"UserProfile\" WHERE \"Id\" = @owner", DeviceRows.ReadUserProfile, ct, ("@owner", userId))
            .ConfigureAwait(false);
    }

    public async Task<List<TranscriptHarvestResource>> ListTranscriptResourcesAsync(string userId, CancellationToken ct)
    {
        await using var connection = await _access.OpenAsync(userId, nameof(ListTranscriptResourcesAsync), ct).ConfigureAwait(false);
        return connection is null ? [] : await connection.QueryAsync(
            """
            SELECT "Id", "Title", "Language", "Transcript" FROM "LearningResource"
            WHERE "UserProfileId" = @owner AND "Transcript" IS NOT NULL AND "Transcript" <> ''
            """, r => new TranscriptHarvestResource(r.Str("Id"), r.StrOrNull("Title"), r.StrOrNull("Language"), r.Str("Transcript")),
            ct, ("@owner", userId)).ConfigureAwait(false);
    }

    public async Task<List<VocabularyWord>> ListResourceWordsAsync(string userId, string resourceId, CancellationToken ct)
    {
        await using var connection = await _access.OpenAsync(userId, nameof(ListResourceWordsAsync), ct).ConfigureAwait(false);
        return connection is null ? [] : await connection.QueryAsync(
            """
            SELECT DISTINCT w.* FROM "ResourceVocabularyMapping" m
            JOIN "VocabularyWord" w ON w."Id" = m."VocabularyWordId"
            WHERE m."ResourceId" = @resource AND w."UserProfileId" = @owner
            """, DeviceRows.ReadVocabularyWord, ct, ("@resource", resourceId), ("@owner", userId)).ConfigureAwait(false);
    }

    public async Task<List<ExampleSentence>> ListExamplesForWordsAsync(string userId, IReadOnlyCollection<string> wordIds,
        CancellationToken ct)
    {
        if (wordIds.Count == 0)
            return [];
        await using var connection = await _access.OpenAsync(userId, nameof(ListExamplesForWordsAsync), ct).ConfigureAwait(false);
        if (connection is null)
            return [];
        var ids = wordIds.ToArray();
        var names = ids.Select((_, i) => "@w" + i).ToArray();
        return await connection.QueryAsync(
            $"SELECT * FROM \"ExampleSentence\" WHERE \"VocabularyWordId\" IN ({string.Join(", ", names)})",
            DeviceRows.ReadExampleSentence, ct, [.. ids.Select((id, i) => (names[i], (object?)id))]).ConfigureAwait(false);
    }

    public async Task<ExampleSentence?> AddReadingSentenceIfNewAsync(VocabularyWord word, string? learningResourceId,
        string targetSentence, string? nativeSentence, IReadOnlyCollection<ExampleSentence> existingForWord,
        ExampleSentenceStatus status, int capPerWordPerResource, CancellationToken ct)
    {
        if (ExampleSentenceRepository.ReadingSentence(word, targetSentence, requireTermInSentence: true) is not { } prepared)
            return null;
        if (ExampleSentenceRepository.HasOrIsCapped(existingForWord, prepared.Normalized, learningResourceId, capPerWordPerResource))
            return null;
        var owner = _access.ActiveOwner;
        if (string.IsNullOrEmpty(owner) || word.UserProfileId != owner)
        {
            logger.LogWarning("Transcript harvest skipped a sentence for a word that is not the signed-in learner's.");
            return null;
        }
        var database = await _access.DatabaseAsync(owner, nameof(AddReadingSentenceIfNewAsync), ct).ConfigureAwait(false);
        if (database is null)
            return null;
        var sentence = ExampleSentenceRepository.NewReadingSentence(owner, word.Id, learningResourceId, prepared.Trimmed,
            nativeSentence, status, SpeechRegister.Unspecified);
        await database.WriteAsync(async (connection, transaction) =>
        {
            (string Column, object? Value)[] fields =
            [
                ("VocabularyWordId", sentence.VocabularyWordId), ("LearningResourceId", sentence.LearningResourceId),
                ("TargetSentence", sentence.TargetSentence), ("NativeSentence", sentence.NativeSentence),
                ("AudioUri", null), ("IsCore", false), ("CreatedAt", sentence.CreatedAt), ("UpdatedAt", sentence.UpdatedAt),
                ("Source", sentence.Source), ("Status", sentence.Status), ("Register", sentence.Register),
                ("DifficultyLevel", null), ("IsFlagged", false),
            ];
            await connection.ExecuteAsync(transaction,
                $"""
                INSERT INTO "ExampleSentence" ("Id", "UserProfileId", {string.Join(", ", fields.Select(f => $"\"{f.Column}\""))})
                VALUES (@id, @owner, {string.Join(", ", fields.Select((_, i) => "@v" + i))})
                """, ct, [("@id", sentence.Id), ("@owner", owner), .. fields.Select((f, i) => ("@v" + i, f.Value))])
                .ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "ExampleSentence", sentence.Id, fields,
                sentence.UpdatedAt, ct).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
        return sentence;
    }
}
