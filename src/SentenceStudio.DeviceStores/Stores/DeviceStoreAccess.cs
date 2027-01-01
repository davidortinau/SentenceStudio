using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// How the device stores find their owner and their owner's database: an explicit owner, else the
/// active owner of the user scope (what the EF repositories read as ActiveUserId). No owner, one
/// that is not a profile ID, or one other than the signed-in learner is logged and reads nothing.
/// </summary>
internal sealed class DeviceStoreAccess(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger logger)
{
    public ILogger Logger => logger;

    public string ActiveOwner => scope.TryGetUserProfileId(out var id) ? id : string.Empty;

    public string Resolve(string? owner) => !string.IsNullOrEmpty(owner) ? owner : ActiveOwner;

    /// <summary>A read connection to the owner's database; null, logged, when there is no usable owner.</summary>
    public async Task<SqliteConnection?> OpenAsync(string? owner, string operation, CancellationToken cancellationToken)
    {
        if (!Usable(owner, operation))
            return null;
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        return await database.OpenAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The owner's database for a write; null, logged, when there is no usable owner.</summary>
    public async Task<DeviceDatabase?> DatabaseAsync(string? owner, string operation, CancellationToken cancellationToken)
    {
        if (!Usable(owner, operation))
            return null;
        return await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
    }

    // Another learner than the one signed in is refused; with nobody signed in (the sign-in
    // bootstrap preparing the new owner's database) the explicit owner is used.
    private bool Usable([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? owner, string operation)
    {
        if (string.IsNullOrWhiteSpace(owner) || !Guid.TryParse(owner, out _))
        {
            logger.LogWarning("{Operation} called without an active user: nothing was done.", operation);
            return false;
        }
        var active = ActiveOwner;
        if (active.Length > 0 && !string.Equals(owner, active, StringComparison.Ordinal))
        {
            logger.LogWarning("{Operation} called for another learner than the signed-in one: nothing was done.", operation);
            return false;
        }
        return true;
    }

    /// <summary>The owner's target language (<c>TargetLanguageQueries.ForOwnerAsync</c>): trimmed, null when none.</summary>
    public static async Task<string?> TargetLanguageAsync(
        SqliteConnection connection, string owner, CancellationToken cancellationToken)
    {
        var language = await connection.FirstOrDefaultAsync(
            "SELECT \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
            reader => reader.StrOrNull("TargetLanguage"), cancellationToken, ("@owner", owner))
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(language) ? null : language.Trim();
    }

    /// <summary>The lower-cased key the language filters compare with; null for no language (no filter).</summary>
    public static string? LanguageKey(string? language) =>
        string.IsNullOrWhiteSpace(language) ? null : language.Trim().ToLowerInvariant();

    /// <summary>
    /// SQL for <c>TargetLanguageScope.InLanguage</c> on a word aliased <paramref name="word"/>, with
    /// <c>@key</c>: its own language, or when it has none a resource of its owner (not a smart
    /// list) in that language. True for every word when <c>@key</c> is null.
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

    /// <summary>
    /// SQL for a word the learner has met, aliased <paramref name="word"/> (<c>@owner</c> and
    /// <c>@key</c> bound): their own word in the language, in a resource or not. The same rule as
    /// <c>VocabularyWordOwnership.MetBy</c> on the server.
    /// </summary>
    public static string MetWord(string word) =>
        $"{word}.\"UserProfileId\" = @owner AND {WordInLanguage(word)}";
}
