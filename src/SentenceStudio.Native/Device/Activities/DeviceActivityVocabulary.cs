using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeActivityVocabulary"/> in plain SQL on the owner's device database. The two
/// term lookups read only the owner's words. "Remember this word" (Reading) makes the owner's word
/// when they have none with that term and links it to their resource, through the Library's
/// <see cref="DeviceResourceStore.CreateVocabularyAsync"/> (<c>vocabulary.create</c> or
/// <c>resource.link</c>). A write names the signed-in learner or is refused.
/// </summary>
public sealed class DeviceActivityVocabulary(
    DeviceDatabases databases, IUserScopeProvider scope, DeviceResourceStore resources,
    ILogger<DeviceActivityVocabulary> logger) : INativeActivityVocabulary
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string owner)
    {
        var resolved = _access.Resolve(owner);
        await using var connection = await _access.OpenAsync(resolved, nameof(GetWordByNativeTermAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            """
            SELECT * FROM "VocabularyWord"
            WHERE "UserProfileId" = @owner AND "NativeLanguageTerm" = @term
            ORDER BY "Id" LIMIT 1
            """, DeviceRows.ReadVocabularyWord, default, ("@owner", resolved), ("@term", nativeTerm))
            .ConfigureAwait(false);
    }

    public async Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string owner)
    {
        var resolved = _access.Resolve(owner);
        var term = targetTerm?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return null;
        await using var connection = await _access.OpenAsync(resolved, nameof(GetWordByTargetTermAsync), default)
            .ConfigureAwait(false);
        if (connection is null)
            return null;
        // The owner's words with the term; one a resource of theirs links comes first.
        return await connection.FirstOrDefaultAsync(
            """
            SELECT w.* FROM "VocabularyWord" w
            WHERE w."UserProfileId" = @owner AND w."TargetLanguageTerm" = @term
            ORDER BY EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m
                             JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                             WHERE m."VocabularyWordId" = w."Id" AND r."UserProfileId" = @owner) DESC,
                     w."Id"
            LIMIT 1
            """, DeviceRows.ReadVocabularyWord, default, ("@owner", resolved), ("@term", term))
            .ConfigureAwait(false);
    }

    public async Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string owner,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || owner != _access.ActiveOwner)
        {
            logger.LogWarning("CreateAndAttachOwnedVocabularyAsync refused an absent or inactive owner.");
            return ResourceVocabularyWriteStatus.NotFoundOrForbidden;
        }
        if (word is null || string.IsNullOrWhiteSpace(word.TargetLanguageTerm) || string.IsNullOrWhiteSpace(resourceId)
            || language is not null && (string.IsNullOrWhiteSpace(language)
                || language.Equals("Other", StringComparison.OrdinalIgnoreCase)))
            return ResourceVocabularyWriteStatus.Invalid;
        // One implementation of "add a word to a resource" on the device: the Library's, which the
        // lookup screen's Add to vocabulary also uses.
        var result = await resources.CreateVocabularyAsync(owner, resourceId,
            new NativeResourceVocabularyRow(string.Empty, word.TargetLanguageTerm, word.NativeLanguageTerm ?? string.Empty,
                word.LexicalUnitType, word.Tags, language, word.Lemma, word.PartOfSpeech),
            language, cancellationToken).ConfigureAwait(false);
        if (result == NativeResourceMutationResult.Success)
            await TakeStoredIdentityAsync(word, owner, language, cancellationToken).ConfigureAwait(false);
        return result switch
        {
            NativeResourceMutationResult.Success => ResourceVocabularyWriteStatus.Success,
            NativeResourceMutationResult.AlreadyPresent => ResourceVocabularyWriteStatus.AlreadyPresent,
            NativeResourceMutationResult.SmartReadOnly => ResourceVocabularyWriteStatus.SmartReadOnly,
            NativeResourceMutationResult.Invalid => ResourceVocabularyWriteStatus.Invalid,
            _ => ResourceVocabularyWriteStatus.NotFoundOrForbidden,
        };
    }

    // The caller's word takes the stored row's identity, as the EF repository leaves it: the word the
    // Library reused or made, found by the same owner, term and language rule it used.
    private async Task TakeStoredIdentityAsync(VocabularyWord word, string owner, string? language,
        CancellationToken cancellationToken)
    {
        var term = word.TargetLanguageTerm.Trim();
        await using var connection = await _access.OpenAsync(owner, nameof(CreateAndAttachOwnedVocabularyAsync),
            cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return;
        var id = await connection.FirstOrDefaultAsync(
            """
            SELECT "Id" FROM "VocabularyWord"
            WHERE "UserProfileId" = @owner AND "TargetLanguageTerm" = @term AND "Language" IS @language
            ORDER BY "Id" LIMIT 1
            """, r => r.Str("Id"), cancellationToken, ("@owner", owner), ("@term", term), ("@language", language))
            .ConfigureAwait(false);
        if (id is null)
            return;
        word.Id = id;
        word.UserProfileId = owner;
        word.TargetLanguageTerm = term;
        word.NativeLanguageTerm = word.NativeLanguageTerm?.Trim() ?? string.Empty;
        word.Language = language;
    }
}
