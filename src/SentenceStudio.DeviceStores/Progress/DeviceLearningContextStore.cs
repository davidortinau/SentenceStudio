using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Progress;

/// <summary>
/// <see cref="IVocabularyLearningContextStore"/> on the signed-in learner's device database. Only the
/// learner's own progress rows are read: a record is theirs through its progress row's owner.
/// </summary>
public sealed class DeviceLearningContextStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceLearningContextStore> logger)
    : IVocabularyLearningContextStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<List<VocabularyLearningContext>> GetByProgressIdAsync(string vocabularyProgressId)
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetByProgressIdAsync), CancellationToken.None)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var contexts = await connection.QueryAsync(
            """
            SELECT c.* FROM "VocabularyLearningContext" c
            JOIN "VocabularyProgress" p ON p."Id" = c."VocabularyProgressId"
            WHERE c."VocabularyProgressId" = @progress AND p."UserId" = @owner
            ORDER BY c."LearnedAt" DESC
            """, DeviceRows.ReadVocabularyLearningContext, CancellationToken.None,
            ("@progress", vocabularyProgressId), ("@owner", owner)).ConfigureAwait(false);
        var resourceIds = contexts.Select(c => c.LearningResourceId).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (resourceIds.Count > 0)
        {
            var resources = new Dictionary<string, LearningResource>(StringComparer.Ordinal);
            foreach (var id in resourceIds)
                if (await connection.FirstOrDefaultAsync(
                        "SELECT * FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                        DeviceRows.ReadLearningResource, CancellationToken.None, ("@id", id), ("@owner", owner))
                        .ConfigureAwait(false) is { } resource)
                    resources[id] = resource;
            foreach (var context in contexts)
                if (context.LearningResourceId is { } id && resources.TryGetValue(id, out var resource))
                    context.LearningResource = resource;
        }
        return contexts;
    }

    public async Task<bool> QuizRoundWasScoredAsync(string userId, IEnumerable<string> roundWordIds,
        DateTime runStartedAt, CancellationToken cancellationToken = default)
    {
        var words = roundWordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (string.IsNullOrWhiteSpace(userId) || words.Length == 0)
            return false;
        await using var connection = await _access.OpenAsync(userId, nameof(QuizRoundWasScoredAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return false;
        var since = QuizRoundScoring.AsUtc(runStartedAt) - QuizRoundScoring.ClientClockDrift;
        var parameters = new List<(string, object?)> { ("@owner", userId), ("@activity", QuizRoundScoring.Activity), ("@since", since) };
        var names = new List<string>();
        for (var i = 0; i < words.Length; i++)
        {
            names.Add("@w" + i);
            parameters.Add(("@w" + i, words[i]));
        }
        return await connection.ExistsAsync(
            $"""
            SELECT 1 FROM "VocabularyLearningContext" c
            JOIN "VocabularyProgress" p ON p."Id" = c."VocabularyProgressId"
            WHERE c."Activity" = @activity AND c."LearnedAt" >= @since AND p."UserId" = @owner
                AND p."VocabularyWordId" IN ({string.Join(", ", names)})
            """, cancellationToken, [.. parameters]).ConfigureAwait(false);
    }
}
