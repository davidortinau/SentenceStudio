using SentenceStudio.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Scriban;
using SentenceStudio.Abstractions;
using static SentenceStudio.Data.LearningResourceRules;

namespace SentenceStudio.Data;

public partial class LearningResourceRepository : SentenceStudio.Application.Resources.ILearningResourceQueries,
    SentenceStudio.Data.Stores.ILearningResourceStore, SentenceStudio.Data.Stores.ILearningResourceAppStore
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<LearningResourceRepository> _logger;
    private ISyncService? _syncService;
    private readonly IFileSystemService _fileSystem;
    private readonly SentenceStudio.Abstractions.IPreferencesService? _preferences;

    // Lazily resolved so this repo can be registered on hosts (like the API)
    // that don't wire up the full AiService config section. Only needed by
    // EnsureStarterVocabularyAsync today; plan-generation paths never touch it.
    private AiService? _aiService;
    private AiService AiService => _aiService ??= _serviceProvider.GetService<AiService>()
        ?? throw new InvalidOperationException(
            "AiService is not registered or could not be constructed in this host.");

    public LearningResourceRepository(
        IServiceProvider serviceProvider,
        ILogger<LearningResourceRepository> logger,
        IFileSystemService fileSystem)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _fileSystem = fileSystem;
        if (serviceProvider != null)
        {
            _syncService = serviceProvider.GetService<ISyncService>();
            _preferences = serviceProvider.GetService<SentenceStudio.Abstractions.IPreferencesService>();
        }
    }

    private string ActiveUserId => _preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;

    private string ResolveUserId(string? userProfileId) =>
        !string.IsNullOrEmpty(userProfileId) ? userProfileId : ActiveUserId;

    /// <summary>
    /// Runs <paramref name="work"/> in one transaction, committed when it says so. A retrying
    /// execution strategy (PostgreSQL) runs it again from a clean context.
    /// </summary>
    private static Task<T> InTransactionAsync<T>(ApplicationDbContext db, Func<Task<(bool Commit, T Result)>> work,
        CancellationToken ct = default) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var (commit, result) = await work();
            if (commit)
                await transaction.CommitAsync(ct);
            return result;
        });

    // --- Added for VocabularyService replacement ---
    public async Task<VocabularyWord?> GetWordByNativeTermAsync(
        string nativeTerm, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetWordByNativeTermAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await VocabularyWordOwnership.AvailableTo(db, userId)
            .Where(w => w.NativeLanguageTerm == nativeTerm)
            .OrderBy(w => w.Id)
            .FirstOrDefaultAsync();
    }

    public async Task<VocabularyWord?> GetWordByTargetTermAsync(
        string targetTerm,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetWordByTargetTermAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }

        var normalizedTargetTerm = targetTerm?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedTargetTerm))
            return null;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Only the learner's own words (the one ownership rule); one their resources link first.
        var matchingWords = VocabularyWordOwnership.AvailableTo(db, userId)
            .Where(word => word.TargetLanguageTerm == normalizedTargetTerm);

        var reachable = await matchingWords
            .Where(word => db.ResourceVocabularyMappings
                .Where(mapping => mapping.VocabularyWordId == word.Id)
                .Join(
                    db.LearningResources.Where(resource => resource.UserProfileId == userId),
                    mapping => mapping.ResourceId,
                    resource => resource.Id,
                    (mapping, resource) => mapping.Id)
                .Any())
            .OrderBy(word => word.Id)
            .FirstOrDefaultAsync();
        if (reachable is not null)
            return reachable;

        return await matchingWords
            .OrderBy(word => word.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>The active learner's words: those recorded to them, linked or not.</summary>
    public async Task<List<VocabularyWord>> GetAllVocabularyWordsAsync()
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetAllVocabularyWordsAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyWords.OwnedBy(userId).ToListAsync();
    }

    /// <summary>
    /// Get just the target language terms for a specific language (optimized for AI prompts)
    /// </summary>
    public async Task<List<string>> GetVocabularyTargetTermsByLanguageAsync(string language, int? limit = null)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetVocabularyTargetTermsByLanguageAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<string>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var query = db.VocabularyWords
            .Join(
                db.ResourceVocabularyMappings,
                word => word.Id,
                mapping => mapping.VocabularyWordId,
                (word, mapping) => new { Word = word, Mapping = mapping }
            )
            .Join(
                db.LearningResources,
                wm => wm.Mapping.ResourceId,
                resource => resource.Id,
                (wm, resource) => new { wm.Word, Resource = resource }
            )
            .Where(wr => wr.Resource.Language == language)
            .Where(wr => wr.Resource.UserProfileId == userId)
            .Where(wr => wr.Word.UserProfileId == userId);

        var termsQuery = query
            .Select(wr => wr.Word.TargetLanguageTerm)
            .Distinct();

        if (limit.HasValue)
        {
            termsQuery = termsQuery.Take(limit.Value);
        }

        return await termsQuery.ToListAsync();
    }

    /// <summary>
    /// Saves a word for the learner (<paramref name="userProfileId"/>, else the active one): a new
    /// word is recorded to them, its creator; an existing word is updated only when it is theirs.
    /// Returns -1 (logged) for another learner's or no one's word, with no learner, or on failure.
    /// A new word goes into <paramref name="resourceIds"/> in the same transaction (see the interface).
    /// </summary>
    public async Task<int> SaveWordAsync(VocabularyWord word, string? userProfileId = null,
        IReadOnlyCollection<string>? resourceIds = null)
    {
        var learner = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(learner) || word is null)
        {
            _logger.LogWarning("SaveWordAsync called without an active user — refusing to save to prevent cross-tenant data changes.");
            return -1;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var stored = await db.VocabularyWords.AsNoTracking()
                .Where(w => w.Id == word.Id)
                .Select(w => new { w.UserProfileId })
                .FirstOrDefaultAsync();
            var existsInDb = stored is not null;
            if (existsInDb && !VocabularyWordOwnership.IsLearners(stored!.UserProfileId, learner))
            {
                _logger.LogWarning("Refused saving vocabulary word {WordId}: it is not the learner's.", word.Id);
                return -1;
            }

            if (!existsInDb && resourceIds is not null)
            {
                word.UserProfileId = learner;
                var saved = await InTransactionAsync(db, async () =>
                {
                    var resources = resourceIds.Distinct(StringComparer.Ordinal).ToArray();
                    if (await db.LearningResources.CountAsync(resource => resources.Contains(resource.Id)
                            && resource.UserProfileId == learner && !resource.IsSmartResource) != resources.Length)
                    {
                        _logger.LogWarning("Refused saving a new word into a resource that is not the learner's, or a smart list.");
                        return (false, SentenceStudio.Data.Stores.ILearningResourceAppStore.ResourceGone);
                    }
                    // An attempt that failed left its links on the object, and adding it would store them too.
                    word.ResourceMappings?.Clear();
                    word.LearningResources?.Clear();
                    db.VocabularyWords.Add(word);
                    await db.SaveChangesAsync();
                    db.ResourceVocabularyMappings.AddRange(resources.Select(resource => new ResourceVocabularyMapping
                    {
                        Id = Guid.NewGuid().ToString(), ResourceId = resource, VocabularyWordId = word.Id
                    }));
                    await db.SaveChangesAsync();
                    await MyWordsLinks.EnsureAsync(db, learner, [word.Id], null, CancellationToken.None);
                    return (true, 1);
                });
                if (saved > 0)
                    _syncService?.TriggerSyncAsync().ConfigureAwait(false);
                return saved;
            }

            if (existsInDb)
            {
                // For updates, detach any tracked navigation properties to avoid conflicts
                if (word.LearningResources?.Any() == true)
                {
                    foreach (var resource in word.LearningResources)
                    {
                        db.Entry(resource).State = EntityState.Detached;
                    }
                    word.LearningResources.Clear();
                }

                if (word.ResourceMappings?.Any() == true)
                {
                    foreach (var mapping in word.ResourceMappings)
                    {
                        db.Entry(mapping).State = EntityState.Detached;
                    }
                    word.ResourceMappings.Clear();
                }

                // The stored owner stays (a blank one on this object never overwrites it).
                word.UserProfileId = learner;
                db.VocabularyWords.Update(word);
            }
            else
            {
                // The learner creating a word owns it (and its memory aids).
                word.UserProfileId = learner;
                db.VocabularyWords.Add(word);
            }

            int result = await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving vocabulary word {WordId}", word?.Id);
            return -1;
        }
    }

    public async Task<List<LearningResource>> GetAllResourcesAsync()
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetAllResourcesAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Only the learner's own words of each resource; others stay linked but unseen.
        var query = db.LearningResources
            .Include(r => r.Vocabulary.Where(word => word.UserProfileId == userId));
        var list = await query.Where(r => r.UserProfileId == userId).ToListAsync();
        return OrderResourcesSmartFirst(list);
    }

    /// <summary>
    /// Lightweight query: resources without vocabulary navigation properties.
    /// Supports optional type/language filters pushed to SQL.
    /// </summary>
    /// <param name="filterType">Optional MediaType filter (pass "All" or null to disable).</param>
    /// <param name="filterLanguages">Optional language whitelist.</param>
    /// <param name="userProfileId">
    /// When non-empty, restrict results to resources owned by this profile id.
    /// On multi-user hosts (the API) the caller MUST pass this — falling back
    /// to <c>ActiveUserId</c> from <see cref="SentenceStudio.Abstractions.IPreferencesService"/>
    /// is correct only on single-user devices (MAUI / mobile). When the
    /// preferences service isn't registered (API host) and this argument is
    /// empty, the query would return rows across all users; callers like
    /// <c>DeterministicPlanBuilder</c> must therefore thread the
    /// request-scoped <c>UserProfileId</c> through.
    /// </param>
    public async Task<List<LearningResource>> GetAllResourcesLightweightAsync(
        string filterType = null, List<string> filterLanguages = null, string? userProfileId = null)
    {
        var userId = !string.IsNullOrEmpty(userProfileId) ? userProfileId : ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetAllResourcesLightweightAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        IQueryable<LearningResource> query = db.LearningResources.AsNoTracking()
            .Where(r => r.UserProfileId == userId);

        if (!string.IsNullOrEmpty(filterType) && filterType != "All")
            query = query.Where(r => r.MediaType == filterType);

        if (filterLanguages != null && filterLanguages.Count > 0)
            query = query.Where(r => filterLanguages.Contains(r.Language));

        var list = await query
            .OrderByDescending(r => r.UpdatedAt)
            .ThenByDescending(r => r.CreatedAt)
            .ToListAsync();
        return OrderResourcesSmartFirst(list);
    }

    public async Task<LearningResource?> GetResourceAsync(string resourceId, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetResourceAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // The skip navigation loads only the learner's own words (the one ownership rule): a
        // word another learner owns, or no one owns, stays linked but is not shown or used.
        var resource = await db.LearningResources
            .Include(r => r.Vocabulary.Where(word => word.UserProfileId == userId))
            .Where(r => r.Id == resourceId && r.UserProfileId == userId)
            .FirstOrDefaultAsync();

        if (resource is null)
        {
            _logger.LogWarning("GetResourceAsync refused a missing or unowned resource for the active user.");
        }
        else
        {
            resource.Loaded = LearningResourceValues.Of(resource);
        }

        return resource;
    }

    /// <summary>
    /// Updates only the editable metadata if the original owner-scoped snapshot still matches.
    /// The change log records the row update for a later sync; this does not claim remote success.
    /// </summary>
    public async Task<ResourceMetadataUpdateResult> UpdateResourceMetadataAsync(
        string resourceId,
        string userProfileId,
        ResourceMetadataSnapshot? original,
        string title,
        string? description,
        string? tags,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("UpdateResourceMetadataAsync called without an owner — refusing write to prevent cross-tenant data changes.");
            return ResourceMetadataUpdateResult.NotFoundOrForbidden;
        }

        if (string.IsNullOrWhiteSpace(resourceId) || string.IsNullOrWhiteSpace(title) || original is null)
        {
            _logger.LogWarning("UpdateResourceMetadataAsync refused an invalid resource ID, title, or original snapshot.");
            return ResourceMetadataUpdateResult.ValidationFailed;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (db.Database.IsSqlite() && string.IsNullOrEmpty(original.SqliteUpdatedAtText))
        {
            _logger.LogWarning("UpdateResourceMetadataAsync refused a SQLite snapshot without the stored timestamp.");
            return ResourceMetadataUpdateResult.ValidationFailed;
        }

        var updatedAt = DateTime.UtcNow;
        if (updatedAt <= original.UpdatedAt)
            updatedAt = original.UpdatedAt.AddTicks(10);

        var updated = await MatchOriginalMetadata(db, resourceId, userProfileId, original)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.Title, title)
                .SetProperty(r => r.Description, description)
                .SetProperty(r => r.Tags, tags)
                .SetProperty(r => r.UpdatedAt, updatedAt), cancellationToken);

        if (updated == 1)
            return ResourceMetadataUpdateResult.Success;
        if (updated != 0)
            throw new InvalidOperationException("A resource metadata update affected more than one row.");

        var owned = await db.LearningResources.AsNoTracking()
            .Where(r => r.Id == resourceId && r.UserProfileId == userProfileId)
            .Select(r => new { r.IsSmartResource })
            .SingleOrDefaultAsync(cancellationToken);
        if (owned is null)
        {
            _logger.LogWarning("UpdateResourceMetadataAsync refused a missing or unowned resource.");
            return ResourceMetadataUpdateResult.NotFoundOrForbidden;
        }

        if (owned.IsSmartResource)
        {
            _logger.LogWarning("UpdateResourceMetadataAsync refused a smart resource.");
            return ResourceMetadataUpdateResult.SmartReadOnly;
        }

        return ResourceMetadataUpdateResult.Conflict;
    }

    /// <summary>
    /// Atomically updates all editable scalar fields against the original owned row.
    /// In particular, this never replaces the Vocabulary navigation collection.
    /// </summary>
    public async Task<ResourceMetadataUpdateResult> UpdateResourceContentAsync(
        string resourceId, string userProfileId, ResourceContentSnapshot? original,
        ResourceContentUpdate? content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("UpdateResourceContentAsync refused an absent owner.");
            return ResourceMetadataUpdateResult.NotFoundOrForbidden;
        }

        if (string.IsNullOrWhiteSpace(resourceId) || original is null || content is null
            || string.IsNullOrWhiteSpace(content.Title))
            return ResourceMetadataUpdateResult.ValidationFailed;

        cancellationToken.ThrowIfCancellationRequested();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (db.Database.IsSqlite() && string.IsNullOrEmpty(original.Metadata.SqliteUpdatedAtText))
            return ResourceMetadataUpdateResult.ValidationFailed;

        var updatedAt = DateTime.UtcNow;
        if (updatedAt <= original.Metadata.UpdatedAt)
            updatedAt = original.Metadata.UpdatedAt.AddTicks(10);

        // A My Words list's language is fixed.
        var language = SentenceStudio.Services.MyWords.Is(resourceId) ? original.Language : content.Language;
        var source = SentenceStudio.Services.WordSources.Known(content.SourceKind);
        var updated = await MatchOriginalMetadata(
                db, resourceId, userProfileId, original.Metadata)
            .Where(resource => resource.MediaType == original.MediaType
                && resource.Language == original.Language
                && resource.MediaUrl == original.MediaUrl
                && resource.Transcript == original.Transcript
                && resource.Translation == original.Translation
                && resource.SourceKind == original.SourceKind)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(resource => resource.Title, content.Title)
                .SetProperty(resource => resource.Description, content.Description)
                .SetProperty(resource => resource.Tags, content.Tags)
                .SetProperty(resource => resource.MediaType, content.MediaType)
                .SetProperty(resource => resource.Language, language)
                .SetProperty(resource => resource.MediaUrl, content.MediaUrl)
                .SetProperty(resource => resource.Transcript, content.Transcript)
                .SetProperty(resource => resource.Translation, content.Translation)
                .SetProperty(resource => resource.SourceKind, source)
                .SetProperty(resource => resource.UpdatedAt, updatedAt), cancellationToken);

        if (updated == 1)
        {
            if (content.Transcript != original.Transcript || language != original.Language)
                await WordPlaceLinkInterceptor.TextWrittenAsync(db, userProfileId, resourceId);
            return ResourceMetadataUpdateResult.Success;
        }
        if (updated != 0)
            throw new InvalidOperationException("A resource content update affected more than one row.");

        var owned = await db.LearningResources.AsNoTracking()
            .Where(resource => resource.Id == resourceId
                && resource.UserProfileId == userProfileId)
            .Select(resource => (bool?)resource.IsSmartResource)
            .SingleOrDefaultAsync(cancellationToken);
        if (owned is null)
            return ResourceMetadataUpdateResult.NotFoundOrForbidden;
        return owned.Value
            ? ResourceMetadataUpdateResult.SmartReadOnly
            : ResourceMetadataUpdateResult.Conflict;
    }

    internal static IQueryable<LearningResource> MatchOriginalMetadata(
        ApplicationDbContext db, string resourceId, string userProfileId,
        ResourceMetadataSnapshot original)
    {
        var matches = db.LearningResources.Where(r => r.Id == resourceId
            && r.UserProfileId == userProfileId && !r.IsSmartResource);
        if (db.Database.IsSqlite())
            matches = matches.Where(r => r.UpdatedAt.ToString() == original.SqliteUpdatedAtText);
        else
            matches = matches.Where(r => r.UpdatedAt == original.UpdatedAt);
        matches = original.Title is null
            ? matches.Where(r => r.Title == null)
            : matches.Where(r => r.Title == original.Title);
        matches = original.Description is null
            ? matches.Where(r => r.Description == null)
            : matches.Where(r => r.Description == original.Description);
        matches = original.Tags is null
            ? matches.Where(r => r.Tags == null)
            : matches.Where(r => r.Tags == original.Tags);
        return matches;
    }

    [Obsolete("Pass the original ResourceMetadataSnapshot and handle ResourceMetadataUpdateResult.")]
    public Task<bool> UpdateResourceMetadataAsync(
        string resourceId, string userProfileId, string title,
        string? description, string? tags, CancellationToken cancellationToken = default)
    {
        _logger.LogError("UpdateResourceMetadataAsync refused a metadata write without an original snapshot.");
        throw new InvalidOperationException(
            "Resource metadata updates require an original resource snapshot.");
    }

    /// <summary>
    /// Creates or updates the learner's resource (<paramref name="userProfileId"/>, else the
    /// active one) and links the learner's own words listed in <see cref="LearningResource.Vocabulary"/>.
    /// It never removes a link: a resource loaded or sent without its words keeps them all.
    /// Unlinking goes through <see cref="RemoveVocabularyFromResourceAsync"/> or
    /// <see cref="BulkRemoveWordsFromResourceAsync"/>. Returns the resource ID, or empty when
    /// refused (no learner, another learner's resource, a listed word that is not theirs) or failed.
    /// </summary>
    public async Task<string> SaveResourceAsync(LearningResource resource, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("SaveResourceAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return string.Empty;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Set timestamps
        if (resource.CreatedAt == default)
            resource.CreatedAt = DateTime.UtcNow;

        resource.UpdatedAt = DateTime.UtcNow;
        var form = LearningResourceValues.Of(resource);

        try
        {
            // Capture vocabulary words before they get detached
            var vocabularyWords = resource.Vocabulary?.ToList() ?? new List<VocabularyWord>();
            var vocabularyWordIds = vocabularyWords.Select(v => v.Id).ToList();

            var existingResource = await db.LearningResources
                .Include(r => r.Vocabulary)
                .FirstOrDefaultAsync(r => r.Id == resource.Id && r.UserProfileId == userId);

            if (existingResource is null
                && await db.LearningResources.AnyAsync(r => r.Id == resource.Id))
            {
                _logger.LogWarning("SaveResourceAsync refused an unowned resource.");
                return string.Empty;
            }

            if (vocabularyWordIds.Count > 0
                && !await AreVocabularyWordsAvailableToUserAsync(db, vocabularyWordIds, userId))
            {
                _logger.LogWarning("SaveResourceAsync refused a resource containing missing or unowned vocabulary.");
                return string.Empty;
            }

            resource.UserProfileId = userId;

            if (existingResource != null)
            {
                // Only what the caller changed since it read the resource. A My Words list's language is fixed.
                var changes = form.ChangedFrom(resource.Loaded ?? LearningResourceValues.Of(existingResource))
                    .Where(field => field.Column != nameof(LearningResource.Language)
                        || !SentenceStudio.Services.MyWords.Is(resource.Id)).ToList();
                if (changes.Count > 0)
                {
                    LearningResourceValues.Apply(existingResource, changes);
                    existingResource.UpdatedAt = resource.UpdatedAt;
                }

                // Vocabulary links are only ever added here, never removed. A caller that loaded
                // the resource without its words (the Coach's rename and its undo) sends an empty
                // list, and replacing the links with it unlinked every word of the resource, a
                // delete that synced to every device. Unlinking has its own owner-scoped paths
                // (RemoveVocabularyFromResourceAsync, BulkRemoveWordsFromResourceAsync), which
                // every page uses. Only the learner's own words are linked; a link to a word they
                // cannot see stays exactly as it is.
                var dbVocabularyWords = await db.VocabularyWords.OwnedBy(userId)
                    .Where(v => vocabularyWordIds.Contains(v.Id))
                    .ToListAsync();
                foreach (var word in dbVocabularyWords
                    .Where(word => !existingResource.Vocabulary.Any(linked => linked.Id == word.Id)))
                {
                    existingResource.Vocabulary.Add(word);
                }
            }
            else
            {
                // Clear navigation collection before Add to prevent EF Core
                // from cascade-inserting already-saved VocabularyWord entities
                resource.Vocabulary?.Clear();
                resource.SourceKind = SentenceStudio.Services.WordSources.Known(resource.SourceKind);

                db.LearningResources.Add(resource);
                await db.SaveChangesAsync();

                // Now associate vocabulary words that already exist in the DB
                if (vocabularyWordIds.Any())
                {
                    var dbVocabularyWords = await db.VocabularyWords.OwnedBy(userId)
                        .Where(v => vocabularyWordIds.Contains(v.Id))
                        .ToListAsync();

                    resource.Vocabulary ??= new List<VocabularyWord>();
                    foreach (var word in dbVocabularyWords)
                    {
                        resource.Vocabulary.Add(word);
                    }
                }
            }

            await db.SaveChangesAsync();
            form.Saved(resource, existingResource ?? resource);
            resource.UpdatedAt = existingResource?.UpdatedAt ?? resource.UpdatedAt;

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return resource.Id;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SaveResourceAsync error");
            // UXDivers popup removed - error already logged above
            return string.Empty;
        }
    }

    /// <summary>
    /// Creates a resource and its new vocabulary mappings in one SaveChanges transaction.
    /// The ordinary SaveResourceAsync path only accepts already-persisted, owner-reachable words.
    /// The native heads pass <paramref name="triggerSync"/> false: they sync each owner's
    /// pending writes themselves and never dispatch the ambient sync.
    /// </summary>
    public async Task<ResourceCreationResult> CreateOwnedResourceWithVocabularyAsync(
        LearningResource resource, IReadOnlyList<VocabularyWord> words,
        string userProfileId, CancellationToken cancellationToken = default, bool triggerSync = true)
    {
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            _logger.LogWarning("CreateOwnedResourceWithVocabularyAsync refused an absent owner.");
            return new(ResourceCreationStatus.NotFoundOrForbidden);
        }

        if (resource is null || words is null || resource.IsSmartResource
            || string.IsNullOrWhiteSpace(resource.Id)
            || string.IsNullOrWhiteSpace(resource.Title)
            || resource.Vocabulary.Count != 0 || resource.VocabularyMappings.Count != 0
            || words.Any(word => string.IsNullOrWhiteSpace(word.Id)
                || string.IsNullOrWhiteSpace(word.TargetLanguageTerm))
            || words.Select(word => word.Id).Distinct(StringComparer.Ordinal).Count() != words.Count
            || words.Select(word => word.TargetLanguageTerm!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != words.Count)
            return new(ResourceCreationStatus.Invalid);

        cancellationToken.ThrowIfCancellationRequested();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!await db.UserProfiles.AnyAsync(profile => profile.Id == userProfileId,
                cancellationToken))
            return new(ResourceCreationStatus.NotFoundOrForbidden);

        var ids = words.Select(word => word.Id).ToArray();
        if (await db.LearningResources.AnyAsync(row => row.Id == resource.Id, cancellationToken)
            || ids.Length != 0 && await db.VocabularyWords.AnyAsync(
                word => ids.Contains(word.Id), cancellationToken))
            return new(ResourceCreationStatus.AlreadyExists);
        if (resource.Tags?.Contains("starter", StringComparison.OrdinalIgnoreCase) == true
            && await db.LearningResources.AnyAsync(row => row.UserProfileId == userProfileId
                && row.Language == resource.Language
                && row.Tags != null && row.Tags.Contains("starter"), cancellationToken))
            return new(ResourceCreationStatus.AlreadyExists);

        var now = DateTime.UtcNow;
        resource.UserProfileId = userProfileId;
        resource.CreatedAt = now;
        resource.UpdatedAt = now;
        resource.SourceKind = SentenceStudio.Services.WordSources.Known(resource.SourceKind);
        db.LearningResources.Add(resource);
        foreach (var word in words)
        {
            word.UserProfileId = userProfileId;
            // The language-filtered word search only sees words that carry a language.
            if (string.IsNullOrWhiteSpace(word.Language)
                && !string.IsNullOrWhiteSpace(resource.Language)
                && !resource.Language.Equals("Other", StringComparison.OrdinalIgnoreCase))
                word.Language = resource.Language;
            word.CreatedAt = now;
            word.UpdatedAt = now;
            db.VocabularyWords.Add(word);
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                ResourceId = resource.Id,
                VocabularyWordId = word.Id
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        // Only a committed creation asks for a sync, like SaveResourceAsync. A failed request is
        // logged and never turns the committed save into a failure.
        if (triggerSync)
            RequestSyncAfterCommit();
        return new(ResourceCreationStatus.Success, resource.Id);
    }

    private void RequestSyncAfterCommit()
    {
        if (_syncService is null)
            return;
        try
        {
            _syncService.TriggerSyncAsync().ContinueWith(
                task => _logger.LogWarning(task.Exception, "Sync request after a committed save failed"),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Sync request after a committed save failed");
        }
    }

    /// <summary>
    /// Deletes a resource the caller owns and its word links. Its words stay in the learner's
    /// vocabulary, with their progress and history; one that was in no other resource goes into My
    /// Words (<see cref="MyWordsLinks"/>). My Words itself is not deleted (0, logged) while it is a
    /// word's only resource.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The transaction runs through <c>CreateExecutionStrategy()</c> because the Aspire Npgsql
    /// registration installs <c>NpgsqlRetryingExecutionStrategy</c>, which refuses a user-initiated
    /// transaction it does not own. Without it every server-side delete threw
    /// <c>InvalidOperationException</c> at <c>BeginTransactionAsync</c> and was swallowed into the
    /// <c>-1</c> below, so the resource silently survived on PostgreSQL while the same code passed
    /// on SQLite, which has no retrying strategy. Found by browser E2E: Sam's
    /// protected resource removal reported <c>execution_failed</c> and the row was still there.
    /// </para>
    /// <para>
    /// It runs through <c>ExecuteInTransactionAsync</c> rather than <c>ExecuteAsync</c> because a
    /// connection that drops while the commit is in flight leaves the outcome genuinely unknown:
    /// the server may have committed and lost only the acknowledgement. A bare retry answers that
    /// by running the delete again, which finds the row already gone, fails its concurrency check,
    /// and reports <c>-1</c> — a failure for something that succeeded. <c>verifySucceeded</c> is
    /// the pattern EF provides for exactly this: after a transient commit error it is asked
    /// whether the work landed, and a true answer ends the retry with the result the ambiguous
    /// attempt produced.
    /// </para>
    /// <para>
    /// The verification is a fresh read on a cleared change tracker, because the tracker still
    /// holds the entity this attempt marked deleted and a tracked read would answer from that
    /// rather than from the database. It asks whether the row exists at all: it is gone only if a
    /// delete landed, and ownership was already proved before the transaction opened, so absence
    /// is this operation's success and not somebody else's row.
    /// </para>
    /// <para>
    /// The body is re-entrant by construction. It re-reads the resource itself, so a rolled-back
    /// attempt re-runs against the state it actually finds rather than against an entity captured
    /// before the first try, and a row that is already gone ends the attempt without pretending to
    /// have removed one.
    /// </para>
    /// </remarks>
    public async Task<int> DeleteResourceAsync(
        LearningResource resource, string? userProfileId = null,
        bool allowSmartResource = true, bool triggerSync = true)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("DeleteResourceAsync called without an active user — refusing delete to prevent cross-tenant data changes.");
            return 0;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var resourceId = resource.Id;

        // Ownership is proved before any transaction opens, so a foreign or missing resource costs
        // one read and can never reach the verification below — which treats an absent row as this
        // operation's success and would otherwise be reasoning about a row that was never ours.
        var ownershipProved = await db.LearningResources
            .AsNoTracking()
            .AnyAsync(r => r.Id == resourceId && r.UserProfileId == userId
                && (allowSmartResource || !r.IsSmartResource));
        if (!ownershipProved)
        {
            _logger.LogWarning("DeleteResourceAsync refused a missing or unowned resource.");
            return 0;
        }

        try
        {
            var strategy = db.Database.CreateExecutionStrategy();
            var affected = await strategy.ExecuteInTransactionAsync(
                operation: async ct =>
                {
                    // Each attempt starts from the database, not from what a previous attempt
                    // staged. A retry after a rollback must see the rolled-back state.
                    db.ChangeTracker.Clear();

                    var ownedResource = await db.LearningResources
                        .FirstOrDefaultAsync(r => r.Id == resourceId && r.UserProfileId == userId
                            && (allowSmartResource || !r.IsSmartResource), ct);
                    if (ownedResource is null)
                    {
                        // Somebody else's request removed it between the ownership check and here.
                        // Nothing to do and nothing to claim.
                        return 0;
                    }

                    // The resource's links cascade with it; its words, and the learner's progress
                    // and history on them, stay. Under the owner-only rule a
                    // word stays in its owner's vocabulary when its last resource goes, so its
                    // history stays with it. The orphan sweep that deleted that progress here
                    // (the Brot incident) is retired (review of bf701c42, finding 3): the
                    // due reads (GetDueVocabularyAsync, GetDueVocabCountAsync) reach a word only
                    // through a resource, so one left without any goes into My Words.
                    var wordIds = ownedResource.IsSmartResource
                        ? []
                        : await db.ResourceVocabularyMappings.AsNoTracking()
                            .Where(link => link.ResourceId == resourceId)
                            .Select(link => link.VocabularyWordId).ToArrayAsync(ct);
                    if (SentenceStudio.Services.MyWords.Is(resourceId))
                    {
                        await MyWordsLinks.LockWordsAsync(db, userId, wordIds, ct);
                        if (await MyWordsLinks.OnlyIn(db, userId, resourceId).AnyAsync(ct))
                        {
                            _logger.LogWarning("DeleteResourceAsync refused to delete My Words: it is some words' only resource.");
                            return 0;
                        }
                    }
                    db.LearningResources.Remove(ownedResource);
                    var removed = await db.SaveChangesAsync(ct);
                    await MyWordsLinks.EnsureAsync(db, userId, wordIds, ownedResource.Language, ct);
                    return removed;
                },
                verifySucceeded: async ct =>
                {
                    db.ChangeTracker.Clear();
                    return !await db.LearningResources
                        .AsNoTracking()
                        .AnyAsync(r => r.Id == resourceId, ct);
                });

            if (affected > 0 && triggerSync)
                _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return affected;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DeleteResourceAsync error for resource {ResourceId}", resourceId);
            return -1;
        }
    }

    public async Task<List<LearningResource>> SearchResourcesAsync(string query)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("SearchResourcesAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var results = db.LearningResources
            .AsNoTracking()
            .Where(r => r.UserProfileId == userId)
            .Where(r => r.Title.Contains(query) || r.Description.Contains(query) ||
                   r.Tags.Contains(query) || r.Language.Contains(query));
        return await results.ToListAsync();
    }

    // Get resources of a specific type
    public async Task<List<LearningResource>> GetResourcesByTypeAsync(string mediaType)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetResourcesByTypeAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var results = db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Where(r => r.MediaType == mediaType);
        return await results.ToListAsync();
    }

    // Get all vocabulary lists
    public Task<List<LearningResource>> GetVocabularyListsAsync()
    {
        return GetResourcesByTypeAsync("Vocabulary List");
    }

    // Get resources by language
    public async Task<List<LearningResource>> GetResourcesByLanguageAsync(string language)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetResourcesByLanguageAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var results = db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Where(r => r.Language == language);
        return await results.ToListAsync();
    }

    // Get all smart resources
    public async Task<List<LearningResource>> GetSmartResourcesAsync(string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetSmartResourcesAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var results = db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Where(r => r.IsSmartResource);
        return await results.ToListAsync();
    }

    // Get smart resource by type
    public async Task<LearningResource?> GetSmartResourceByTypeAsync(string smartResourceType)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetSmartResourceByTypeAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var results = db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Where(r => r.IsSmartResource && r.SmartResourceType == smartResourceType);
        return await results.FirstOrDefaultAsync();
    }

    /// <summary>
    /// Folds extra copies of one of the learner's smart resources into the copy that is kept:
    /// what names a copy (example sentences, video imports, lookups, learning contexts) is moved
    /// to <paramref name="keeperId"/>, then the copies are deleted, and the deletes sync to the
    /// learner's devices. A copy that is already gone, or is not this learner's smart resource of
    /// the keeper's type, is left out. Returns how many copies were deleted (0 when there was
    /// nothing to fold or the keeper is not the learner's smart resource), or -1 on failure.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A smart resource holds nothing the learner wrote: its words are links refilled from their
    /// progress (<see cref="SentenceStudio.Services.SmartResourceService.RefreshSmartResourceAsync"/>),
    /// so a deleted copy's links go with it and the caller refills the kept one.
    /// </para>
    /// <para>
    /// Plan items are left as they are: the plan builder never picks a smart resource, and a plan
    /// item's ID is a hash of its resource, so moving one would make it a different item.
    /// </para>
    /// <para>
    /// A row is moved by the copy it names, whatever its own owner column holds (rows saved
    /// before their table had an owner): the copy is proved the learner's, and so is the kept
    /// list. On PostgreSQL the fold holds the sync upload lock (<see cref="SyncUploadLock"/>), so
    /// an upload cannot write a row naming a copy between the move and the delete.
    /// </para>
    /// </remarks>
    public async Task<int> MergeSmartResourceCopiesAsync(
        string keeperId, IReadOnlyCollection<string> copyIds, string? userProfileId = null,
        CancellationToken ct = default)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("MergeSmartResourceCopiesAsync called without an active user — refusing to prevent cross-tenant data changes.");
            return 0;
        }

        var copies = copyIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != keeperId)
            .Distinct(StringComparer.Ordinal).ToArray();
        if (string.IsNullOrWhiteSpace(keeperId) || copies.Length == 0)
            return 0;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var removed = await RetryableTransaction.ExecuteAsync(db, async token =>
            {
                if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
                    await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})",
                        [SyncUploadLock.Key], token);

                var keeper = await db.LearningResources.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.Id == keeperId && r.UserProfileId == userId
                        && r.IsSmartResource, token);
                if (keeper is null || string.IsNullOrEmpty(keeper.SmartResourceType))
                {
                    _logger.LogWarning("MergeSmartResourceCopiesAsync refused a missing or unowned keeper.");
                    return 0;
                }

                var owned = await db.LearningResources
                    .Where(r => copies.Contains(r.Id) && r.UserProfileId == userId
                        && r.IsSmartResource && r.SmartResourceType == keeper.SmartResourceType)
                    .ToListAsync(token);
                if (owned.Count == 0)
                    return 0;
                var ownedIds = owned.Select(r => r.Id).ToArray();

                foreach (var row in await db.ExampleSentences
                    .Where(s => s.LearningResourceId != null && ownedIds.Contains(s.LearningResourceId))
                    .ToListAsync(token))
                    row.LearningResourceId = keeperId;
                foreach (var row in await db.VideoImports
                    .Where(v => v.LearningResourceId != null && ownedIds.Contains(v.LearningResourceId))
                    .ToListAsync(token))
                    row.LearningResourceId = keeperId;
                foreach (var row in await db.VocabularyLookups
                    .Where(l => l.ResourceId != null && ownedIds.Contains(l.ResourceId))
                    .ToListAsync(token))
                    row.ResourceId = keeperId;
                foreach (var row in await db.VocabularyLearningContexts
                    .Where(c => c.LearningResourceId != null && ownedIds.Contains(c.LearningResourceId))
                    .ToListAsync(token))
                    row.LearningResourceId = keeperId;

                // The copies' word links cascade with them.
                db.LearningResources.RemoveRange(owned);
                await db.SaveChangesAsync(token);
                return owned.Count;
            },
            // A commit whose acknowledgement was lost landed if none of the copies it could fold
            // is left.
            async token =>
            {
                var type = await db.LearningResources.AsNoTracking()
                    .Where(r => r.Id == keeperId && r.UserProfileId == userId && r.IsSmartResource)
                    .Select(r => r.SmartResourceType)
                    .FirstOrDefaultAsync(token);
                return type is not null && !await db.LearningResources.AsNoTracking()
                    .AnyAsync(r => copies.Contains(r.Id) && r.UserProfileId == userId
                        && r.IsSmartResource && r.SmartResourceType == type, token);
            },
            ct);

            if (removed > 0)
                _syncService?.TriggerSyncAsync().ConfigureAwait(false);
            return removed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MergeSmartResourceCopiesAsync error for resource {ResourceId}", keeperId);
            return -1;
        }
    }

    // Add vocabulary word to a learning resource
    public async Task<bool> AddVocabularyToResourceAsync(
        string resourceId,
        string vocabularyWordId,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("AddVocabularyToResourceAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return false;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var resource = await db.LearningResources
                .Include(r => r.Vocabulary)
                .FirstOrDefaultAsync(r => r.Id == resourceId && r.UserProfileId == userId);

            var vocabularyWord = await db.VocabularyWords
                .FirstOrDefaultAsync(v => v.Id == vocabularyWordId);

            if (resource is null
                || vocabularyWord is null
                || !await IsVocabularyWordAvailableToUserAsync(db, vocabularyWordId, userId))
            {
                _logger.LogWarning("AddVocabularyToResourceAsync refused a missing or unowned resource/vocabulary pair.");
                return false;
            }

            if (!resource.Vocabulary.Contains(vocabularyWord))
            {
                resource.Vocabulary.Add(vocabularyWord);
                await db.SaveChangesAsync();

                _syncService?.TriggerSyncAsync().ConfigureAwait(false);

                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            // False is how this method reports a failure. Not every caller checks it, so the
            // log is the only place the cause is sure to be kept.
            _logger.LogError(ex, "Adding vocabulary word {WordId} to resource {ResourceId} failed.", vocabularyWordId, resourceId);
            return false;
        }
    }

    /// <summary>
    /// Takes the learner's word out of their resource. A word left in no other resource goes into My
    /// Words; one whose only resource is My Words stays there (false, logged).
    /// </summary>
    public async Task<bool> RemoveVocabularyFromResourceAsync(
        string resourceId,
        string vocabularyWordId,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("RemoveVocabularyFromResourceAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return false;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var status = await InTransactionAsync(db, async () =>
            {
                var result = await RemoveLinksAsync(db, userId, resourceId, [vocabularyWordId], CancellationToken.None);
                return (result.Status == ResourceVocabularyWriteStatus.Success, result);
            });
            if (status is { Status: ResourceVocabularyWriteStatus.Success, Removed: > 0 })
            {
                _syncService?.TriggerSyncAsync().ConfigureAwait(false);
                return true;
            }

            _logger.LogWarning("RemoveVocabularyFromResourceAsync refused a resource/vocabulary pair: {Status}.", status.Status);
            return false;
        }
        catch (Exception ex)
        {
            // As in AddVocabularyToResourceAsync: false reaches the caller, the cause is logged.
            _logger.LogError(ex, "Removing vocabulary word {WordId} from resource {ResourceId} failed.", vocabularyWordId, resourceId);
            return false;
        }
    }

    public async Task<bool> StarterResourceExistsAsync(
        string? targetLanguage = null, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("StarterResourceExistsAsync called without an active user — returning false to prevent cross-tenant data leak (and to avoid blocking starter creation).");
            return false;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var query = db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Where(r => r.Tags != null && r.Tags.Contains("starter"));

        if (!string.IsNullOrEmpty(targetLanguage))
            query = query.Where(r => r.Language == targetLanguage);

        return await query.AnyAsync();
    }

    /// <summary>
    /// Starter words in <paramref name="targetLanguage"/> made by the AI from the starter prompt
    /// (the one the native heads use): each word once, with both terms, tagged with the language
    /// and not yet saved. Empty when the AI answered nothing it could read, or the device is
    /// offline; a failed request throws.
    /// </summary>
    public Task<List<VocabularyWord>> GenerateStarterVocabularyAsync(
        string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default) =>
        StarterVocabulary.GenerateAsync(AiService, _fileSystem, nativeLanguage, targetLanguage, cancellationToken);

    private async Task<string> RenderStarterVocabularyPromptAsync(
        string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default)
    {
        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GetStarterVocabulary.scriban-txt");
        using StreamReader reader = new StreamReader(templateStream);
        var template = Template.Parse(await reader.ReadToEndAsync(cancellationToken));
        return await template.RenderPromptAsync(new PromptModel { ["native_language"] = nativeLanguage, ["target_language"] = targetLanguage });
    }

    public async Task GetStarterVocabulary(string nativeLanguage, string targetLanguage)
    {
        // Guard: don't create duplicates
        if (await StarterResourceExistsAsync(targetLanguage))
        {
            _logger.LogInformation("Starter resource already exists for {Language}, skipping creation", targetLanguage);
            return;
        }

        var prompt = await RenderStarterVocabularyPromptAsync(nativeLanguage, targetLanguage);

        try
        {
            var response = await AiService.SendPrompt<string>(prompt);

            if (string.IsNullOrWhiteSpace(response))
            {
                _logger.LogWarning("AI returned empty response for starter vocabulary");
                return;
            }

            // Create a LearningResource instead of VocabularyList
            var resource = new LearningResource
            {
                Title = "moeum Starter Vocabulary",
                Description = $"Starter vocabulary for learning {targetLanguage}",
                MediaType = "Vocabulary List",
                Language = targetLanguage,
                Tags = "starter,vocabulary",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            // Parse vocabulary words and add them to the resource
            var vocabularyWords = VocabularyWord.ParseVocabularyWords(response);

            // Save the resource first
            if (string.IsNullOrEmpty(await SaveResourceAsync(resource)))
            {
                _logger.LogWarning("Starter vocabulary was not created: its resource could not be saved.");
                return;
            }

            // Now save the vocabulary words and associate them with the resource
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            foreach (var word in vocabularyWords)
            {
                // The learner whose starter resource this is creates the words.
                word.UserProfileId = resource.UserProfileId;
                if (word.CreatedAt == default)
                    word.CreatedAt = DateTime.UtcNow;
                word.UpdatedAt = DateTime.UtcNow;

                // Add the word to the database
                db.VocabularyWords.Add(word);
                await db.SaveChangesAsync();

                // Associate the word with the resource
                await AddVocabularyToResourceAsync(resource.Id, word.Id);
            }

            _logger.LogInformation("Starter vocabulary resource created");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in GetStarterVocabulary");
        }
    }

    // --- Enhanced Vocabulary Management Methods ---

    /// <summary>
    /// The learner's words (recorded to them, the one ownership rule; linked to a resource or not)
    /// with their own resources that link each.
    /// </summary>
    public async Task<List<VocabularyWord>> GetAllVocabularyWordsWithResourcesAsync(
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetAllVocabularyWordsWithResourcesAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyWords
            .AsNoTracking()
            .OwnedBy(userId)
            .Include(vw => vw.LearningResources.Where(resource => resource.UserProfileId == userId))
            .AsSplitQuery()
            .ToListAsync();
    }

    /// <summary>
    /// The learner's target language (<see cref="TargetLanguageQueries.ForOwnerAsync"/>), for a
    /// caller that filters content it already loaded.
    /// </summary>
    public async Task<string?> GetTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
            return null;
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await TargetLanguageQueries.ForOwnerAsync(db, userId, cancellationToken);
    }

    /// <summary>
    /// The learner's words in their target language (<see cref="TargetLanguageScope"/>), with
    /// their own resources that link each: the pool every activity and smart list studies from.
    /// The Vocabulary list and ownership checks read
    /// <see cref="GetAllVocabularyWordsWithResourcesAsync"/> instead.
    /// </summary>
    public async Task<List<VocabularyWord>> GetVocabularyWordsInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetVocabularyWordsInTargetLanguageAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var language = await TargetLanguageQueries.ForOwnerAsync(db, userId, cancellationToken);

        return await db.VocabularyWords
            .AsNoTracking()
            .OwnedBy(userId)
            .InLanguage(language)
            .Include(vw => vw.LearningResources.Where(resource => resource.UserProfileId == userId))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The learner's resources in their target language and their smart lists
    /// (<see cref="TargetLanguageScope"/>), without vocabulary: what a plan, Self study and an
    /// activity may offer. The Library's Resources list keeps its own language filter
    /// (<see cref="GetAllResourcesLightweightAsync"/>).
    /// </summary>
    public async Task<List<LearningResource>> GetResourcesInTargetLanguageAsync(
        string? userProfileId = null, string? filterType = null, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetResourcesInTargetLanguageAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<LearningResource>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var language = await TargetLanguageQueries.ForOwnerAsync(db, userId, cancellationToken);
        IQueryable<LearningResource> query = db.LearningResources.AsNoTracking()
            .Where(r => r.UserProfileId == userId)
            .InLanguage(language);
        if (!string.IsNullOrEmpty(filterType) && filterType != "All")
            query = query.Where(r => r.MediaType == filterType);

        var list = await query
            .OrderByDescending(r => r.UpdatedAt)
            .ThenByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
        return OrderResourcesSmartFirst(list);
    }

    /// <summary>
    /// Search vocabulary words by target or native language terms
    /// </summary>
    public async Task<List<VocabularyWord>> SearchVocabularyWordsAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return await GetAllVocabularyWordsWithResourcesAsync();

        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("SearchVocabularyWordsAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var searchTerm = query.ToLower().Trim();

        return await db.VocabularyWords
            .OwnedBy(userId)
            .Include(vw => vw.LearningResources.Where(resource => resource.UserProfileId == userId))
            .AsSplitQuery()
            .Where(vw =>
                (vw.TargetLanguageTerm != null && vw.TargetLanguageTerm.ToLower().Contains(searchTerm)) ||
                (vw.NativeLanguageTerm != null && vw.NativeLanguageTerm.ToLower().Contains(searchTerm)))
            .ToListAsync();
    }

    /// <summary>
    /// Search active-user vocabulary in a single language, excluding words already attached to the resource.
    /// </summary>
    public async Task<List<VocabularyWord>> SearchVocabularyWordsForResourceAsync(
        string query, string language, string resourceId, int limit = 20,
        string? userProfileId = null, CancellationToken cancellationToken = default)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("SearchVocabularyWordsForResourceAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (string.IsNullOrWhiteSpace(language)
            || language.Equals("Other", StringComparison.OrdinalIgnoreCase)
            || !await db.LearningResources.AnyAsync(resource =>
                resource.Id == resourceId && resource.UserProfileId == userId
                && !resource.IsSmartResource && resource.Language == language,
                cancellationToken))
            return [];

        var searchTerm = query?.ToLower().Trim() ?? string.Empty;
        var safeLimit = Math.Max(0, limit);

        var resourceWordIds = db.ResourceVocabularyMappings
            .Where(m => m.ResourceId == resourceId)
            .Select(m => m.VocabularyWordId);

        var results = db.VocabularyWords
            .AsNoTracking()
            .AsSplitQuery()
            .OwnedBy(userId)
            .Where(vw => !resourceWordIds.Contains(vw.Id))
            .Where(vw => !string.IsNullOrEmpty(vw.Language) && vw.Language == language);

        if (!string.IsNullOrEmpty(searchTerm))
        {
            results = results
                .Where(vw =>
                    (vw.TargetLanguageTerm != null && vw.TargetLanguageTerm.ToLower().Contains(searchTerm)) ||
                    (vw.NativeLanguageTerm != null && vw.NativeLanguageTerm.ToLower().Contains(searchTerm)))
                .OrderBy(vw => vw.TargetLanguageTerm == null || !vw.TargetLanguageTerm.ToLower().StartsWith(searchTerm))
                .ThenBy(vw => vw.TargetLanguageTerm);
        }
        else
        {
            results = results.OrderBy(vw => vw.TargetLanguageTerm);
        }

        return await results
            .Take(safeLimit)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Get vocabulary words that are not associated with any learning resources (orphaned)
    /// </summary>
    public async Task<List<VocabularyWord>> GetOrphanedVocabularyWordsAsync(string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetOrphanedVocabularyWordsAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Only the learner's own words that none of their resources link (the one ownership
        // rule: another account's word, or one recorded to no one, is never offered).
        return await VocabularyWordOwnership.AvailableTo(db, userId)
            .Where(vw => !db.ResourceVocabularyMappings.Any(rvm => rvm.VocabularyWordId == vw.Id
                && db.LearningResources.Any(resource => resource.Id == rvm.ResourceId
                    && resource.UserProfileId == userId)))
            .ToListAsync();
    }

    /// <summary>
    /// The learner's words (<paramref name="userProfileId"/>, else the active one) that one of
    /// their resources links, with those resources. Empty with no learner.
    /// </summary>
    public async Task<List<VocabularyWord>> GetAssociatedVocabularyWordsAsync(string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
            return new List<VocabularyWord>();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyWords
            .OwnedBy(userId)
            .Include(vw => vw.LearningResources.Where(resource => resource.UserProfileId == userId))
            .AsSplitQuery()
            .Where(vw => db.ResourceVocabularyMappings.Any(rvm => rvm.VocabularyWordId == vw.Id
                && db.LearningResources.Any(resource => resource.Id == rvm.ResourceId
                    && resource.UserProfileId == userId)))
            .ToListAsync();
    }

    /// <summary>
    /// The learner's word with their resources that link it; null for another learner's or no
    /// one's word, or with no learner.
    /// </summary>
    public async Task<VocabularyWord?> GetVocabularyWordWithResourcesAsync(string wordId, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
            return null;
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyWords
            .OwnedBy(userId)
            .Include(vw => vw.LearningResources.Where(resource => resource.UserProfileId == userId))
            .AsSplitQuery()
            .FirstOrDefaultAsync(vw => vw.Id == wordId);
    }

    /// <summary>
    /// The learner's word by ID (without resources); null for another learner's or no one's word,
    /// or with no learner.
    /// </summary>
    public async Task<VocabularyWord?> GetVocabularyWordByIdAsync(string wordId, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
            return null;
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyWords
            .OwnedBy(userId)
            .FirstOrDefaultAsync(vw => vw.Id == wordId);
    }

    /// <summary>
    /// The learner's resources that link their word; empty for another learner's or no one's word,
    /// or with no learner.
    /// </summary>
    public async Task<List<LearningResource>> GetResourcesForVocabularyWordAsync(string wordId, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
            return new List<LearningResource>();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyWords
            .OwnedBy(userId)
            .Where(vw => vw.Id == wordId)
            .SelectMany(vw => vw.LearningResources)
            .Where(resource => resource.UserProfileId == userId)
            .ToListAsync();
    }

    /// <summary>
    /// Get vocabulary statistics
    /// </summary>
    public async Task<(int TotalWords, int AssociatedWords, int OrphanedWords)> GetVocabularyStatsAsync()
    {
        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetVocabularyStatsAsync called without an active user — returning zeroed stats to prevent cross-tenant data leak.");
            return (0, 0, 0);
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var userWordIds = db.ResourceVocabularyMappings
            .Join(db.LearningResources.Where(r => r.UserProfileId == userId),
                m => m.ResourceId, r => r.Id, (m, r) => m.VocabularyWordId);
        int totalWords = await db.VocabularyWords.OwnedBy(userId).CountAsync();
        int associatedWords = await db.VocabularyWords.OwnedBy(userId)
            .CountAsync(w => userWordIds.Contains(w.Id));
        var orphanedWords = totalWords - associatedWords;

        return (totalWords, associatedWords, orphanedWords);
    }

    /// <summary>
    /// Deletes a word for the learner (<paramref name="userProfileId"/>, else the active one). On
    /// the server's PostgreSQL the word is hidden, not erased (<see cref="HiddenRows.HideWordAsync"/>):
    /// its links and phrase parts go, its pairs are hidden, its history and progress stay. Where
    /// hidden rows are not kept (SQLite) the delete erases it
    /// with its links and, by cascade, its progress, history, sentences and pairs (B66). With
    /// no learner nothing is read or written. The word must be the learner's
    /// (<see cref="VocabularyWordOwnership.OwnedByAsync"/>, the one rule every client uses) and
    /// no other learner's data, or data no one owns, may use it
    /// (<see cref="VocabularyWordDependents.OthersDependOnAsync"/>), so only the learner's own
    /// links go. A word a Minimal Pairs answer references is refused too
    /// (<see cref="VocabularyWordDependents.AnswersStillUseAsync(ApplicationDbContext, string[], CancellationToken)"/>),
    /// since the database would refuse it. The checks and the delete run in one serializable
    /// transaction, so a row another learner adds meanwhile is never removed with the word
    /// (PostgreSQL fails the transaction instead; SQLite holds the write lock). Failures are
    /// logged and returned, never reported as a delete.
    /// </summary>
    public async Task<VocabularyWordDeleteResult> DeleteVocabularyWordAsync(
        string wordId, string? userProfileId = null, CancellationToken ct = default)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner))
        {
            _logger.LogWarning("DeleteVocabularyWordAsync called without an active user — refusing to delete to prevent cross-tenant data changes.");
            return VocabularyWordDeleteResult.NotFound;
        }
        if (string.IsNullOrWhiteSpace(wordId))
            return VocabularyWordDeleteResult.NotFound;

        VocabularyWordDeleteResult result;
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // A retrying execution strategy (the web's PostgreSQL) runs the whole transaction
            // again on a transient failure, so each attempt starts clean.
            result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable, ct);
                // The server hides the word, as a device's delete does: its answers and progress
                // stay (docs/sync-contract.md, "Hidden, not erased") and devices pull it as removed.
                if (HiddenRows.Supported(db))
                {
                    string[] ids = [wordId];
                    if (!(await VocabularyWordOwnership.OwnedByAsync(db, ids, owner, ct)).Contains(wordId))
                        return VocabularyWordDeleteResult.NotFound;
                    // Hiding a word another learner's data uses would hide it from them too.
                    if ((await VocabularyWordDependents.OthersDependOnAsync(db, ids, owner, ct)).Count > 0)
                        return VocabularyWordDeleteResult.RefusedShared;
                    await HiddenRows.HideWordAsync(db, owner, wordId, DateTime.UtcNow, ct);
                    await transaction.CommitAsync(ct);
                    return VocabularyWordDeleteResult.Deleted;
                }

                var refusal = await DeleteRefusalAsync(db, wordId, owner, ct);
                if (refusal is { } refused)
                    return refused;

                // Every remaining link is on one of the learner's resources (another would have
                // refused the delete above).
                var mappings = await db.ResourceVocabularyMappings
                    .Where(mapping => mapping.VocabularyWordId == wordId
                        && db.LearningResources.Any(resource =>
                            resource.Id == mapping.ResourceId && resource.UserProfileId == owner))
                    .ToListAsync(ct);
                db.ResourceVocabularyMappings.RemoveRange(mappings);
                var word = await db.VocabularyWords.FindAsync(new object[] { wordId }, ct);
                if (word is null)
                    return VocabularyWordDeleteResult.NotFound;
                db.VocabularyWords.Remove(word);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return VocabularyWordDeleteResult.Deleted;
            });
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Deleting vocabulary word {WordId} failed.", wordId);
            return VocabularyWordDeleteResult.Failed;
        }

        if (result == VocabularyWordDeleteResult.Deleted)
            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Why <paramref name="owner"/> may not delete the word, or null when they may: NotFound
    /// when it is not theirs (another learner's or no one's word is not shown to them),
    /// RefusedShared when another learner's row, or a row no one owns, still depends on it
    /// (<see cref="VocabularyWordDependents.OthersDependOnAsync"/>: the delete would cascade into
    /// it), RefusedAnswers when a Minimal Pairs answer references it.
    /// </summary>
    private static async Task<VocabularyWordDeleteResult?> DeleteRefusalAsync(
        ApplicationDbContext db, string wordId, string owner, CancellationToken ct)
    {
        string[] ids = [wordId];
        if (!(await VocabularyWordOwnership.OwnedByAsync(db, ids, owner, ct)).Contains(wordId))
            return VocabularyWordDeleteResult.NotFound;
        if ((await VocabularyWordDependents.OthersDependOnAsync(db, ids, owner, ct)).Count > 0)
            return VocabularyWordDeleteResult.RefusedShared;
        if ((await VocabularyWordDependents.AnswersStillUseAsync(db, ids, ct)).Count > 0)
            return VocabularyWordDeleteResult.RefusedAnswers;
        return null;
    }

    /// <summary>
    /// The web/MAUI word editor's load: the learner's own word
    /// (<see cref="VocabularyWordOwnership.OwnedByAsync"/>); null for any other word (another
    /// learner's, or one recorded to no one, is not shown), or with no learner.
    /// </summary>
    public async Task<VocabularyWord?> GetVocabularyWordForLearnerAsync(
        string wordId, string? userProfileId, CancellationToken ct = default)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner))
        {
            _logger.LogWarning("GetVocabularyWordForLearnerAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }
        if (string.IsNullOrWhiteSpace(wordId))
            return null;
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyWords.AsNoTracking().OwnedBy(owner)
            .FirstOrDefaultAsync(w => w.Id == wordId, ct);
    }

    /// <summary>
    /// The web/MAUI word editor's phrase parts: makes the parts of the learner's phrase
    /// <paramref name="constituentIds"/> (empty when the word became a Word). The editor shows
    /// only parts recorded to the learner, so only links to those change: a link to a part
    /// recorded to another learner or to no one, or with no part, is not shown and stays as it
    /// is (review of bf701c42, finding 2). Only the learner's own words are linked. False, and
    /// nothing changed, when the phrase is not the learner's or there is no learner.
    /// </summary>
    public async Task<List<VocabularyWord>> GetPhraseConstituentsForLearnerAsync(
        string phraseWordId, string? userProfileId, CancellationToken ct = default)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner) || string.IsNullOrWhiteSpace(phraseWordId))
            return [];
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.PhraseConstituents
            .Where(pc => pc.PhraseWordId == phraseWordId && pc.ConstituentWordId != null)
            .Select(pc => pc.ConstituentWord!)
            .Where(constituent => constituent.UserProfileId == owner)
            .ToListAsync(ct);
    }

    public async Task<List<VocabularyWord>> SearchLearnersWordsAsync(
        string query, string? language, string? excludeWordId, int limit, string? userProfileId, CancellationToken ct = default)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner) || string.IsNullOrWhiteSpace(query) || limit < 1)
            return [];
        var lowered = query.ToLower();
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.VocabularyWords.OwnedBy(owner)
            .Where(w => excludeWordId == null || w.Id != excludeWordId)
            .Where(w => string.IsNullOrEmpty(language) || w.Language == language)
            .Where(w => (w.TargetLanguageTerm != null && w.TargetLanguageTerm.ToLower().Contains(lowered)) ||
                        (w.NativeLanguageTerm != null && w.NativeLanguageTerm.ToLower().Contains(lowered)))
            .OrderBy(w => w.TargetLanguageTerm)
            .Take(limit)
            .ToListAsync(ct);
    }

    public async Task<bool> SetPhraseConstituentsForLearnerAsync(
        string phraseWordId, IReadOnlyCollection<string> constituentIds, string? userProfileId,
        CancellationToken ct = default)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner))
        {
            _logger.LogWarning("SetPhraseConstituentsForLearnerAsync called without an active user — refusing to write to prevent cross-tenant data changes.");
            return false;
        }
        if (string.IsNullOrWhiteSpace(phraseWordId) || constituentIds is null)
            return false;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!(await VocabularyWordOwnership.OwnedByAsync(db, [phraseWordId], owner, ct)).Contains(phraseWordId))
        {
            _logger.LogWarning("SetPhraseConstituentsForLearnerAsync refused a phrase that is not the learner's.");
            return false;
        }

        var wanted = await VocabularyWordOwnership.OwnedByAsync(db,
            constituentIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != phraseWordId).ToArray(),
            owner, ct);
        // The links the editor showed: those whose part is the learner's own word.
        var shown = await db.PhraseConstituents
            .Where(link => link.PhraseWordId == phraseWordId)
            .Join(db.VocabularyWords.OwnedBy(owner),
                link => link.ConstituentWordId, part => part.Id, (link, _) => link)
            .ToListAsync(ct);
        var removed = shown.Where(link => !wanted.Contains(link.ConstituentWordId!)).ToList();
        db.PhraseConstituents.RemoveRange(removed);
        var linked = shown.Select(link => link.ConstituentWordId!).ToHashSet(StringComparer.Ordinal);
        var added = wanted.Where(id => !linked.Contains(id)).ToList();
        foreach (var id in added)
            db.PhraseConstituents.Add(new PhraseConstituent
            {
                PhraseWordId = phraseWordId, ConstituentWordId = id, CreatedAt = DateTime.UtcNow
            });
        if (removed.Count == 0 && added.Count == 0)
            return true;
        await db.SaveChangesAsync(ct);
        _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The web/MAUI word editor's save: a new word, or an update of a word that is the
    /// learner's (<see cref="VocabularyWordOwnership.OwnedByAsync"/>). Another learner's word,
    /// or one no one owns, is never written (NotLearnersOwn); with no learner nothing is.
    /// </summary>
    public async Task<VocabularyWordSaveResult> SaveLearnersVocabularyWordAsync(
        VocabularyWord word, string? userProfileId, CancellationToken ct = default,
        IReadOnlyCollection<string>? resourceIds = null)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner) || word is null)
        {
            _logger.LogWarning("SaveLearnersVocabularyWordAsync called without an active user — refusing to save to prevent cross-tenant data changes.");
            return VocabularyWordSaveResult.NotLearnersOwn;
        }
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (!string.IsNullOrEmpty(word.Id)
                && await db.VocabularyWords.AnyAsync(w => w.Id == word.Id, ct)
                && !(await VocabularyWordOwnership.OwnedByAsync(db, [word.Id], owner, ct)).Contains(word.Id))
            {
                _logger.LogWarning("Refused saving vocabulary word {WordId}: it is not the learner's.", word.Id);
                return VocabularyWordSaveResult.NotLearnersOwn;
            }
        }
        return await SaveWordAsync(word, owner, resourceIds) switch
        {
            SentenceStudio.Data.Stores.ILearningResourceAppStore.ResourceGone => VocabularyWordSaveResult.ResourceGone,
            < 0 => VocabularyWordSaveResult.Failed,
            _ => VocabularyWordSaveResult.Saved,
        };
    }

    /// <summary>
    /// Updates an existing word for the learner (<paramref name="userProfileId"/>, else the
    /// active one): only a word recorded to them, and its owner never changes. False (logged)
    /// for another learner's or no one's word, with no learner, or on failure.
    /// </summary>
    public async Task<bool> UpdateVocabularyWordAsync(VocabularyWord word, string? userProfileId = null)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(owner) || word is null)
        {
            _logger.LogWarning("UpdateVocabularyWordAsync called without an active user — refusing to update.");
            return false;
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            if (!await db.VocabularyWords.OwnedBy(owner).AnyAsync(stored => stored.Id == word.Id))
            {
                _logger.LogWarning("Refused updating vocabulary word {WordId}: it is not the learner's.", word.Id);
                return false;
            }
            word.UserProfileId = owner;
            word.UpdatedAt = DateTime.UtcNow;
            db.VocabularyWords.Update(word);
            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Updating vocabulary word {WordId} failed.", word.Id);
            return false;
        }
    }

    /// <summary>
    /// Updates a word's terms by ID for the learner (<paramref name="userProfileId"/>, else the
    /// active one): only a word recorded to them (the one ownership rule). Says whether the word
    /// was not theirs (or there is no learner) or the update failed, so a caller never reports a
    /// technical failure as a refusal.
    /// </summary>
    public async Task<VocabularyWordTermsUpdateResult> UpdateVocabularyWordTermsAsync(string wordId, string targetTerm,
        string nativeTerm, string? userProfileId = null)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(owner))
        {
            _logger.LogWarning("UpdateVocabularyWordTermsAsync called without an active user — refusing to update.");
            return VocabularyWordTermsUpdateResult.NotLearnersOwn;
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var word = await db.VocabularyWords.OwnedBy(owner)
                .FirstOrDefaultAsync(candidate => candidate.Id == wordId);
            if (word == null)
                return VocabularyWordTermsUpdateResult.NotLearnersOwn;

            word.TargetLanguageTerm = targetTerm;
            word.NativeLanguageTerm = nativeTerm;
            word.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return VocabularyWordTermsUpdateResult.Updated;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating vocabulary word terms");
            return VocabularyWordTermsUpdateResult.Failed;
        }
    }

    /// <summary>
    /// Bulk associate multiple vocabulary words with a learning resource
    /// </summary>
    public async Task<bool> BulkAssociateWordsWithResourceAsync(
        string resourceId,
        List<string> vocabularyWordIds,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("BulkAssociateWordsWithResourceAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return false;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var resource = await db.LearningResources
                .Include(r => r.Vocabulary)
                .FirstOrDefaultAsync(r => r.Id == resourceId && r.UserProfileId == userId);

            if (resource == null
                || !await AreVocabularyWordsAvailableToUserAsync(db, vocabularyWordIds, userId))
            {
                _logger.LogWarning("BulkAssociateWordsWithResourceAsync refused a missing or unowned resource/vocabulary set.");
                return false;
            }

            var vocabularyWords = await db.VocabularyWords
                .Where(vw => vocabularyWordIds.Contains(vw.Id))
                .ToListAsync();

            var smartLinks = new List<ResourceVocabularyMapping>();
            foreach (var word in vocabularyWords)
            {
                if (resource.Vocabulary.Contains(word))
                {
                    continue;
                }

                if (resource.IsSmartResource)
                {
                    // Every client refills a smart list from the learner's progress. The link's
                    // ID comes from the list and the word, so two clients that add the same word
                    // before they sync make one row, not two for the pair.
                    var link = new ResourceVocabularyMapping
                    {
                        Id = SentenceStudio.Services.SyncIds.SmartResourceLink(resource.Id, word.Id),
                        ResourceId = resource.Id,
                        VocabularyWordId = word.Id
                    };
                    smartLinks.Add(link);
                    db.ResourceVocabularyMappings.Add(link);
                }
                else
                {
                    resource.Vocabulary.Add(word);
                }
            }

            if (smartLinks.Count > 0)
            {
                await SaveSmartLinksAsync(db, smartLinks);
            }
            else
            {
                await db.SaveChangesAsync();
            }

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Associating words with resource {ResourceId} failed.", resourceId);
            return false;
        }
    }

    /// <summary>
    /// Saves a smart list's new links, which are all the context has to save. A link's ID is
    /// fixed by the list and the word, so another writer (a sync upload on the server, a
    /// download on a device) can store the same row after the list was read and before this
    /// save. The save then fails on that row's key and writes nothing: the link is already
    /// there, so it is left out and the others are saved. A failure with no such row behind it
    /// is thrown as it was.
    /// </summary>
    private static async Task SaveSmartLinksAsync(
        ApplicationDbContext db, List<ResourceVocabularyMapping> smartLinks)
    {
        var pending = smartLinks;
        while (true)
        {
            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException)
            {
                var ids = pending.Select(link => link.Id).ToList();
                var stored = await db.ResourceVocabularyMappings.AsNoTracking()
                    .Where(link => ids.Contains(link.Id))
                    .Select(link => new { link.Id, link.ResourceId, link.VocabularyWordId })
                    .ToListAsync();
                // Only the same list and word under that ID is this link already made.
                var left = pending
                    .Where(link => !stored.Any(row => row.Id == link.Id
                        && row.ResourceId == link.ResourceId
                        && row.VocabularyWordId == link.VocabularyWordId))
                    .ToList();
                if (left.Count == pending.Count)
                {
                    throw;
                }

                // New instances, tracked alone: the failed ones are tied to the tracked list
                // and words, which a detached link would leave in the list's collection.
                db.ChangeTracker.Clear();
                pending = left
                    .Select(link => new ResourceVocabularyMapping
                    {
                        Id = link.Id, ResourceId = link.ResourceId, VocabularyWordId = link.VocabularyWordId
                    })
                    .ToList();
                if (pending.Count == 0)
                {
                    return;
                }

                db.ResourceVocabularyMappings.AddRange(pending);
            }
        }
    }

    /// <summary>
    /// Removes the links between the learner's resource and their own words among
    /// <paramref name="wordIds"/>, in the caller's transaction (a hidden word's link stays). Unless
    /// the resource is a smart list, a word left in no other resource goes into My Words.
    /// LastResource, with nothing removed, when the resource is My Words and one of the words is in no other.
    /// </summary>
    private static async Task<(ResourceVocabularyWriteStatus Status, int Removed)> RemoveLinksAsync(
        ApplicationDbContext db, string owner, string resourceId, IReadOnlyCollection<string> wordIds, CancellationToken ct)
    {
        var resource = await db.LearningResources.AsNoTracking()
            .Where(row => row.Id == resourceId && row.UserProfileId == owner)
            .Select(row => new { row.IsSmartResource, row.Language }).FirstOrDefaultAsync(ct);
        if (resource is null)
            return (ResourceVocabularyWriteStatus.NotFoundOrForbidden, 0);
        if (SentenceStudio.Services.MyWords.Is(resourceId))
        {
            await MyWordsLinks.LockWordsAsync(db, owner, wordIds, ct);
            if (await MyWordsLinks.OnlyIn(db, owner, resourceId).AnyAsync(word => wordIds.Contains(word.Id), ct))
                return (ResourceVocabularyWriteStatus.LastResource, 0);
        }
        var ownWords = db.VocabularyWords.OwnedBy(owner).Select(word => word.Id);
        var links = await db.ResourceVocabularyMappings
            .Where(link => link.ResourceId == resourceId && wordIds.Contains(link.VocabularyWordId)
                && ownWords.Contains(link.VocabularyWordId))
            .ToListAsync(ct);
        db.ResourceVocabularyMappings.RemoveRange(links);
        await db.SaveChangesAsync(ct);
        if (!resource.IsSmartResource)
            await MyWordsLinks.EnsureAsync(db, owner, links.Select(link => link.VocabularyWordId), resource.Language, ct);
        return (ResourceVocabularyWriteStatus.Success, links.Count);
    }

    /// <inheritdoc />
    public async Task<bool> EnsureWordsHaveResourceAsync(IReadOnlyCollection<string> wordIds, string? userProfileId = null,
        string? resourceLanguage = null)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(owner) || wordIds is null)
        {
            _logger.LogWarning("EnsureWordsHaveResourceAsync called without an active user: nothing was done.");
            return false;
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            await InTransactionAsync(db, async () =>
            {
                await MyWordsLinks.EnsureAsync(db, owner, wordIds, resourceLanguage, CancellationToken.None);
                return (true, true);
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Putting words without a resource into My Words failed.");
            return false;
        }
        _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async Task<int> CountWordsOnlyInResourceAsync(string resourceId, string? wordId = null, string? userProfileId = null)
    {
        var owner = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(owner))
        {
            _logger.LogWarning("CountWordsOnlyInResourceAsync called without an active user: nothing was read.");
            return 0;
        }
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await MyWordsLinks.OnlyIn(db, owner, resourceId).CountAsync(word => wordId == null || word.Id == wordId);
    }

    /// <summary>
    /// Bulk remove vocabulary words from a learning resource
    /// </summary>
    public async Task<bool> BulkRemoveWordsFromResourceAsync(
        string resourceId,
        List<string> vocabularyWordIds,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("BulkRemoveWordsFromResourceAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return false;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var status = await InTransactionAsync(db, async () =>
            {
                var result = await RemoveLinksAsync(db, userId, resourceId, vocabularyWordIds, CancellationToken.None);
                return (result.Status == ResourceVocabularyWriteStatus.Success, result);
            });
            if (status.Status != ResourceVocabularyWriteStatus.Success)
            {
                _logger.LogWarning("BulkRemoveWordsFromResourceAsync refused a resource: {Status}.", status.Status);
                return false;
            }

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return true;
        }
        catch (Exception ex)
        {
            // As in AddVocabularyToResourceAsync: false reaches the caller, the cause is logged.
            _logger.LogError(ex, "Removing {Count} words from resource {ResourceId} failed.", vocabularyWordIds?.Count ?? 0, resourceId);
            return false;
        }
    }

    /// <summary>
    /// The Vocabulary page's bulk delete (B66): each word goes through
    /// <see cref="DeleteVocabularyWordAsync"/> for the learner. A refused word stays exactly as it
    /// was, the learner's links included, and the result counts each outcome so the page can say
    /// what happened: deleted, not the learner's or still used by someone else, used by a Minimal
    /// Pairs answer, not found, or failed. Before, every account's links and the words were
    /// removed in one sweep.
    /// </summary>
    public async Task<VocabularyBulkDeleteResult> BulkDeleteVocabularyWordsAsync(
        List<string> vocabularyWordIds, string? userProfileId = null, CancellationToken ct = default)
    {
        int deleted = 0, shared = 0, answers = 0, notFound = 0, failed = 0;
        foreach (var id in (vocabularyWordIds ?? []).Distinct(StringComparer.Ordinal))
        {
            switch (await DeleteVocabularyWordAsync(id, userProfileId, ct))
            {
                case VocabularyWordDeleteResult.Deleted:
                    deleted++;
                    break;
                case VocabularyWordDeleteResult.RefusedShared:
                    shared++;
                    break;
                case VocabularyWordDeleteResult.RefusedAnswers:
                    answers++;
                    break;
                case VocabularyWordDeleteResult.NotFound:
                    notFound++;
                    break;
                default:
                    failed++;
                    break;
            }
        }
        return new VocabularyBulkDeleteResult(deleted, shared, answers, notFound, failed);
    }

    /// <summary>
    /// Get vocabulary words associated with a specific learning resource
    /// </summary>
    public async Task<List<VocabularyWord>> GetVocabularyWordsByResourceAsync(
        string resourceId,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("GetVocabularyWordsByResourceAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new List<VocabularyWord>();
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.VocabularyWords
            .OwnedBy(userId)
            .Where(vw => db.ResourceVocabularyMappings
                .Any(rvm => rvm.ResourceId == resourceId
                    && rvm.VocabularyWordId == vw.Id
                    && db.LearningResources.Any(r => r.Id == rvm.ResourceId && r.UserProfileId == userId)))
            .ToListAsync();
    }

    /// <summary>Whether the word is the learner's own (the one ownership rule).</summary>
    private static Task<bool> IsVocabularyWordAvailableToUserAsync(
        ApplicationDbContext db,
        string vocabularyWordId,
        string userId) =>
        VocabularyWordOwnership.AvailableTo(db, userId)
            .AnyAsync(word => word.Id == vocabularyWordId);

    /// <summary>Whether every word is the learner's own; false for a blank or missing ID.</summary>
    private static async Task<bool> AreVocabularyWordsAvailableToUserAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<string> vocabularyWordIds,
        string userId)
    {
        if (vocabularyWordIds.Any(string.IsNullOrWhiteSpace))
            return false;

        var distinctIds = vocabularyWordIds
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return await VocabularyWordOwnership.AvailableTo(db, userId)
            .CountAsync(word => distinctIds.Contains(word.Id)) == distinctIds.Count;
    }

    /// <summary>
    /// Check if a vocabulary word exists with the same terms
    /// </summary>
    public async Task<VocabularyWord?> FindDuplicateVocabularyWordAsync(string targetTerm, string nativeTerm, CancellationToken ct = default)
    {
        var userId = ActiveUserId;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("FindDuplicateVocabularyWordAsync called without an active user — returning null to prevent cross-tenant data leak.");
            return null;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var targetKey = VocabularyDuplicatePolicy.NormalizeTargetTerm(targetTerm);
        var nativeKey = VocabularyDuplicatePolicy.NormalizeKeyPart(nativeTerm);

        // Only the learner's own words, linked or not (the one ownership rule).
        var candidates = await db.VocabularyWords.AsNoTracking()
            .OwnedBy(userId)
            .ToListAsync(ct);

        return candidates.FirstOrDefault(word =>
            VocabularyDuplicatePolicy.NormalizeTargetTerm(word.TargetLanguageTerm) == targetKey &&
            VocabularyDuplicatePolicy.NormalizeKeyPart(word.NativeLanguageTerm) == nativeKey);
    }

    /// <summary>
    /// The learner's duplicate groups: their own words (the one ownership rule) that their
    /// resources link and that share a target term. Another learner's word, or one recorded to no
    /// one, is never shown or merged, even when it sits in the learner's resource.
    /// </summary>
    public async Task<VocabularyDuplicateScanResult> FindDuplicateVocabularyGroupsAsync(
        string? focusTerm = null,
        int skip = 0,
        int take = 20,
        CancellationToken ct = default,
        string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("FindDuplicateVocabularyGroupsAsync called without an active user — returning empty result to prevent cross-tenant data leak.");
            return new VocabularyDuplicateScanResult(Array.Empty<VocabularyDuplicateGroup>(), 0, 0);
        }

        take = Math.Clamp(take, 1, 100);
        skip = Math.Max(0, skip);
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var groups = await ScanDuplicateGroupsAsync(db, userId, VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm), ct);

        var parts = groups.SelectMany(group => group.MergeParts).ToList();
        return new VocabularyDuplicateScanResult(
            groups.Skip(skip).Take(take).ToList(),
            groups.Count,
            groups.Sum(group => group.Words.Count - 1),
            parts.Count,
            parts.Sum(part => part.RemovableCount),
            groups.Count(group => group.EffectiveRisk == VocabularyDuplicateRisk.Review),
            groups.Count(group => group.EffectiveRisk == VocabularyDuplicateRisk.Blocked));
    }

    /// <summary>
    /// The learner's duplicate groups to review, as the AI sees them (docs/duplicate-merge-ai-plan.md):
    /// each copy's fields plus its sense clues, the titles of the learner's resources that hold it
    /// and one of the learner's example sentences for it. Groups are keyed by their normalized term.
    /// </summary>
    public async Task<IReadOnlyList<VocabularyDuplicateAiGroup>> GetDuplicateGroupsForAiAsync(
        CancellationToken ct = default, string? userProfileId = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("GetDuplicateGroupsForAiAsync called without an active user — returning no groups.");
            return [];
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var groups = (await ScanDuplicateGroupsAsync(db, userId, null, ct))
            .Where(group => group.EffectiveRisk == VocabularyDuplicateRisk.Review)
            .ToList();
        if (groups.Count == 0)
            return [];

        var ids = groups.SelectMany(group => group.Words.Select(info => info.Word.Id)).ToArray();
        var titles = (await db.ResourceVocabularyMappings.AsNoTracking()
                .Where(mapping => ids.Contains(mapping.VocabularyWordId) && mapping.Resource.UserProfileId == userId)
                .Select(mapping => new { mapping.VocabularyWordId, mapping.Resource.Title })
                .ToListAsync(ct))
            .Where(mapping => !string.IsNullOrWhiteSpace(mapping.Title))
            .GroupBy(mapping => mapping.VocabularyWordId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => group.Select(mapping => mapping.Title!.Trim()).Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal).Take(3).ToArray(),
                StringComparer.Ordinal);
        var examples = (await db.ExampleSentences.AsNoTracking().OwnedBy(userId)
                .Where(sentence => ids.Contains(sentence.VocabularyWordId) && !sentence.IsFlagged)
                .Select(sentence => new { sentence.VocabularyWordId, sentence.TargetSentence, sentence.NativeSentence, sentence.IsCore, sentence.CreatedAt })
                .ToListAsync(ct))
            .GroupBy(sentence => sentence.VocabularyWordId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group =>
                {
                    var best = group.OrderByDescending(sentence => sentence.IsCore).ThenBy(sentence => sentence.CreatedAt).First();
                    return string.IsNullOrWhiteSpace(best.NativeSentence)
                        ? best.TargetSentence.Trim()
                        : $"{best.TargetSentence.Trim()} ({best.NativeSentence.Trim()})";
                },
                StringComparer.Ordinal);

        return groups.Select(group => new VocabularyDuplicateAiGroup(group.NormalizedTerm, group.DisplayTerm,
                group.Words.Select(info => new VocabularyDuplicateAiCopy(
                    info.Word.Id,
                    info.Word.NativeLanguageTerm?.Trim() ?? string.Empty,
                    info.Word.Lemma,
                    info.Word.PartOfSpeech is { } partOfSpeech ? VocabularyPartOfSpeechTokens.ToToken(partOfSpeech) : null,
                    info.Word.LexicalUnitType.ToString(),
                    info.Word.Language,
                    Snippet(info.Word.MnemonicText, 160),
                    examples.GetValueOrDefault(info.Word.Id),
                    titles.GetValueOrDefault(info.Word.Id) ?? []))
                    .ToArray()))
            .ToArray();

        static string? Snippet(string? text, int length) => string.IsNullOrWhiteSpace(text) ? null
            : text.Trim().Length <= length ? text.Trim() : text.Trim()[..length];
    }

    /// <summary>
    /// Every duplicate group of the learner's own words (the one ownership rule, with or without a
    /// resource), rated as docs/duplicate-merge-plan.md describes: the keeper is the first copy in
    /// merge order the merge can keep, removable copies are those no other learner's data uses, and
    /// a group is safe when merging loses nothing. Groups to review come first, then those that
    /// cannot merge, then the safe ones.
    /// </summary>
    private static async Task<List<VocabularyDuplicateGroup>> ScanDuplicateGroupsAsync(
        ApplicationDbContext db, string userId, string? focusKey, CancellationToken ct)
    {
        var words = await db.VocabularyWords.AsNoTracking().OwnedBy(userId)
            .Where(word => word.TargetLanguageTerm != null)
            .ToListAsync(ct);
        var candidateGroups = words
            .Select(word => (Word: word, Key: VocabularyDuplicatePolicy.BuildTargetKey(word)))
            .Where(item => !string.IsNullOrWhiteSpace(item.Key))
            .Where(item => string.IsNullOrWhiteSpace(focusKey) || item.Key == focusKey)
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .ToList();
        if (candidateGroups.Count == 0)
            return [];
        // Copies the learner (or the AI) kept apart stay hidden until a new copy of the term
        // arrives (docs/duplicate-merge-ai-plan.md); an undone decision no longer hides them.
        var keptApart = (await db.VocabularyDuplicateDecisions.AsNoTracking()
                .Where(decision => decision.UserProfileId == userId
                    && decision.Kind == VocabularyDuplicateDecisionKind.KeptApart && decision.UndoneAt == null)
                .ToListAsync(ct))
            .ToLookup(decision => decision.TermKey, decision => decision.CopyIdList.ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
        candidateGroups = candidateGroups
            .Where(group => !keptApart[group.Key].Any(copies => group.All(item => copies.Contains(item.Word.Id))))
            .ToList();
        if (candidateGroups.Count == 0)
            return [];

        var ids = candidateGroups.SelectMany(group => group.Select(item => item.Word.Id)).ToArray();
        var userResourceIds = await db.LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == userId)
            .Select(resource => resource.Id)
            .ToListAsync(ct);
        var resourceCounts = (await db.ResourceVocabularyMappings.AsNoTracking()
                .Where(mapping => ids.Contains(mapping.VocabularyWordId) && userResourceIds.Contains(mapping.ResourceId))
                .Select(mapping => new { mapping.VocabularyWordId, mapping.ResourceId })
                .ToListAsync(ct))
            .GroupBy(mapping => mapping.VocabularyWordId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(mapping => mapping.ResourceId).Distinct().Count(),
                StringComparer.Ordinal);
        var shared = await GetDeleteWordIdsWithOtherUserReferencesAsync(db, ids, userId, userResourceIds, ct);
        // The learner's own history on each copy (the keeper is the copy they have learned).
        var history = (await db.VocabularyProgresses.AsNoTracking()
                .Where(progress => progress.UserId == userId && ids.Contains(progress.VocabularyWordId))
                .Select(progress => new { progress.VocabularyWordId, progress.MasteryScore, progress.TotalAttempts })
                .ToListAsync(ct))
            .GroupBy(progress => progress.VocabularyWordId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => (Mastery: (double)group.Max(progress => progress.MasteryScore),
                    Attempts: group.Sum(progress => progress.TotalAttempts)),
                StringComparer.Ordinal);

        var groups = new List<VocabularyDuplicateGroup>();
        foreach (var candidate in candidateGroups)
        {
            var copies = VocabularyDuplicateGroup.OrderWordsByMergePreference(candidate.Select(item =>
                new VocabularyDuplicateWordInfo(item.Word, resourceCounts.GetValueOrDefault(item.Word.Id),
                    EncodingScoreHelper.CalculateWithLabel(item.Word, 0).Score,
                    shared.Contains(item.Word.Id),
                    history.GetValueOrDefault(item.Word.Id).Mastery,
                    history.GetValueOrDefault(item.Word.Id).Attempts)));
            var keeper = copies.FirstOrDefault(info => !shared.Contains(info.Word.Id));
            var removable = keeper is null ? [] : copies
                .Where(info => info != keeper && !shared.Contains(info.Word.Id))
                .Select(info => info.Word.Id)
                .ToArray();
            // Every copy counts, the shared ones too: a merge keeps them but moves the learner's
            // links and history on them to the keeper, so a different meaning there is a loss too.
            var differences = keeper is null
                ? Array.Empty<VocabularyDuplicateDifference>()
                : VocabularyDuplicatePolicy.Differences(copies.Select(info => info.Word).ToArray());
            var (risk, blockedReason) = keeper is null
                ? (VocabularyDuplicateRisk.Blocked, "Vocabulary_DuplicatesAllShared")
                : removable.Length == 0
                    ? (VocabularyDuplicateRisk.Blocked, "Vocabulary_DuplicatesOthersShared")
                    : differences.Count > 0
                        ? (VocabularyDuplicateRisk.Review, (string?)null)
                        : (VocabularyDuplicateRisk.Safe, (string?)null);
            // The merges that lose nothing: each set of identical copies with one to keep and one
            // to remove (the whole group when it is safe).
            var parts = risk == VocabularyDuplicateRisk.Blocked ? Array.Empty<VocabularyDuplicateMergePart>()
                : VocabularyDuplicatePolicy.SameWordSets(copies, info => info.Word)
                    .Select(set => (Keeper: set.FirstOrDefault(info => !info.UsedByOthers), Set: set))
                    .Where(part => part.Keeper is not null
                        && part.Set.Any(info => info != part.Keeper && !info.UsedByOthers))
                    .Select(part => new VocabularyDuplicateMergePart(part.Keeper!.Word.Id,
                        part.Set.Where(info => info != part.Keeper).Select(info => info.Word.Id).ToArray(),
                        part.Set.Where(info => info != part.Keeper && !info.UsedByOthers)
                            .Select(info => info.Word.Id).ToArray()))
                    .ToArray();
            groups.Add(new VocabularyDuplicateGroup(
                candidate.Key,
                copies.First().Word.TargetLanguageTerm?.Trim() ?? candidate.Key,
                copies,
                risk == VocabularyDuplicateRisk.Safe,
                blockedReason,
                risk,
                keeper?.Word.Id,
                removable,
                differences,
                parts));
        }

        return groups
            .OrderBy(group => group.EffectiveRisk switch
            {
                VocabularyDuplicateRisk.Review => 0,
                VocabularyDuplicateRisk.Blocked => 1,
                _ => 2
            })
            .ThenByDescending(group => group.Words.Count)
            .ThenBy(group => group.DisplayTerm, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// "Merge all": every merge that loses nothing (all pages, docs/duplicate-merge-plan.md): each
    /// safe group, and each set of identical copies inside a group to review
    /// (<see cref="VocabularyDuplicateGroup.MergeParts"/>), each in its own transaction into its
    /// keeper; sync runs once at the end. A merge that is refused is reported with its reason.
    /// </summary>
    /// <param name="focusTerm">Only this term's group (a page focused on one word), or every group.</param>
    /// <param name="leaveOut">
    /// Copies the learner left out or skipped on the page: a merge never takes them (one whose
    /// keeper is left out is not made).
    /// </param>
    /// <param name="keepers">Copies the learner chose to keep: a merge that holds one keeps it.</param>
    public async Task<VocabularyMergeAllResult> MergeSafeDuplicateGroupsAsync(
        CancellationToken ct = default, string? userProfileId = null, string? focusTerm = null,
        IReadOnlyCollection<string>? leaveOut = null, IReadOnlyCollection<string>? keepers = null)
    {
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("MergeSafeDuplicateGroupsAsync called without an active user — merging nothing.");
            return VocabularyMergeAllResult.None;
        }

        List<(VocabularyDuplicateGroup Group, VocabularyDuplicateMergePart Part)> safe;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            safe = (await ScanDuplicateGroupsAsync(db, userId,
                    VocabularyDuplicatePolicy.NormalizeTargetTerm(focusTerm), ct))
                .SelectMany(group => group.MergeParts
                    .Select(part => VocabularyDuplicatePolicy.ForPage(part, leaveOut, keepers))
                    .OfType<VocabularyDuplicateMergePart>()
                    .Select(part => (Group: group, Part: part)))
                .ToList();
        }

        var merged = 0;
        var removed = 0;
        var refused = new List<(string DisplayTerm, string RefusalKey)>();
        foreach (var (group, part) in safe)
        {
            // Cancelled: stop between merges and still report (and sync) the ones already made.
            if (ct.IsCancellationRequested)
                break;
            // A copy another learner uses stays, but the learner's own links and history on it
            // still move to the keeper.
            VocabularyMergeResult result;
            try
            {
                result = await MergeWithoutSyncAsync(part.KeeperId, part.OtherIds.ToList(), userId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Each group merges in its own transaction: one that fails is reported and the
                // others still merge (and the ones already merged still sync).
                _logger.LogError(ex, "Merge all: the duplicate group {Term} did not merge.", group.NormalizedTerm);
                refused.Add((group.DisplayTerm, "Vocabulary_MergeFailed"));
                continue;
            }
            if (result.Changed)
            {
                merged++;
                removed += result.Deleted;
            }
            else
            {
                refused.Add((group.DisplayTerm, result.RefusalKey ?? "Vocabulary_MergeRefusedNothingToMove"));
            }
        }

        if (merged > 0)
            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        _logger.LogInformation(
            "Merge all: {Merged} of {Safe} safe duplicate merges made, {Removed} copies removed, {Refused} refused, cancelled {Cancelled}.",
            merged, safe.Count, removed, refused.Count, ct.IsCancellationRequested);
        return new VocabularyMergeAllResult(merged, removed, refused);
    }

    /// <summary>
    /// Get learning resources that contain a specific vocabulary word
    /// </summary>
    public async Task<List<LearningResource>> GetResourcesContainingWordAsync(string vocabularyWordId)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.LearningResources
            .Where(lr => db.ResourceVocabularyMappings
                .Any(rvm => rvm.VocabularyWordId == vocabularyWordId && rvm.ResourceId == lr.Id))
            .ToListAsync();
    }

    /// <summary>
    /// Check if a learning resource exists with the same MediaUrl (YouTube URL)
    /// </summary>
    public async Task<LearningResource?> FindDuplicateByMediaUrlAsync(string mediaUrl)
    {
        if (string.IsNullOrWhiteSpace(mediaUrl))
            return null;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var normalizedUrl = mediaUrl.Trim().ToLower();

        return await db.LearningResources
            .FirstOrDefaultAsync(lr =>
                lr.MediaUrl != null &&
                lr.MediaUrl.Trim().ToLower() == normalizedUrl);
    }

    /// <summary>
    /// Bulk update lemma values for the learner's words (<paramref name="userProfileId"/>, else
    /// the active one); another learner's or no one's word is left alone. Nothing with no learner.
    /// </summary>
    public async Task<int> BulkUpdateLemmasAsync(Dictionary<string, string> wordIdToLemma,
        string? userProfileId = null)
    {
        if (wordIdToLemma == null || !wordIdToLemma.Any())
            return 0;
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("BulkUpdateLemmasAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return 0;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        int updated = 0;
        foreach (var (wordId, lemma) in wordIdToLemma)
        {
            var word = await db.VocabularyWords.OwnedBy(userId).FirstOrDefaultAsync(w => w.Id == wordId);
            if (word != null)
            {
                word.Lemma = lemma;
                word.UpdatedAt = DateTime.UtcNow;
                updated++;
            }
        }

        if (updated > 0)
            await db.SaveChangesAsync();

        return updated;
    }

    /// <summary>
    /// Bulk set the Language property on the learner's words (<paramref name="userProfileId"/>,
    /// else the active one); another learner's or no one's word is left alone.
    /// Returns the number of words updated.
    /// </summary>
    public async Task<int> BulkSetLanguageAsync(List<string> vocabularyWordIds, string language,
        string? userProfileId = null)
    {
        if (vocabularyWordIds == null || vocabularyWordIds.Count == 0 || string.IsNullOrWhiteSpace(language))
            return 0;
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("BulkSetLanguageAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return 0;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var updated = await InTransactionAsync(db, async () =>
            {
                var words = await db.VocabularyWords.OwnedBy(userId)
                    .Where(vw => vocabularyWordIds.Contains(vw.Id))
                    .ToListAsync();

                var now = DateTime.UtcNow;
                foreach (var word in words)
                {
                    word.Language = language;
                    word.UpdatedAt = now;
                }

                await db.SaveChangesAsync();
                // A word in the My Words list of its old language moves to the new one's.
                await MyWordsLinks.EnsureAsync(db, userId, words.Select(word => word.Id), null, CancellationToken.None);
                return (true, words.Count);
            });

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return updated;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error bulk setting vocabulary word language");
            return 0;
        }
    }

    /// <summary>
    /// Bulk add tags (additive, deduped, case-insensitive) to multiple vocabulary words.
    /// Existing tags on each word are preserved; new tags are merged in. Only the learner's words
    /// (<paramref name="userProfileId"/>, else the active one) change.
    /// Returns the number of words updated.
    /// </summary>
    public async Task<int> BulkAddTagsAsync(List<string> vocabularyWordIds, IEnumerable<string> tagsToAdd,
        string? userProfileId = null)
    {
        if (vocabularyWordIds == null || vocabularyWordIds.Count == 0 || tagsToAdd == null)
            return 0;
        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("BulkAddTagsAsync called without an active user — refusing write to prevent cross-tenant data changes.");
            return 0;
        }

        var normalizedNewTags = tagsToAdd
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalizedNewTags.Count == 0)
            return 0;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var words = await db.VocabularyWords.OwnedBy(userId)
                .Where(vw => vocabularyWordIds.Contains(vw.Id))
                .ToListAsync();

            var now = DateTime.UtcNow;
            int updated = 0;
            foreach (var word in words)
            {
                var existing = (word.Tags ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToList();

                bool changed = false;
                foreach (var tag in normalizedNewTags)
                {
                    if (!existing.Any(e => string.Equals(e, tag, StringComparison.OrdinalIgnoreCase)))
                    {
                        existing.Add(tag);
                        changed = true;
                    }
                }

                if (changed)
                {
                    word.Tags = string.Join(", ", existing);
                    word.UpdatedAt = now;
                    updated++;
                }
            }

            if (updated > 0)
                await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return updated;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error bulk adding tags to vocabulary words");
            return 0;
        }
    }

    /// <summary>
    /// Merge duplicate vocabulary words into the keeper. Reassigns all resource mappings, then — critically —
    /// PRESERVES learning history: every <see cref="VocabularyProgress"/> and per-attempt
    /// <see cref="VocabularyLearningContext"/> belonging to a duplicate is folded into the keeper instead of
    /// being destroyed by the database's ON DELETE CASCADE.
    ///
    /// Mastery is recalculated "as if it had always been one word" by re-parenting every learning context to
    /// the keeper and replaying them chronologically through <see cref="VocabularyMasteryCalculator"/> (the same
    /// engine the live attempt path uses). Progress is merged PER USER — each user keeps exactly one combined
    /// keeper record; users are never collapsed together.
    /// </summary>
    public async Task<int> MergeVocabularyWordsAsync(string keeperWordId, List<string> deleteWordIds,
        CancellationToken ct = default, string? userProfileId = null) =>
        (await MergeVocabularyWordsWithResultAsync(keeperWordId, deleteWordIds, ct, userProfileId)).Deleted;

    /// <summary>
    /// <see cref="MergeVocabularyWordsAsync"/>, also saying whether anything was saved: a copy
    /// another learner's data still references is kept, yet its links and history still move
    /// to the keeper, so zero deleted words can still be a committed change. The learner is
    /// <paramref name="userProfileId"/>, else the active one; with none nothing changes.
    /// </summary>
    public async Task<VocabularyMergeResult> MergeVocabularyWordsWithResultAsync(string keeperWordId,
        List<string> deleteWordIds, CancellationToken ct = default, string? userProfileId = null)
    {
        if (string.IsNullOrWhiteSpace(keeperWordId) || deleteWordIds == null || !deleteWordIds.Any())
            return VocabularyMergeResult.None;

        // Never let the keeper appear in its own delete list.
        deleteWordIds = deleteWordIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != keeperWordId).Distinct().ToList();
        if (!deleteWordIds.Any())
            return VocabularyMergeResult.None;

        var userId = ResolveUserId(userProfileId);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("MergeVocabularyWordsAsync called without an active user — refusing to merge to prevent cross-tenant data changes.");
            return VocabularyMergeResult.None;
        }

        var result = await MergeWithoutSyncAsync(keeperWordId, deleteWordIds, userId, ct);
        if (result.Changed)
            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        return result;
    }

    /// <summary>One merge in its own serializable transaction, without asking for a sync.</summary>
    private async Task<VocabularyMergeResult> MergeWithoutSyncAsync(string keeperWordId,
        List<string> deleteWordIds, string userId, CancellationToken ct)
    {
        deleteWordIds = deleteWordIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != keeperWordId).Distinct().ToList();
        if (string.IsNullOrWhiteSpace(keeperWordId) || deleteWordIds.Count == 0)
            return VocabularyMergeResult.Refused("Vocabulary_MergeRefusedNothingToMove");

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Moving progress between copies is not learning: no stage change is recorded.
        db.RecordsStageChanges = false;
        // The ownership and sharing checks and every write run in one serializable transaction
        // (inside the execution strategy, which may run it again from a clean context), so a row
        // another learner adds meanwhile is never merged away or cascaded.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, ct);
            var merged = await MergeWithinTransactionAsync(db, keeperWordId, deleteWordIds, userId, ct);
            if (merged.Changed)
                await transaction.CommitAsync(ct);
            return merged;
        });
    }

    /// <summary>
    /// One merge in the caller's open transaction on <paramref name="db"/>, saved but not
    /// committed, with no sync asked for: the device sync endpoint runs a synced merge in the
    /// transaction that records the change. The caller opens it serializable, as
    /// <see cref="MergeWithoutSyncAsync"/> does, and commits only when the result changed.
    /// </summary>
    public async Task<VocabularyMergeResult> MergeInCallerTransactionAsync(ApplicationDbContext db,
        string keeperWordId, IReadOnlyCollection<string> deleteWordIds, string userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var copies = deleteWordIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != keeperWordId)
            .Distinct(StringComparer.Ordinal).ToList();
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(keeperWordId) || copies.Count == 0)
            return VocabularyMergeResult.Refused("Vocabulary_MergeRefusedNothingToMove");
        var recorded = db.RecordsStageChanges;
        // Moving progress between copies is not learning: no stage change is recorded.
        db.RecordsStageChanges = false;
        try
        {
            return await MergeWithinTransactionAsync(db, keeperWordId, copies, userId, ct);
        }
        finally
        {
            db.RecordsStageChanges = recorded;
        }
    }

    private async Task<VocabularyMergeResult> MergeWithinTransactionAsync(ApplicationDbContext db,
        string keeperWordId, List<string> deleteWordIds, string userId, CancellationToken ct)
    {
        // B69: a word that is not recorded to the learner (VocabularyWordOwnership.OwnedByAsync,
        // the one rule every client uses) is never merged. The field merge would hand its memory aids
        // to the keeper, and the delete would remove a row the learner does not own; a keeper
        // that is not theirs would receive their aids. FindDuplicateVocabularyGroupsAsync marks
        // such groups as blocked.
        string[] requested = [keeperWordId, .. deleteWordIds];
        var existing = await db.VocabularyWords.AsNoTracking()
            .Where(word => requested.Contains(word.Id))
            .Select(word => word.Id)
            .ToListAsync(ct);
        var ownedWords = await VocabularyWordOwnership.OwnedByAsync(db, existing, userId, ct);
        var notOwned = existing.Count(id => !ownedWords.Contains(id));
        if (notOwned > 0)
        {
            _logger.LogWarning(
                "MergeVocabularyWordsAsync refused: {Count} copies are not active user {UserId}'s.",
                notOwned, userId);
            return VocabularyMergeResult.Refused("Vocabulary_MergeRefusedNotYours");
        }

        int deleted = 0;
        bool changed = false;
        var userResourceIds = await db.LearningResources
            .Where(r => r.UserProfileId == userId)
            .Select(r => r.Id)
            .ToListAsync(ct);

        // Get current-user mappings for the keeper to avoid duplicate resource links. A word is the
        // learner's by its recorded owner, so a keeper in none of their resources still merges.
        var keeperResourceIds = await db.ResourceVocabularyMappings
            .Where(m => m.VocabularyWordId == keeperWordId && userResourceIds.Contains(m.ResourceId))
            .Select(m => m.ResourceId)
            .ToListAsync(ct);

        var keeperHasOtherUserReferences = (await GetDeleteWordIdsWithOtherUserReferencesAsync(
                db, new[] { keeperWordId }, userId, userResourceIds, ct))
            .Contains(keeperWordId);
        if (keeperHasOtherUserReferences)
        {
            _logger.LogWarning(
                "MergeVocabularyWordsAsync keeper word {KeeperWordId} is shared outside active user {UserId} — refusing to merge to prevent cross-tenant artifact leaks.",
                keeperWordId, userId);
            return VocabularyMergeResult.Refused("Vocabulary_MergeRefusedKeeperShared");
        }

        var deleteWordIdsWithUnownedArtifacts = await GetDeleteWordIdsWithUnownedArtifactsAsync(db, deleteWordIds, userId, ct);
        var mergeableDeleteWordIds = deleteWordIds
            .Where(id => !deleteWordIdsWithUnownedArtifacts.Contains(id))
            .ToList();
        if (mergeableDeleteWordIds.Count == 0)
        {
            _logger.LogWarning(
                "MergeVocabularyWordsAsync found only unowned-artifact-linked duplicates for active user {UserId} — refusing to merge to avoid orphaning data.",
                userId);
            return VocabularyMergeResult.Refused("Vocabulary_MergeRefusedNothingToMove");
        }

        foreach (var deleteId in mergeableDeleteWordIds)
        {
            // Reassign only the active user's resource mappings from the duplicate to the keeper.
            var mappingsToReassign = await db.ResourceVocabularyMappings
                .Where(m => m.VocabularyWordId == deleteId && userResourceIds.Contains(m.ResourceId))
                .ToListAsync(ct);

            foreach (var mapping in mappingsToReassign)
            {
                if (!keeperResourceIds.Contains(mapping.ResourceId))
                {
                    db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                    {
                        Id = Guid.NewGuid().ToString(),
                        ResourceId = mapping.ResourceId,
                        VocabularyWordId = keeperWordId
                    });
                    keeperResourceIds.Add(mapping.ResourceId);
                }
                db.ResourceVocabularyMappings.Remove(mapping);
                changed = true;
            }
        }

        var deleteWordIdsWithOtherUserReferences = await GetDeleteWordIdsWithOtherUserReferencesAsync(
            db, mergeableDeleteWordIds, userId, userResourceIds, ct);
        var unsharedDeleteWordIds = mergeableDeleteWordIds
            .Where(id => !deleteWordIdsWithOtherUserReferences.Contains(id))
            .ToList();

        // Preserve + recombine learning history before the words (and their cascade) are removed.
        changed |= await MergeVocabularyWordFieldsAsync(db, keeperWordId, unsharedDeleteWordIds, ownedWords, ct);
        changed |= await MergeLearningProgressAsync(db, keeperWordId, mergeableDeleteWordIds, userId, ct);
        changed |= await ReparentDependentVocabularyArtifactsAsync(db, keeperWordId, mergeableDeleteWordIds, unsharedDeleteWordIds, userId, ct);

        var removedWordIds = new List<string>();
        foreach (var deleteId in mergeableDeleteWordIds)
        {
            if (deleteWordIdsWithOtherUserReferences.Contains(deleteId))
                continue;

            var word = await db.VocabularyWords.FindAsync(new object[] { deleteId }, ct);
            if (word != null)
            {
                db.VocabularyWords.Remove(word);
                removedWordIds.Add(deleteId);
                deleted++;
                changed = true;
            }
        }

        if (changed)
        {
            // One SaveChanges inside the caller's transaction (mapping reassignment, history
            // merge, word deletes). EF's FK-aware command ordering updates the re-parented
            // contexts before deleting the old duplicate progress rows, so no learning history
            // is lost to the cascade.
            await db.SaveChangesAsync(ct);
            await RecordWordMergesAsync(db, keeperWordId, removedWordIds, userId, ct);
            await MyWordsLinks.EnsureAsync(db, userId, [keeperWordId], null, ct);
        }

        return new VocabularyMergeResult(deleted, changed);
    }

    /// <summary>
    /// On the server (PostgreSQL), remembers which word each removed copy went into, and moves any
    /// earlier copy that went into one of them on to the keeper, so the device sync endpoints can
    /// apply an answer a device made offline on a copy to the word that has its history now
    /// (migration AddSyncWordMerge). Devices' SQLite databases have no such table and need none.
    /// </summary>
    private static async Task RecordWordMergesAsync(ApplicationDbContext db, string keeperWordId,
        IReadOnlyCollection<string> removedWordIds, string userId, CancellationToken ct)
    {
        if (removedWordIds.Count == 0
            || db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) != true)
            return;
        // A database made from the model without the migrations (EnsureCreated, in tests) has no
        // device sync tables, and no device syncs with it.
        var hasTable = await db.Database.SqlQueryRaw<bool>(
            "SELECT to_regclass('\"SyncWordMerge\"') IS NOT NULL AS \"Value\"").SingleAsync(ct);
        if (!hasTable)
            return;
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlAsync($"""
            UPDATE "SyncWordMerge" SET "KeeperId" = {keeperWordId}
            WHERE "OwnerId" = {userId} AND "KeeperId" = ANY({removedWordIds.ToArray()})
            """, ct);
        foreach (var removed in removedWordIds)
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "SyncWordMerge" ("MergedId", "KeeperId", "OwnerId", "MergedAt")
                VALUES ({removed}, {keeperWordId}, {userId}, {now})
                ON CONFLICT ("MergedId") DO UPDATE SET "KeeperId" = excluded."KeeperId", "MergedAt" = excluded."MergedAt"
                WHERE "SyncWordMerge"."OwnerId" = excluded."OwnerId"
                """, ct);
    }

    private static async Task<bool> ReparentDependentVocabularyArtifactsAsync(
        ApplicationDbContext db,
        string keeperWordId,
        IReadOnlyCollection<string> deleteWordIds,
        IReadOnlyCollection<string> unsharedDeleteWordIds,
        string userId,
        CancellationToken ct)
    {
        if (deleteWordIds.Count == 0)
            return false;

        var changed = false;

        // A sentence is the learner's by its own recorded owner (the one ownership rule), not by
        // the resource it came from: their AI and hand-written sentences with no resource move to
        // the keeper too, and another learner's sentence on the learner's resource never does.
        var examples = await db.ExampleSentences.OwnedBy(userId)
            .Where(e => deleteWordIds.Contains(e.VocabularyWordId))
            .ToListAsync(ct);
        foreach (var example in examples)
        {
            example.VocabularyWordId = keeperWordId;
            example.UpdatedAt = DateTime.UtcNow;
            changed = true;
        }

        // Daily Review rows follow the word; two rows of one word are visited as one
        // (DailyReviewRules.OnePerWord). The time stays that of the last visit: moving a row is no
        // edit, and a visit made offline before this has to win over it.
        foreach (var review in await db.DailyReviewWords
                     .Where(row => row.UserProfileId == userId && deleteWordIds.Contains(row.VocabularyWordId)).ToListAsync(ct))
        {
            review.VocabularyWordId = keeperWordId;
            changed = true;
        }
        foreach (var answer in await db.DailyReviewAnswers
                     .Where(row => row.UserProfileId == userId && deleteWordIds.Contains(row.VocabularyWordId)).ToListAsync(ct))
        {
            answer.VocabularyWordId = keeperWordId;
            changed = true;
        }

        var minimalPairAttempts = await db.MinimalPairAttempts
            .Where(a => a.UserId == userId && (deleteWordIds.Contains(a.PromptWordId) || deleteWordIds.Contains(a.SelectedWordId)))
            .ToListAsync(ct);
        foreach (var attempt in minimalPairAttempts)
        {
            if (deleteWordIds.Contains(attempt.PromptWordId))
                attempt.PromptWordId = keeperWordId;

            if (deleteWordIds.Contains(attempt.SelectedWordId))
                attempt.SelectedWordId = keeperWordId;

            changed = true;
        }

        // Only the pairs of the words being merged: a moved pair can land only on one of these
        // (merge all runs this once per group).
        var mergedWordIds = deleteWordIds.Append(keeperWordId).Distinct(StringComparer.Ordinal).ToList();
        var allUserMinimalPairs = await db.MinimalPairs
            .Where(p => p.UserId == userId
                && (mergedWordIds.Contains(p.VocabularyWordAId) || mergedWordIds.Contains(p.VocabularyWordBId)))
            .ToListAsync(ct);
        var minimalPairByKey = allUserMinimalPairs
            .ToDictionary(pair => BuildPairKey(pair.VocabularyWordAId, pair.VocabularyWordBId), StringComparer.Ordinal);
        var minimalPairs = allUserMinimalPairs
            .Where(p => deleteWordIds.Contains(p.VocabularyWordAId) || deleteWordIds.Contains(p.VocabularyWordBId))
            .ToList();
        foreach (var pair in minimalPairs)
        {
            minimalPairByKey.Remove(BuildPairKey(pair.VocabularyWordAId, pair.VocabularyWordBId));
            var wordAId = deleteWordIds.Contains(pair.VocabularyWordAId) ? keeperWordId : pair.VocabularyWordAId;
            var wordBId = deleteWordIds.Contains(pair.VocabularyWordBId) ? keeperWordId : pair.VocabularyWordBId;
            (wordAId, wordBId) = NormalizePairOrder(wordAId, wordBId);

            if (wordAId == wordBId)
            {
                var attemptsToRemove = await db.MinimalPairAttempts
                    .Where(a => a.PairId == pair.Id)
                    .ToListAsync(ct);
                db.MinimalPairAttempts.RemoveRange(attemptsToRemove);
                db.MinimalPairs.Remove(pair);
                changed = true;
                continue;
            }

            var targetKey = BuildPairKey(wordAId, wordBId);
            minimalPairByKey.TryGetValue(targetKey, out var existingPair);

            if (existingPair != null)
            {
                var attemptsToMove = await db.MinimalPairAttempts
                    .Where(a => a.PairId == pair.Id)
                    .ToListAsync(ct);
                foreach (var attempt in attemptsToMove)
                    attempt.PairId = existingPair.Id;

                db.MinimalPairs.Remove(pair);
            }
            else
            {
                pair.VocabularyWordAId = wordAId;
                pair.VocabularyWordBId = wordBId;
                pair.UpdatedAt = DateTime.UtcNow;
                minimalPairByKey[targetKey] = pair;
            }

            changed = true;
        }

        if (unsharedDeleteWordIds.Count > 0)
        {
            // Only the links of the words being merged: a moved link can land only on one of these.
            var linkedWordIds = unsharedDeleteWordIds.Append(keeperWordId)
                .Distinct(StringComparer.Ordinal).ToList();
            var allPhraseConstituents = await db.PhraseConstituents
                .Where(pc => linkedWordIds.Contains(pc.PhraseWordId)
                    || (pc.ConstituentWordId != null && linkedWordIds.Contains(pc.ConstituentWordId)))
                .ToListAsync(ct);
            var phraseConstituentByKey = allPhraseConstituents
                .GroupBy(pc => BuildPhraseConstituentKey(pc.PhraseWordId, pc.ConstituentWordId), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var phraseConstituents = allPhraseConstituents
                .Where(pc => unsharedDeleteWordIds.Contains(pc.PhraseWordId) || (pc.ConstituentWordId != null && unsharedDeleteWordIds.Contains(pc.ConstituentWordId)))
                .ToList();
            foreach (var phraseConstituent in phraseConstituents)
            {
                phraseConstituentByKey.Remove(BuildPhraseConstituentKey(phraseConstituent.PhraseWordId, phraseConstituent.ConstituentWordId));
                var phraseWordId = unsharedDeleteWordIds.Contains(phraseConstituent.PhraseWordId)
                    ? keeperWordId
                    : phraseConstituent.PhraseWordId;
                var constituentWordId = phraseConstituent.ConstituentWordId != null && unsharedDeleteWordIds.Contains(phraseConstituent.ConstituentWordId)
                    ? keeperWordId
                    : phraseConstituent.ConstituentWordId;

                var targetKey = BuildPhraseConstituentKey(phraseWordId, constituentWordId);
                phraseConstituentByKey.TryGetValue(targetKey, out var existingLink);

                // A phrase copy whose part is another copy of the same word (the review group of
                // a phrase and a word): the link would point the keeper at itself.
                if (existingLink != null || phraseWordId == constituentWordId)
                {
                    db.PhraseConstituents.Remove(phraseConstituent);
                }
                else
                {
                    phraseConstituent.PhraseWordId = phraseWordId;
                    phraseConstituent.ConstituentWordId = constituentWordId;
                    phraseConstituentByKey[targetKey] = phraseConstituent;
                }

                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Copies fields the keeper lacks from the duplicates. Only between the learner's own words
    /// (<paramref name="learnersWords"/>, B69): another learner's memory aids never move.
    /// </summary>
    private static async Task<bool> MergeVocabularyWordFieldsAsync(
        ApplicationDbContext db,
        string keeperWordId,
        IReadOnlyCollection<string> deleteWordIds,
        IReadOnlySet<string> learnersWords,
        CancellationToken ct)
    {
        if (!learnersWords.Contains(keeperWordId) || deleteWordIds.Count == 0)
            return false;
        var keeper = await db.VocabularyWords.FirstOrDefaultAsync(w => w.Id == keeperWordId, ct);
        if (keeper == null)
            return false;

        var ownDuplicates = deleteWordIds.Where(learnersWords.Contains).ToArray();
        // In the caller's (merge preference) order, so a field comes from the same copy everywhere.
        var duplicates = (await db.VocabularyWords
                .Where(w => ownDuplicates.Contains(w.Id))
                .ToListAsync(ct))
            .OrderBy(w => Array.IndexOf(ownDuplicates, w.Id))
            .ToList();

        var changed = false;
        foreach (var duplicate in duplicates)
        {
            // An empty meaning is no difference (VocabularyDuplicatePolicy.Differences): it is filled here.
            changed |= CopyIfMissing(() => keeper.NativeLanguageTerm, value => keeper.NativeLanguageTerm = value,
                duplicate.NativeLanguageTerm);
            changed |= CopyIfMissing(() => keeper.Lemma, value => keeper.Lemma = value, duplicate.Lemma);
            if (keeper.PartOfSpeech is null or VocabularyPartOfSpeech.Unknown
                && duplicate.PartOfSpeech is not (null or VocabularyPartOfSpeech.Unknown))
            {
                keeper.PartOfSpeech = duplicate.PartOfSpeech;
                changed = true;
            }
            // Every copy's tags, once each (the "a, b" form BulkAddTagsAsync writes).
            var tags = (keeper.Tags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var added = (duplicate.Tags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(tag => !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (added.Count > 0)
            {
                keeper.Tags = string.Join(", ", tags.Concat(added));
                changed = true;
            }
            changed |= CopyIfMissing(() => keeper.MnemonicText, value => keeper.MnemonicText = value, duplicate.MnemonicText);
            changed |= CopyIfMissing(() => keeper.MnemonicImageUri, value => keeper.MnemonicImageUri = value, duplicate.MnemonicImageUri);
            changed |= CopyIfMissing(() => keeper.AudioPronunciationUri, value => keeper.AudioPronunciationUri = value, duplicate.AudioPronunciationUri);

            if (keeper.LexicalUnitType == LexicalUnitType.Unknown && duplicate.LexicalUnitType != LexicalUnitType.Unknown)
            {
                keeper.LexicalUnitType = duplicate.LexicalUnitType;
                changed = true;
            }

            // "Unknown" is no language: the copy that names one fills it.
            if (VocabularyDuplicatePolicy.IsUnknownLanguage(keeper.Language)
                && !VocabularyDuplicatePolicy.IsUnknownLanguage(duplicate.Language))
            {
                keeper.Language = duplicate.Language;
                changed = true;
            }
        }

        if (changed)
            keeper.UpdatedAt = DateTime.UtcNow;

        return changed;
    }

    private static bool CopyIfMissing(Func<string?> getCurrent, Action<string?> setCurrent, string? candidate)
    {
        if (!string.IsNullOrWhiteSpace(getCurrent()) || string.IsNullOrWhiteSpace(candidate))
            return false;

        setCurrent(candidate);
        return true;
    }

    private static async Task<HashSet<string>> GetDeleteWordIdsWithOtherUserReferencesAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<string> deleteWordIds,
        string userId,
        IReadOnlyCollection<string> userResourceIds,
        CancellationToken ct)
    {
        var sharedWordIds = new HashSet<string>(StringComparer.Ordinal);

        var otherUserMappings = await db.ResourceVocabularyMappings
            .Where(m => deleteWordIds.Contains(m.VocabularyWordId) && !userResourceIds.Contains(m.ResourceId))
            .Select(m => m.VocabularyWordId)
            .Distinct()
            .ToListAsync(ct);
        sharedWordIds.UnionWith(otherUserMappings);

        var otherUserProgress = await db.VocabularyProgresses
            .Where(p => deleteWordIds.Contains(p.VocabularyWordId) && p.UserId != userId)
            .Select(p => p.VocabularyWordId)
            .Distinct()
            .ToListAsync(ct);
        sharedWordIds.UnionWith(otherUserProgress);

        var otherUserMinimalPairWords = await db.MinimalPairs
            .Where(p => p.UserId != userId && (deleteWordIds.Contains(p.VocabularyWordAId) || deleteWordIds.Contains(p.VocabularyWordBId)))
            .Select(p => new { p.VocabularyWordAId, p.VocabularyWordBId })
            .ToListAsync(ct);
        foreach (var pair in otherUserMinimalPairWords)
        {
            if (deleteWordIds.Contains(pair.VocabularyWordAId))
                sharedWordIds.Add(pair.VocabularyWordAId);
            if (deleteWordIds.Contains(pair.VocabularyWordBId))
                sharedWordIds.Add(pair.VocabularyWordBId);
        }

        var otherUserAttemptWords = await db.MinimalPairAttempts
            .Where(a => a.UserId != userId && (deleteWordIds.Contains(a.PromptWordId) || deleteWordIds.Contains(a.SelectedWordId)))
            .Select(a => new { a.PromptWordId, a.SelectedWordId })
            .ToListAsync(ct);
        foreach (var attempt in otherUserAttemptWords)
        {
            if (deleteWordIds.Contains(attempt.PromptWordId))
                sharedWordIds.Add(attempt.PromptWordId);
            if (deleteWordIds.Contains(attempt.SelectedWordId))
                sharedWordIds.Add(attempt.SelectedWordId);
        }

        // A sentence not recorded to the learner (another learner's, or no one's) is someone
        // else's use of the word, by its recorded owner as everywhere.
        sharedWordIds.UnionWith(await SentenceWordsNotRecordedToAsync(db, deleteWordIds, userId, ct));

        sharedWordIds.UnionWith(await PhraseWordsLinkedToOthersAsync(db, deleteWordIds, userId, ct));

        return sharedWordIds;
    }

    private static async Task<HashSet<string>> GetDeleteWordIdsWithUnownedArtifactsAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<string> deleteWordIds,
        string userId,
        CancellationToken ct)
    {
        var blockedWordIds = await PhraseWordsLinkedToOthersAsync(db, deleteWordIds, userId, ct);

        blockedWordIds.UnionWith(await SentenceWordsNotRecordedToAsync(db, deleteWordIds, userId, ct));

        return blockedWordIds;
    }

    /// <summary>
    /// Words among <paramref name="wordIds"/> in a phrase link (as the phrase or a part of it) whose
    /// other word is not recorded to <paramref name="userId"/>: that link is someone else's use of the
    /// word. A link between the learner's own words is theirs, and a merge moves it to the keeper.
    /// </summary>
    private static async Task<HashSet<string>> PhraseWordsLinkedToOthersAsync(
        ApplicationDbContext db, IReadOnlyCollection<string> wordIds, string userId, CancellationToken ct)
    {
        var links = await db.PhraseConstituents.AsNoTracking()
            .Where(pc => wordIds.Contains(pc.PhraseWordId) || (pc.ConstituentWordId != null && wordIds.Contains(pc.ConstituentWordId)))
            .Select(pc => new { pc.PhraseWordId, pc.ConstituentWordId })
            .ToListAsync(ct);
        var linkedToOthers = new HashSet<string>(StringComparer.Ordinal);
        if (links.Count == 0)
            return linkedToOthers;
        var involved = links
            .SelectMany(link => new[] { link.PhraseWordId, link.ConstituentWordId })
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var owned = await VocabularyWordOwnership.OwnedByAsync(db, involved, userId, ct);
        foreach (var link in links)
        {
            if (owned.Contains(link.PhraseWordId)
                && (link.ConstituentWordId is null || owned.Contains(link.ConstituentWordId)))
                continue;
            if (wordIds.Contains(link.PhraseWordId))
                linkedToOthers.Add(link.PhraseWordId);
            if (link.ConstituentWordId != null && wordIds.Contains(link.ConstituentWordId))
                linkedToOthers.Add(link.ConstituentWordId);
        }
        return linkedToOthers;
    }

    /// <summary>
    /// Words among <paramref name="wordIds"/> with an example sentence not recorded to
    /// <paramref name="userId"/> (another learner's, or one recorded to no one: NULL or '').
    /// Decided by the sentence's recorded owner, the one ownership rule, never by its resource.
    /// </summary>
    private static async Task<HashSet<string>> SentenceWordsNotRecordedToAsync(
        ApplicationDbContext db, IReadOnlyCollection<string> wordIds, string userId, CancellationToken ct) =>
        (await db.ExampleSentences.AsNoTracking()
            // EF keeps C# null semantics: NULL and '' both differ from the learner.
            .Where(example => wordIds.Contains(example.VocabularyWordId) && example.UserProfileId != userId)
            .Select(example => example.VocabularyWordId)
            .Distinct()
            .ToListAsync(ct))
        .ToHashSet(StringComparer.Ordinal);

    private static (string WordAId, string WordBId) NormalizePairOrder(string wordAId, string wordBId) =>
        StringComparer.Ordinal.Compare(wordAId, wordBId) <= 0
            ? (wordAId, wordBId)
            : (wordBId, wordAId);

    private static string BuildPairKey(string wordAId, string wordBId)
    {
        (wordAId, wordBId) = NormalizePairOrder(wordAId, wordBId);
        return $"{wordAId}\u001f{wordBId}";
    }

    private static string BuildPhraseConstituentKey(string phraseWordId, string? constituentWordId) =>
        $"{phraseWordId}\u001f{constituentWordId ?? string.Empty}";

    /// <summary>
    /// Folds the learning progress and per-attempt contexts of the duplicate words into the keeper, per user.
    /// Mutates the tracked <paramref name="db"/> graph only; the caller owns the single SaveChanges.
    /// </summary>
    private async Task<bool> MergeLearningProgressAsync(ApplicationDbContext db, string keeperWordId, List<string> deleteWordIds, string userId, CancellationToken ct)
    {
        var allWordIds = new List<string>(deleteWordIds) { keeperWordId };

        // Load tracked so mutations + re-parenting flush on the caller's SaveChanges.
        var allProgresses = await db.VocabularyProgresses
            .Where(p => p.UserId == userId && allWordIds.Contains(p.VocabularyWordId))
            .ToListAsync(ct);

        if (allProgresses.Count == 0)
            return false; // No practiced history on any of these words — nothing to preserve.

        var progressIds = allProgresses.Select(p => p.Id).ToList();
        var allContexts = await db.VocabularyLearningContexts
            .Where(c => progressIds.Contains(c.VocabularyProgressId))
            .ToListAsync(ct);

        var contextsByProgress = allContexts
            .GroupBy(c => c.VocabularyProgressId)
            .ToDictionary(g => g.Key, g => g.ToList());

        int usersMerged = 0;
        int contextsReparented = 0;

        foreach (var userGroup in allProgresses.GroupBy(p => p.UserId))
        {
            var userProgresses = userGroup.ToList();
            var keeperProg = userProgresses.FirstOrDefault(p => p.VocabularyWordId == keeperWordId);
            var dupProgresses = userProgresses.Where(p => p.VocabularyWordId != keeperWordId).ToList();

            if (dupProgresses.Count == 0)
                continue; // This user only had keeper progress — already correct, leave untouched.

            // Every learning context belonging to this user across keeper + duplicates.
            var userContexts = userProgresses
                .SelectMany(p => contextsByProgress.TryGetValue(p.Id, out var list) ? list : Enumerable.Empty<VocabularyLearningContext>())
                .ToList();

            bool createdKeeper = keeperProg == null;
            if (createdKeeper)
            {
                // This user practiced a duplicate but never the keeper word — give them a keeper record.
                keeperProg = new VocabularyProgress
                {
                    VocabularyWordId = keeperWordId,
                    UserId = userId
                };
                db.VocabularyProgresses.Add(keeperProg);
            }

            VocabularyProgressFold.FoldInto(keeperProg!, userProgresses, userContexts);

            // Re-parent every duplicate context onto the keeper BEFORE the duplicate progress rows are
            // removed, so the database cascade has no children left to delete.
            foreach (var ctx in userContexts.Where(c => c.VocabularyProgressId != keeperProg.Id))
            {
                ctx.VocabularyProgressId = keeperProg.Id;
                ctx.UpdatedAt = DateTime.UtcNow;
                contextsReparented++;
            }

            foreach (var dp in dupProgresses)
                db.VocabularyProgresses.Remove(dp);

            usersMerged++;
        }

        if (usersMerged > 0)
        {
            _logger.LogInformation(
                "Vocab merge: folded learning history into keeper {KeeperWordId} for {UserCount} user(s), re-parented {ContextCount} learning context(s) from {DuplicateCount} duplicate word(s).",
                keeperWordId, usersMerged, contextsReparented, deleteWordIds.Count);
        }

        return usersMerged > 0;
    }
}
