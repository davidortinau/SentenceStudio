using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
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

    /// <summary>The learner's own words with the lower-case target term, for the "is it already here" checks.</summary>
    internal static Task<List<(string Id, string? Term)>> WordTermsAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, CancellationToken cancellationToken) =>
        connection.QueryAsync(transaction,
            "SELECT \"Id\", \"TargetLanguageTerm\" FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner",
            r => (r.Str("Id"), r.StrOrNull("TargetLanguageTerm")), cancellationToken, ("@owner", owner));
}
