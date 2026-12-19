using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

// The storage the vocabulary-driven activities (Cloze, Matching, Translation, Writing, Reading,
// Word Association, Scene, Conversation, Video Watching) use beyond the shared store interfaces
// (IUserProfileStore, ILearningResourceStore, ISkillProfileStore, IVocabularyProgressStore) and
// IVocabularyProgressService. Each has two implementations, as the shared stores do: the EF one
// (the native apps' current build, web-free) and the device one in plain SQL
// (Device/Activities, docs/nativeaot-phase2-plan.md batch C). Owner scoping is the same in both:
// every call names its owner, and an absent or other owner reads nothing and writes nothing.

/// <summary>Writes the learner's UserActivity answer record (<c>history.add</c> on the device).</summary>
public interface INativeUserActivityWriter
{
    /// <summary>The rows saved (1), or -1 when nothing was saved, as <see cref="UserActivityRepository.SaveAsync"/>.</summary>
    Task<int> SaveAsync(UserActivity item);
}

/// <summary>Owned-vocabulary lookups and the one write Reading's "Remember this word" makes.</summary>
public interface INativeActivityVocabulary
{
    /// <summary>The owner's word with this native term (the lowest ID), or null.</summary>
    Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string owner);

    /// <summary>The owner's word with this target term; one their resources link comes first.</summary>
    Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string owner);

    /// <summary>
    /// Creates (or reuses) the owner's word and links it to their resource, as
    /// <see cref="LearningResourceRepository.CreateAndAttachOwnedVocabularyAsync"/>.
    /// </summary>
    Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string owner,
        CancellationToken cancellationToken = default);
}

/// <summary>Records the lookups Reading and Writing show (<c>VocabularyLookupRepository.RecordAsync</c>).</summary>
public interface INativeLookupRecorder
{
    Task<VocabularyLookupRecordStatus> RecordAsync(
        string owner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>Word Association's rounds (<see cref="WordAssociationScore"/>).</summary>
public interface INativeWordAssociationScoreStore
{
    /// <summary>
    /// The owner's best round score, among rounds created at or after <paramref name="sinceUtc"/>
    /// when given; 0 when there is none.
    /// </summary>
    Task<int> BestScoreAsync(string owner, DateTime? sinceUtc, CancellationToken cancellationToken);

    Task AddAsync(WordAssociationScore round, CancellationToken cancellationToken);
}

/// <summary>The Scene gallery's rows; <see cref="NativeSceneImageStore"/> adds the files and downloads.</summary>
public interface INativeSceneImageRows
{
    /// <summary>The owner's images and those saved before images had an owner, by ID.</summary>
    Task<IReadOnlyList<SceneImage>> ListAsync(string owner, CancellationToken cancellationToken);

    /// <summary>Saves a new image for the owner and returns the stored copy.</summary>
    Task<SceneImage> AddAsync(string owner, SceneImage image, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the owner's images with these IDs; returns the rows removed. <paramref name="stillOwner"/>
    /// is asked after the rows are found and before any is removed; false removes nothing.
    /// </summary>
    Task<IReadOnlyList<SceneImage>> DeleteAsync(
        string owner, IReadOnlyCollection<string> ids, Func<bool> stillOwner, CancellationToken cancellationToken);
}

/// <summary>The EF implementations the native apps use outside the device data layer.</summary>
public static class EfNativeActivityStores
{
    public static IServiceCollection AddEfNativeActivityStores(this IServiceCollection services)
    {
        services.TryAddTransient<INativeUserActivityWriter, EfUserActivityWriter>();
        services.TryAddTransient<INativeActivityVocabulary, EfActivityVocabulary>();
        services.TryAddTransient<INativeLookupRecorder, RepositoryLookupRecorder>();
        services.TryAddTransient<INativeWordAssociationScoreStore, EfWordAssociationScoreStore>();
        services.TryAddTransient<INativeSceneImageRows, EfSceneImageRows>();
        return services;
    }
}

internal sealed class EfUserActivityWriter(UserActivityRepository repository) : INativeUserActivityWriter
{
    public Task<int> SaveAsync(UserActivity item) => repository.SaveAsync(item);
}

internal sealed class EfActivityVocabulary(LearningResourceRepository repository) : INativeActivityVocabulary
{
    public Task<VocabularyWord?> GetWordByNativeTermAsync(string nativeTerm, string owner) =>
        repository.GetWordByNativeTermAsync(nativeTerm, owner);

    public Task<VocabularyWord?> GetWordByTargetTermAsync(string targetTerm, string owner) =>
        repository.GetWordByTargetTermAsync(targetTerm, owner);

    public Task<ResourceVocabularyWriteStatus> CreateAndAttachOwnedVocabularyAsync(
        string resourceId, VocabularyWord word, string language, string owner,
        CancellationToken cancellationToken = default) =>
        repository.CreateAndAttachOwnedVocabularyAsync(resourceId, word, language, owner, cancellationToken);
}

/// <summary>Forwards to the registered <see cref="VocabularyLookupRepository"/>: the EF one, or the device one.</summary>
internal sealed class RepositoryLookupRecorder(VocabularyLookupRepository repository) : INativeLookupRecorder
{
    public Task<VocabularyLookupRecordStatus> RecordAsync(
        string owner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default) =>
        repository.RecordAsync(owner, entry, cancellationToken);
}

internal sealed class EfWordAssociationScoreStore(IServiceScopeFactory scopes) : INativeWordAssociationScoreStore
{
    public async Task<int> BestScoreAsync(string owner, DateTime? sinceUtc, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var rows = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .WordAssociationScores.AsNoTracking().Where(row => row.UserProfileId == owner);
        if (sinceUtc is { } since)
            rows = rows.Where(row => row.CreatedAt >= since);
        return await rows.Select(row => (int?)row.RoundScore).MaxAsync(cancellationToken) ?? 0;
    }

    public async Task AddAsync(WordAssociationScore round, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.WordAssociationScores.Add(round);
        await db.SaveChangesAsync(cancellationToken);
    }
}

internal sealed class EfSceneImageRows(IServiceScopeFactory scopes) : INativeSceneImageRows
{
    public async Task<IReadOnlyList<SceneImage>> ListAsync(string owner, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await Visible(db, owner).AsNoTracking().OrderBy(image => image.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<SceneImage> AddAsync(string owner, SceneImage image, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        image.UserProfileId = owner;
        db.SceneImages.Add(image);
        await db.SaveChangesAsync(cancellationToken);
        return new SceneImage
        {
            Id = image.Id, Url = image.Url, Description = image.Description,
            UserProfileId = image.UserProfileId
        };
    }

    public async Task<IReadOnlyList<SceneImage>> DeleteAsync(
        string owner, IReadOnlyCollection<string> ids, Func<bool> stillOwner, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await Visible(db, owner).Where(image => ids.Contains(image.Id))
            .ToListAsync(cancellationToken);
        if (rows.Count == 0 || !stillOwner())
            return [];
        db.SceneImages.RemoveRange(rows);
        await db.SaveChangesAsync(cancellationToken);
        return rows;
    }

    private static IQueryable<SceneImage> Visible(ApplicationDbContext db, string owner) =>
        db.SceneImages.Where(image => image.UserProfileId == owner || image.UserProfileId == null);
}
