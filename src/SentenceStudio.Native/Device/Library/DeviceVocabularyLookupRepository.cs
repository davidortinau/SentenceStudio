using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// The learner's lookup history on the device database. It is the shared repository's own
/// surface (the Reading and Writing activities and the Recent lookups screen already call it),
/// so registering it in place of the EF one moves every caller at once. A lookup is one row per
/// text, language and direction under <see cref="SyncIds.VocabularyLookup"/>, queued as a
/// <c>row.upsert</c> of <c>VocabularyLookup</c>; the server keeps the earlier FirstLookedUpAt.
/// Every read and write acts for the active owner and only when that is the owner the caller expects.
/// </summary>
public sealed class DeviceVocabularyLookupRepository(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    DeviceResourceStore resources,
    ILogger<VocabularyLookupRepository> logger,
    TimeProvider? clock = null) : VocabularyLookupRepository(null!, logger, null, clock)
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private string? Owner(string expectedOwner, string operation)
    {
        var active = _access.ActiveOwner;
        if (string.IsNullOrWhiteSpace(active) || string.IsNullOrWhiteSpace(expectedOwner)
            || !string.Equals(active, expectedOwner, StringComparison.Ordinal))
        {
            logger.LogWarning("DeviceVocabularyLookupRepository.{Operation} refused: the caller's learner is not the active one.",
                operation);
            return null;
        }
        return active;
    }

    public override async Task<VocabularyLookupRecordStatus> RecordAsync(
        string expectedOwner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var text = entry.Text?.Trim() ?? string.Empty;
        var translation = entry.Translation?.Trim() ?? string.Empty;
        if (SyncIds.NormalizeLookupText(text).Length == 0 || translation.Length == 0
            || string.IsNullOrWhiteSpace(entry.Activity))
            return VocabularyLookupRecordStatus.Invalid;
        if (Owner(expectedOwner, nameof(RecordAsync)) is not { } owner)
            return VocabularyLookupRecordStatus.Refused;
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        return await database.WriteAsync(async (connection, transaction) =>
        {
            string? resourceId = null, resourceLanguage = null;
            if (!string.IsNullOrWhiteSpace(entry.ResourceId))
            {
                var resource = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT \"Id\", \"Language\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    r => (Id: r.Str("Id"), Language: r.StrOrNull("Language")), cancellationToken,
                    ("@id", entry.ResourceId), ("@owner", owner)).ConfigureAwait(false);
                if (resource.Id is null)
                    logger.LogWarning("A lookup named a resource that is not the learner's; it is recorded without one.");
                resourceId = resource.Id;
                resourceLanguage = resource.Language;
            }
            var profile = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"TargetLanguage\", \"NativeLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                r => (Target: r.StrOrNull("TargetLanguage"), Native: r.StrOrNull("NativeLanguage")), cancellationToken,
                ("@owner", owner)).ConfigureAwait(false);
            if (DirectionFor(entry.Origin, profile.Native, text, translation) is not { } direction)
            {
                logger.LogWarning("A lookup was not recorded: its direction is unknown ({Origin}).", entry.Origin);
                return VocabularyLookupRecordStatus.DirectionUnknown;
            }
            var language = (new[] { entry.Language, resourceLanguage, profile.Target }
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty).Trim();
            var id = SyncIds.VocabularyLookup(owner, language, direction, text);
            var now = _clock.GetUtcNow().UtcDateTime;

            var existing = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"UserProfileId\", \"FirstLookedUpAt\", \"LastLookedUpAt\" FROM \"VocabularyLookup\" WHERE \"Id\" = @id",
                r => (Owner: r.Str("UserProfileId"), First: r.Time("FirstLookedUpAt"), Last: r.Time("LastLookedUpAt"), Found: true),
                cancellationToken, ("@id", id)).ConfigureAwait(false);
            if (existing.Found && existing.Owner != owner)
            {
                logger.LogWarning("A lookup row ID belongs to another learner; nothing was written.");
                return VocabularyLookupRecordStatus.Refused;
            }
            // A clock that went back never moves the last lookup earlier.
            var first = existing.Found ? (now < existing.First ? now : existing.First) : now;
            var last = existing.Found && existing.Last > now ? existing.Last : now;
            if (existing.Found)
                await connection.ExecuteAsync(transaction,
                    """
                    UPDATE "VocabularyLookup" SET "Text" = @text, "Translation" = @translation, "Activity" = @activity,
                        "ResourceId" = @resource, "FirstLookedUpAt" = @first, "LastLookedUpAt" = @last
                    WHERE "Id" = @id AND "UserProfileId" = @owner
                    """, cancellationToken, ("@text", text), ("@translation", translation), ("@activity", entry.Activity),
                    ("@resource", resourceId), ("@first", first), ("@last", last), ("@id", id), ("@owner", owner))
                    .ConfigureAwait(false);
            else
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "VocabularyLookup" ("Id", "UserProfileId", "Text", "Translation", "Language", "Direction",
                        "Activity", "ResourceId", "FirstLookedUpAt", "LastLookedUpAt")
                    VALUES (@id, @owner, @text, @translation, @language, @direction, @activity, @resource, @first, @last)
                    """, cancellationToken, ("@id", id), ("@owner", owner), ("@text", text), ("@translation", translation),
                    ("@language", language), ("@direction", direction.ToString()), ("@activity", entry.Activity),
                    ("@resource", resourceId), ("@first", first), ("@last", last)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "VocabularyLookup", id,
            [
                ("Text", text), ("Translation", translation), ("Language", language), ("Direction", direction.ToString()),
                ("Activity", entry.Activity), ("ResourceId", resourceId), ("FirstLookedUpAt", first),
                ("LastLookedUpAt", last),
            ], last, cancellationToken).ConfigureAwait(false);
            return VocabularyLookupRecordStatus.Recorded;
        }, cancellationToken).ConfigureAwait(false);
    }

    public override async Task<VocabularyLookupPage> GetRecentAsync(
        string expectedOwner, int limit = DefaultLimit, CancellationToken cancellationToken = default)
    {
        if (Owner(expectedOwner, nameof(GetRecentAsync)) is not { } owner)
            return VocabularyLookupPage.Empty;
        var take = Math.Clamp(limit, 1, MaxLimit);
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var lookups = await connection.QueryAsync(
            "SELECT * FROM \"VocabularyLookup\" WHERE \"UserProfileId\" = @owner ORDER BY \"LastLookedUpAt\" DESC, \"Id\" LIMIT @take",
            ReadLookup, cancellationToken, ("@owner", owner), ("@take", take)).ConfigureAwait(false);
        var resourceRows = await connection.QueryAsync(
            """
            SELECT "Id", "Title", "Language", "IsSmartResource" FROM "LearningResource"
            WHERE "UserProfileId" = @owner ORDER BY "UpdatedAt" DESC, "Title"
            """, r => (Id: r.Str("Id"), Title: r.StrOrNull("Title"), Language: r.StrOrNull("Language"),
                Smart: r.Bool("IsSmartResource")), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var titles = resourceRows.ToDictionary(row => row.Id, row => row.Title, StringComparer.Ordinal);
        return new VocabularyLookupPage(
            lookups.Select(lookup => new VocabularyLookupItem(lookup,
                lookup.ResourceId is { } resource && titles.TryGetValue(resource, out var title) ? title : null)).ToArray(),
            resourceRows.Where(row => !row.Smart)
                .Select(row => new VocabularyLookupDestination(row.Id, row.Title ?? string.Empty, row.Language)).ToArray());
    }

    public override async Task<ResourceVocabularyWriteStatus> AddToVocabularyAsync(
        string expectedOwner, string lookupId, string resourceId, CancellationToken cancellationToken = default)
    {
        if (Owner(expectedOwner, nameof(AddToVocabularyAsync)) is not { } owner)
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
        var database = await databases.ForOwnerAsync(owner, cancellationToken).ConfigureAwait(false);
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var lookup = await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"VocabularyLookup\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", ReadLookup,
            cancellationToken, ("@id", lookupId), ("@owner", owner)).ConfigureAwait(false);
        var resource = await connection.FirstOrDefaultAsync(
            "SELECT \"Language\", 1 AS \"Found\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            r => (Language: r.StrOrNull("Language"), Found: true), cancellationToken,
            ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
        if (lookup is null || !resource.Found)
        {
            logger.LogWarning("Add to vocabulary refused a lookup or resource that is not the learner's.");
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
        }
        if (!LanguagesMatch(lookup.Language, resource.Language))
            return ResourceVocabularyWriteStatus.Invalid;
        var added = await resources.CreateVocabularyAsync(owner, resourceId,
            new NativeResourceVocabularyRow(string.Empty, lookup.TargetTerm, lookup.NativeTerm),
            string.IsNullOrWhiteSpace(resource.Language) ? null! : resource.Language, cancellationToken)
            .ConfigureAwait(false);
        return added switch
        {
            NativeResourceMutationResult.Success => ResourceVocabularyWriteStatus.Success,
            NativeResourceMutationResult.AlreadyPresent => ResourceVocabularyWriteStatus.AlreadyPresent,
            NativeResourceMutationResult.SmartReadOnly => ResourceVocabularyWriteStatus.SmartReadOnly,
            NativeResourceMutationResult.Invalid => ResourceVocabularyWriteStatus.Invalid,
            _ => ResourceVocabularyWriteStatus.NotFoundOrForbidden,
        };
    }

    private static VocabularyLookup ReadLookup(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), Text = r.Str("Text"), Translation = r.Str("Translation"),
        Language = r.Str("Language"),
        Direction = Enum.TryParse<VocabularyLookupDirection>(r.Str("Direction"), true, out var direction)
            ? direction : VocabularyLookupDirection.ToNative,
        Activity = r.Str("Activity"), ResourceId = r.StrOrNull("ResourceId"),
        FirstLookedUpAt = r.Time("FirstLookedUpAt"), LastLookedUpAt = r.Time("LastLookedUpAt"),
    };
}
