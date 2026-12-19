using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeLookupRecorder"/> on the device, with <c>VocabularyLookupRepository.RecordAsync</c>'s
/// rules: a repeat of the same text (learner, language, direction; <c>SyncIds.VocabularyLookup</c>)
/// updates its row with the latest translation, activity, resource and time, and the earlier
/// <c>FirstLookedUpAt</c> is kept; a resource that is not the learner's is not stored; an unknown
/// direction is not recorded. The row and its <c>row.upsert</c> (ordered by <c>LastLookedUpAt</c>)
/// are written in one transaction. Only the signed-in learner can record.
/// </summary>
public sealed class DeviceLookupRecorder(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceLookupRecorder> logger,
    TimeProvider? clock = null) : INativeLookupRecorder
{
    private const string Table = "VocabularyLookup";
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<VocabularyLookupRecordStatus> RecordAsync(
        string owner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var text = entry.Text?.Trim() ?? string.Empty;
        var translation = entry.Translation?.Trim() ?? string.Empty;
        if (SyncIds.NormalizeLookupText(text).Length == 0 || translation.Length == 0
            || string.IsNullOrWhiteSpace(entry.Activity))
            return VocabularyLookupRecordStatus.Invalid;
        if (string.IsNullOrWhiteSpace(owner) || owner != _access.ActiveOwner)
        {
            logger.LogWarning("A lookup was refused: the caller's learner is not the signed-in one.");
            return VocabularyLookupRecordStatus.Refused;
        }
        var database = await _access.DatabaseAsync(owner, nameof(RecordAsync), cancellationToken).ConfigureAwait(false);
        if (database is null)
            return VocabularyLookupRecordStatus.Refused;

        return await database.WriteAsync(async (connection, transaction) =>
        {
            string? resourceId = null;
            string? resourceLanguage = null;
            if (!string.IsNullOrWhiteSpace(entry.ResourceId))
            {
                var resource = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT \"Id\", \"Language\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    r => new ResourceInfo(r.Str("Id"), r.StrOrNull("Language")), cancellationToken,
                    ("@id", entry.ResourceId), ("@owner", owner)).ConfigureAwait(false);
                if (resource is null)
                    logger.LogWarning("A lookup named a resource that is not the learner's; it is recorded without one.");
                resourceId = resource?.Id;
                resourceLanguage = resource?.Language;
            }
            var profile = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"TargetLanguage\", \"NativeLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                r => new ProfileInfo(r.StrOrNull("TargetLanguage"), r.StrOrNull("NativeLanguage")),
                cancellationToken, ("@owner", owner)).ConfigureAwait(false);
            if (VocabularyLookupRepository.DirectionFor(entry.Origin, profile?.Native, text, translation) is not { } direction)
            {
                logger.LogWarning(
                    "A lookup was not recorded: its direction is unknown ({Origin}; the native language is not English, or the translation repeats the text).",
                    entry.Origin);
                return VocabularyLookupRecordStatus.DirectionUnknown;
            }
            var language = (FirstText(entry.Language, resourceLanguage, profile?.Target) ?? string.Empty).Trim();
            var id = SyncIds.VocabularyLookup(owner, language, direction, text);
            var now = _clock.GetUtcNow().UtcDateTime;

            var existing = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"UserProfileId\" AS \"Owner\", \"FirstLookedUpAt\" AS \"First\", \"LastLookedUpAt\" AS \"Last\" "
                + "FROM \"VocabularyLookup\" WHERE \"Id\" = @id",
                r => new StoredLookup(r.Str("Owner"), r.Time("First"), r.Time("Last")), cancellationToken,
                ("@id", id)).ConfigureAwait(false);
            if (existing is not null && existing.Owner != owner)
            {
                logger.LogWarning("A lookup row ID belongs to another learner; nothing was written.");
                return VocabularyLookupRecordStatus.Refused;
            }

            List<(string Column, object? Value)> fields;
            if (existing is null)
            {
                fields =
                [
                    ("Text", text), ("Translation", translation), ("Language", language),
                    ("Direction", direction.ToString()), ("Activity", entry.Activity), ("ResourceId", resourceId),
                    ("FirstLookedUpAt", now), ("LastLookedUpAt", now),
                ];
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "VocabularyLookup" ("Id", "UserProfileId", "Text", "Translation", "Language", "Direction",
                        "Activity", "ResourceId", "FirstLookedUpAt", "LastLookedUpAt")
                    VALUES (@id, @owner, @text, @translation, @language, @direction, @activity, @resource, @now, @now)
                    """, cancellationToken,
                    ("@id", id), ("@owner", owner), ("@text", text), ("@translation", translation),
                    ("@language", language), ("@direction", direction.ToString()), ("@activity", entry.Activity),
                    ("@resource", resourceId), ("@now", now)).ConfigureAwait(false);
            }
            else
            {
                // A clock that went back never moves the last lookup earlier.
                var last = now > existing.Last ? now : existing.Last;
                var first = now < existing.First ? now : existing.First;
                fields =
                [
                    ("Text", text), ("Translation", translation), ("Activity", entry.Activity),
                    ("ResourceId", resourceId), ("FirstLookedUpAt", first), ("LastLookedUpAt", last),
                ];
                await connection.ExecuteAsync(transaction,
                    """
                    UPDATE "VocabularyLookup" SET "Text" = @text, "Translation" = @translation, "Activity" = @activity,
                        "ResourceId" = @resource, "FirstLookedUpAt" = @first, "LastLookedUpAt" = @last
                    WHERE "Id" = @id AND "UserProfileId" = @owner
                    """, cancellationToken,
                    ("@id", id), ("@owner", owner), ("@text", text), ("@translation", translation),
                    ("@activity", entry.Activity), ("@resource", resourceId), ("@first", first), ("@last", last))
                    .ConfigureAwait(false);
            }
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, Table, id, fields, now, cancellationToken)
                .ConfigureAwait(false);
            return VocabularyLookupRecordStatus.Recorded;
        }, cancellationToken).ConfigureAwait(false);
    }

    private sealed record ResourceInfo(string Id, string? Language);

    private sealed record ProfileInfo(string? Target, string? Native);

    private sealed record StoredLookup(string Owner, DateTime First, DateTime Last);

    private static string? FirstText(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
