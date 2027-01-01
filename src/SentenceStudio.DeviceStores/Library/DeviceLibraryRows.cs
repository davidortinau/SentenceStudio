using System.Text.Json;
using Microsoft.Data.Sqlite;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// The Library's shared SQL pieces on the device database: what a word and a resource are written
/// as, and the sync fields each write queues (docs/sync-contract.md, change kinds for words and
/// resources). Owner, id and time columns the server sets are not sent.
/// </summary>
internal static class DeviceLibraryRows
{
    /// <summary>The word's columns a device sends: everything but the ID, owner and times the server sets.</summary>
    internal static IReadOnlyList<(string Column, object? Value)> WordFields(VocabularyWord word) =>
    [
        ("NativeLanguageTerm", word.NativeLanguageTerm), ("TargetLanguageTerm", word.TargetLanguageTerm),
        ("Lemma", word.Lemma), ("Language", word.Language), ("Tags", word.Tags),
        ("MnemonicText", word.MnemonicText), ("MnemonicImageUri", word.MnemonicImageUri),
        ("AudioPronunciationUri", word.AudioPronunciationUri), ("LexicalUnitType", word.LexicalUnitType),
        ("PartOfSpeech", word.PartOfSpeech is { } part ? VocabularyPartOfSpeechTokens.ToToken(part) : null),
    ];

