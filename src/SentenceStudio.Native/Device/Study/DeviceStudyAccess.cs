using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Study;

/// <summary>
/// The owner's device database for the Study queries and the activity sessions. An absent or
/// unusable owner is logged and reads nothing, writes nothing.
/// </summary>
internal sealed class DeviceStudyAccess(DeviceDatabases databases, ILogger logger)
{
    public ILogger Logger => logger;

    public static bool IsUsable(string? owner) => !string.IsNullOrWhiteSpace(owner) && Guid.TryParse(owner, out _);

    public async Task<SqliteConnection?> OpenAsync(string? owner, string operation, CancellationToken cancellationToken)
    {
        if (!IsUsable(owner))
        {
            logger.LogWarning("{Operation} called without an active user: nothing was read.", operation);
            return null;
        }
        var database = await databases.ForOwnerAsync(owner!, cancellationToken).ConfigureAwait(false);
        return await database.OpenAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DeviceDatabase?> DatabaseAsync(string? owner, string operation, CancellationToken cancellationToken)
    {
        if (!IsUsable(owner))
        {
            logger.LogWarning("{Operation} called without an active user: nothing was written.", operation);
            return null;
        }
        return await databases.ForOwnerAsync(owner!, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The owner's target language, trimmed; null when none (<c>TargetLanguageQueries.ForOwnerAsync</c>).</summary>
    public static async Task<string?> TargetLanguageAsync(
        SqliteConnection connection, string owner, CancellationToken cancellationToken)
    {
        var language = await connection.FirstOrDefaultAsync(
            "SELECT \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            reader => reader.StrOrNull("TargetLanguage"), cancellationToken, ("@owner", owner))
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(language) ? null : language.Trim();
    }

    public static string? LanguageKey(string? language) =>
        string.IsNullOrWhiteSpace(language) ? null : language.Trim().ToLowerInvariant();

    /// <summary>
    /// <c>TargetLanguageScope.InLanguage</c> for a word aliased <paramref name="word"/>, with
    /// <c>@key</c>: its own language, else a resource of its owner (not a smart list) in it.
    /// </summary>
    public static string WordInLanguage(string word) => $"""
        (@key IS NULL OR lower(trim({word}."Language")) = @key
          OR (({word}."Language" IS NULL OR trim({word}."Language") = '')
              AND EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" lm
                          JOIN "LearningResource" lr ON lr."Id" = lm."ResourceId"
                          WHERE lm."VocabularyWordId" = {word}."Id" AND lr."IsSmartResource" = 0
                            AND lr."UserProfileId" = {word}."UserProfileId"
                            AND lower(trim(lr."Language")) = @key)))
        """;
}
