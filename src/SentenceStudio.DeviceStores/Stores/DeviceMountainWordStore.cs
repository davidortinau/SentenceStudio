using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// <see cref="IMountainWordStore"/> in plain SQL on the learner's device database: four reads however many
/// words there are. What they mean is the shared <see cref="MountainWords"/>.
/// </summary>
public sealed class DeviceMountainWordStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceMountainWordStore> logger) : IMountainWordStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<IReadOnlyList<MountainWord>> GetMountainWordsAsync(
        string userProfileId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(userProfileId, nameof(GetMountainWordsAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, userProfileId, cancellationToken).ConfigureAwait(false));
        var mode = DeviceRows.ReadLearningMode(await connection.FirstOrDefaultAsync(
            """SELECT "LearningMode" FROM "UserProfile" WHERE "Id" = @owner""", reader => reader.StrOrNull("LearningMode"),
            cancellationToken, ("@owner", userProfileId)).ConfigureAwait(false));

        var words = await connection.QueryAsync(
            $"""
            SELECT w."Id", w."TargetLanguageTerm", w."NativeLanguageTerm", w."CreatedAt" FROM "VocabularyWord" w
            WHERE {DeviceStoreAccess.MetWord("w")}
            """,
            reader => new MountainWords.Word(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), DeviceValues.ParseTime(reader.GetString(3))),
            cancellationToken, ("@owner", userProfileId), ("@key", key)).ConfigureAwait(false);
        if (words.Count == 0)
            return [];
        var practice = await connection.QueryAsync(
            """
            SELECT "VocabularyWordId", "VerificationState", "MasteryScore", "ProductionInStreak", "TotalAttempts", "LastPracticedAt"
            FROM "VocabularyProgress" WHERE "UserId" = @owner
            """,
            reader => new MountainWords.Practice(reader.GetString(0), (VerificationStatus)reader.GetInt32(1), (float)reader.GetDouble(2),
                reader.GetInt32(3), reader.GetInt32(4), reader.TimeOrNull("LastPracticedAt")),
            cancellationToken, ("@owner", userProfileId)).ConfigureAwait(false);
        var resources = await connection.QueryAsync(
            """
            SELECT "Id", "SourceKind", "MediaType", "CreatedAt" FROM "LearningResource"
            WHERE "UserProfileId" = @owner AND "IsSmartResource" = 0
            """,
            reader => new WordSources.Resource(reader.Str("Id"), reader.StrOrNull("SourceKind"), reader.StrOrNull("MediaType"),
                false, reader.Time("CreatedAt")),
            cancellationToken, ("@owner", userProfileId)).ConfigureAwait(false);
        var links = await connection.QueryAsync(
            """
            SELECT m."VocabularyWordId", m."ResourceId" FROM "ResourceVocabularyMapping" m
            JOIN "LearningResource" r ON r."Id" = m."ResourceId"
            WHERE r."UserProfileId" = @owner AND r."IsSmartResource" = 0
            """,
            reader => (reader.GetString(0), reader.GetString(1)), cancellationToken, ("@owner", userProfileId)).ConfigureAwait(false);
        return MountainWords.From(words, practice, resources, links, mode);
    }
}