    internal static Task InsertWordAsync(SqliteConnection connection, SqliteTransaction transaction,
        VocabularyWord word, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "NativeLanguageTerm", "TargetLanguageTerm",
                "Lemma", "Language", "Tags", "MnemonicText", "MnemonicImageUri", "AudioPronunciationUri",
                "LexicalUnitType", "PartOfSpeech", "UserProfileId")
            VALUES (@id, @created, @updated, @native, @target, @lemma, @language, @tags, @mnemonic, @image, @audio,
                @type, @part, @owner)
            """, cancellationToken,
            ("@id", word.Id), ("@created", word.CreatedAt), ("@updated", word.UpdatedAt),
            ("@native", word.NativeLanguageTerm), ("@target", word.TargetLanguageTerm), ("@lemma", word.Lemma),
            ("@language", word.Language), ("@tags", word.Tags), ("@mnemonic", word.MnemonicText),
            ("@image", word.MnemonicImageUri), ("@audio", word.AudioPronunciationUri),
            ("@type", word.LexicalUnitType),
            ("@part", word.PartOfSpeech is { } part ? VocabularyPartOfSpeechTokens.ToToken(part) : null),
            ("@owner", word.UserProfileId));

    /// <summary>Links a word to a resource under the ID every client gives that pair, once.</summary>
    internal static Task LinkAsync(SqliteConnection connection, SqliteTransaction transaction,
        string resourceId, string wordId, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            """
            INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId")
            SELECT @id, @resource, @word
            WHERE NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping"
                              WHERE "ResourceId" = @resource AND "VocabularyWordId" = @word)
            """, cancellationToken,
            ("@id", SentenceStudio.Services.SyncIds.ResourceLink(resourceId, wordId)),
            ("@resource", resourceId), ("@word", wordId));

    internal static Task InsertResourceAsync(SqliteConnection connection, SqliteTransaction transaction,
        LearningResource resource, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(transaction,
            """
            INSERT INTO "LearningResource" ("Id", "SkillID", "IsSmartResource", "CreatedAt", "UpdatedAt",
                "UserProfileId", "Title", "Description", "MediaType", "MediaUrl", "Transcript", "Translation",
                "Language", "Tags", "SourceKind")
            VALUES (@id, @skill, 0, @created, @updated, @owner, @title, @description, @mediaType, @mediaUrl,
                @transcript, @translation, @language, @tags, @source)
            """, cancellationToken,
            ("@id", resource.Id), ("@skill", resource.SkillID), ("@created", resource.CreatedAt),
            ("@updated", resource.UpdatedAt), ("@owner", resource.UserProfileId), ("@title", resource.Title),
            ("@description", resource.Description), ("@mediaType", resource.MediaType),
            ("@mediaUrl", resource.MediaUrl), ("@transcript", resource.Transcript),
            ("@translation", resource.Translation), ("@language", resource.Language),
            ("@tags", resource.Tags), ("@source", WordSources.Known(resource.SourceKind)));

    /// <summary>
    /// The resource's columns a device sends. Its source goes only when it has one: a server from before
    /// the column refuses a change that names it, and a refused new resource is removed from the device.
    /// </summary>
    internal static IReadOnlyList<(string Column, object? Value)> NewResourceFields(LearningResource resource) =>
        WordSources.Known(resource.SourceKind) is { } source
            ? [.. ResourceFields(resource), ("SourceKind", source)] : ResourceFields(resource);

    internal static IReadOnlyList<(string Column, object? Value)> ResourceFields(LearningResource resource) =>
    [
        ("Title", resource.Title), ("Description", resource.Description), ("Tags", resource.Tags),
        ("MediaType", resource.MediaType), ("MediaUrl", resource.MediaUrl), ("Transcript", resource.Transcript),
        ("Translation", resource.Translation), ("Language", resource.Language),
        ("SkillID", resource.SkillID), ("UpdatedAt", resource.UpdatedAt),
    ];

    /// <summary>
    /// An edit from a resource's form: the fields changed in it, in the learner's row and queued. Nothing
    /// without one. False when the row is not there or <paramref name="only"/> leaves it out.
    /// </summary>
    /// <param name="only">A further condition on the row, with its arguments.</param>
    internal static async Task<bool> UpdateResourceAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string resourceId, IReadOnlyList<(string Column, string? Value)> changes, DateTime at,
        CancellationToken cancellationToken, string? only = null, (string, object?)[]? args = null)
    {
        if (changes.Count == 0)
            return true;
        var sets = string.Concat(changes.Select((field, index) => $"\"{field.Column}\" = @set{index}, "));
        if (await connection.ExecuteAsync(transaction,
                $"UPDATE \"LearningResource\" SET {sets}\"UpdatedAt\" = @now WHERE \"Id\" = @id AND \"UserProfileId\" = @owner{only}",
                cancellationToken, [("@now", at), ("@id", resourceId), ("@owner", owner),
                    .. changes.Select((field, index) => ($"@set{index}", (object?)field.Value)), .. args ?? []]).ConfigureAwait(false) == 0)
            return false;
        await QueueEditAsync(connection, transaction, owner, resourceId, changes, at, harvest: false, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Queues an edit of a stored resource together with its edits not sent yet, as one. The server takes or
    /// refuses an edit whole by its time, so an earlier one on its own could lose to a change made elsewhere
    /// in between, and its fields with it. Called once the device's row has the edit. One a push is sending now is sent again with this one.
    /// </summary>
    /// <param name="harvest">"Harvest transcript", not the resource's form (<see cref="SyncRowUpsert.Form"/>).</param>
    internal static async Task QueueEditAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string resourceId, IReadOnlyList<(string Column, string? Value)> changes, DateTime at, bool harvest,
        CancellationToken cancellationToken)
    {
        var fields = new Dictionary<string, string?>(StringComparer.Ordinal);
        var typeHarvested = harvest;
        var (harvested, chosen) = (harvest, !harvest && changes.Any(SaysSource));
        foreach (var (seq, data, queuedAt) in await connection.QueryAsync(transaction,
                     "SELECT \"Seq\", \"Data\", \"At\" FROM \"_sync_outbox\" WHERE \"OwnerId\" = @owner AND \"Kind\" = @kind AND \"TableName\" = 'LearningResource' AND \"RowId\" = @id ORDER BY \"Seq\"",
                     r => (r.Long("Seq"), r.Str("Data"), r.Time("At")), cancellationToken, ("@owner", owner), ("@kind", SyncChangeKinds.RowUpsert), ("@id", resourceId))
                     .ConfigureAwait(false))
        {
            using var unsent = JsonDocument.Parse(data);
            var sent = unsent.RootElement.GetProperty("fields");
            if (sent.TryGetProperty("MediaType", out _))
                typeHarvested = !(unsent.RootElement.TryGetProperty("form", out var form) ? form.GetBoolean() : sent.TryGetProperty("Title", out _));
            foreach (var field in sent.EnumerateObject().Where(field => field.Name != "UpdatedAt"))
                fields[field.Name] = field.Value.GetString();
            (harvested, chosen) = (harvested || typeHarvested, chosen || fields.ContainsKey("SourceKind") || fields.ContainsKey("MediaType") && !typeHarvested);
            // The device's clock may have been set back since.
            at = queuedAt > at ? queuedAt : at;
            await connection.ExecuteAsync(transaction, "DELETE FROM \"_sync_outbox\" WHERE \"Seq\" = @seq", cancellationToken,
                ("@seq", seq)).ConfigureAwait(false);
        }
        // The last edit that set the type says whether it is a harvest's.
        if (changes.Any(field => field.Column == "MediaType"))
            typeHarvested = harvest;
        foreach (var (column, value) in changes)
            fields[column] = value;
        // The server works out a harvest's source from its own row, which never had a type or source chosen here
        // around it. The device's row did, so its source goes with them.
        if (harvested && chosen)
            fields["SourceKind"] = WordSources.Known(await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"SourceKind\" FROM \"LearningResource\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                r => r.StrOrNull("SourceKind"), cancellationToken, ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false));
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearningResource", resourceId,
            [.. fields.Select(field => (field.Key, (object?)field.Value)), ("UpdatedAt", at)], at, cancellationToken, form: !typeHarvested)
            .ConfigureAwait(false);
    }

    private static bool SaysSource((string Column, string? Value) field) => field.Column is "MediaType" or "SourceKind";

    /// <summary>The learner's own words with the lower-case target term, for the "is it already here" checks.</summary>
    internal static Task<List<(string Id, string? Term)>> WordTermsAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, CancellationToken cancellationToken) =>
        connection.QueryAsync(transaction,
            "SELECT \"Id\", \"TargetLanguageTerm\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner",
            r => (r.Str("Id"), r.StrOrNull("TargetLanguageTerm")), cancellationToken, ("@owner", owner));
}
