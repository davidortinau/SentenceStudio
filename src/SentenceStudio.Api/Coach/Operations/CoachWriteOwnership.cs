using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Coach.Operations;

/// <summary>
/// Proves the learner owns a row before any write touches it.
/// </summary>
/// <remarks>
/// <para>
/// Several vocabulary repository methods take no user identifier and perform no ownership check
/// of their own — <c>SaveWordAsync</c>, <c>UpdateVocabularyWordAsync</c>, and
/// <c>DeleteVocabularyWordAsync</c> all act on whatever id they are handed. That is safe for the
/// app, where the caller is the person whose device it is, and unsafe here, where the id can come
/// from a model. Every write handler resolves ownership through this type first.
/// </para>
/// <para>
/// A word reaches a learner's tools through a mapping onto one of their resources, and this type
/// deliberately requires that mapping to exist; changing the word also requires it to be
/// recorded to them (<see cref="FindEditableWordAsync"/>, the one runtime rule). The app's own <c>IsVocabularyWordAvailableToUserAsync</c> also treats a word
/// with no mappings at all as available to everybody, which is reasonable for a local library and
/// wrong for a tool the model can aim: an unmapped word is a word some other learner may be about
/// to map, and letting Sam rewrite it would be a cross-tenant edit that looks like a local one.
/// </para>
/// </remarks>
public sealed class CoachWriteOwnership
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<CoachWriteOwnership> _logger;

    public CoachWriteOwnership(ApplicationDbContext db, ILogger<CoachWriteOwnership>? logger = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _logger = logger ?? NullLogger<CoachWriteOwnership>.Instance;
    }

    /// <summary>
    /// The culture the app shows the learner now (docs/settings-by-language.md), for the text of
    /// a receipt: the app language of the language being studied, its own choice or the one for
    /// all languages. English for no learner or a learner with no profile.
    /// </summary>
    public async Task<CultureInfo> InterfaceCultureAsync(string userProfileId, CancellationToken cancellationToken)
    {
        var overview = await UserProfileRepository
            .GetLanguageSettingsAsync(_db, userProfileId, _logger, cancellationToken)
            .ConfigureAwait(false);
        return CultureInfo.GetCultureInfo(overview?.InterfaceCulture ?? LearnerProfileOptions.DefaultInterfaceCulture);
    }

    /// <summary>Loads a resource the learner owns, or null.</summary>
    public async Task<LearningResource?> FindResourceAsync(
        string userProfileId, string resourceId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userProfileId) || string.IsNullOrWhiteSpace(resourceId))
        {
            return null;
        }

        var resource = await _db.LearningResources
            .FirstOrDefaultAsync(
                r => r.Id == resourceId && r.UserProfileId == userProfileId, cancellationToken)
            .ConfigureAwait(false);
        if (resource is not null)
            resource.Loaded = LearningResourceValues.Of(resource);
        return resource;
    }

    /// <summary>Loads a skill the learner owns, or null.</summary>
    /// <param name="userProfileId">The owner, from the authenticated principal.</param>
    /// <param name="skillId">The skill to load.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <param name="includeArchived">
    /// Whether a skill the learner archived can be returned. False by default, so an archived
    /// skill answers exactly like one that does not exist: an archived skill is one the learner
    /// put away, and a write tool that could still reach it would be editing something they
    /// believe is gone. The one caller that passes true is the undo that restores an archive,
    /// which by definition looks for a row in that state.
    /// </param>
    public Task<SkillProfile?> FindSkillAsync(
        string userProfileId,
        string skillId,
        CancellationToken cancellationToken,
        bool includeArchived = false)
    {
        if (string.IsNullOrWhiteSpace(userProfileId) || string.IsNullOrWhiteSpace(skillId))
        {
            return Task.FromResult<SkillProfile?>(null);
        }

        return _db.SkillProfiles
            .FirstOrDefaultAsync(
                s => s.Id == skillId
                     && s.UserProfileId == userProfileId
                     && (includeArchived || !s.IsArchived),
                cancellationToken);
    }

    /// <summary>
    /// A word the learner may change: one recorded to them (the one ownership
    /// rule). Another learner's word, or one recorded to no one, is not theirs to see, so
    /// it is neither loaded for an edit preview nor overwritten, even when one of their
    /// resources links it.
    /// </summary>
    public Task<VocabularyWord?> FindEditableWordAsync(
        string userProfileId, string wordId, CancellationToken cancellationToken) =>
        FindOwnedWordAsync(userProfileId, wordId, cancellationToken);

    /// <summary>
    /// Loads the learner's own word (recorded to them, the one ownership rule), linked to a
    /// resource or not, for the edit, link, unlink and removal tools. Null for another
    /// learner's word, one recorded to no one, or with no learner.
    /// </summary>
    public async Task<VocabularyWord?> FindOwnedWordAsync(
        string userProfileId, string wordId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userProfileId) || string.IsNullOrWhiteSpace(wordId))
        {
            return null;
        }

        return await _db.VocabularyWords
            .OwnedBy(userProfileId)
            .FirstOrDefaultAsync(w => w.Id == wordId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>True when the learner's resource already carries this word.</summary>
    public Task<bool> IsWordLinkedAsync(
        string resourceId, string wordId, CancellationToken cancellationToken) =>
        _db.ResourceVocabularyMappings
            .AnyAsync(m => m.ResourceId == resourceId && m.VocabularyWordId == wordId, cancellationToken);

    /// <summary>
    /// Whether the learner put the word into another of their resources. A link the server made because the
    /// word is in a text (<see cref="WordPlaceLinks"/>) has no link time, and is not that.
    /// </summary>
    public async Task<bool> IsWordPutElsewhereAsync(
        string userProfileId, string resourceId, string wordId, CancellationToken cancellationToken)
    {
        var others = await _db.ResourceVocabularyMappings.AsNoTracking()
            .Where(m => m.VocabularyWordId == wordId && m.ResourceId != resourceId && _db.LearningResources.Any(
                r => r.Id == m.ResourceId && r.UserProfileId == userProfileId && !r.IsSmartResource))
            .Select(m => m.ResourceId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return others.Count > 0 && (!HiddenRows.Supported(_db)
            || await WordPlaceLinks.AnyMadeByLearnerAsync(_db, wordId, others, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Finds a word the learner already has (recorded to them) with the same target term, so a
    /// repeated "add this word" lands on the existing entry instead of creating a near-duplicate.
    /// Another learner's or no one's word is never reused; a new word is created instead.
    /// </summary>
    public async Task<VocabularyWord?> FindOwnedWordByTermAsync(
        string userProfileId, string targetTerm, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userProfileId) || string.IsNullOrWhiteSpace(targetTerm))
        {
            return null;
        }

        return await _db.VocabularyWords
            .OwnedBy(userProfileId)
            .Where(w => w.TargetLanguageTerm == targetTerm)
            .OrderBy(w => w.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Loads the learner's own profile row, or null.</summary>
    public Task<UserProfile?> FindProfileAsync(string userProfileId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            return Task.FromResult<UserProfile?>(null);
        }

        return _db.UserProfiles.FirstOrDefaultAsync(p => p.Id == userProfileId, cancellationToken);
    }

    /// <summary>Counts how many of the learner's resources carry a word, for removal previews.</summary>
    public Task<int> CountOwnedLinksAsync(
        string userProfileId, string wordId, CancellationToken cancellationToken) =>
        _db.ResourceVocabularyMappings
            .CountAsync(
                m => m.VocabularyWordId == wordId
                     && _db.LearningResources.Any(
                         r => r.Id == m.ResourceId && r.UserProfileId == userProfileId),
                cancellationToken);

    /// <summary>The learner's own resources that carry a word.</summary>
    public async Task<IReadOnlyList<string>> OwnedResourceIdsForWordAsync(
        string userProfileId, string wordId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userProfileId) || string.IsNullOrWhiteSpace(wordId))
        {
            return Array.Empty<string>();
        }

        return await _db.ResourceVocabularyMappings
            .Where(m => m.VocabularyWordId == wordId)
            .Where(m => _db.LearningResources.Any(
                r => r.Id == m.ResourceId && r.UserProfileId == userProfileId))
            .Select(m => m.ResourceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
