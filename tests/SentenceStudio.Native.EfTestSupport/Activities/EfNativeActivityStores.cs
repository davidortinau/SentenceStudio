using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Native;

/// <summary>The EF implementations the native apps use outside the device data layer.</summary>
public static class EfNativeActivityStores
{
    public static IServiceCollection AddEfNativeActivityStores(this IServiceCollection services)
    {
        services.TryAddTransient<INativeUserActivityWriter, EfUserActivityWriter>();
        services.TryAddTransient<INativeActivityVocabulary, EfActivityVocabulary>();
        services.TryAddTransient<INativeLookupRecorder, RepositoryLookupRecorder>();
        services.TryAddTransient<INativeWordAssociationScoreStore, EfNativeWordAssociationScoreStore>();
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

internal sealed class EfNativeWordAssociationScoreStore(IServiceScopeFactory scopes) : INativeWordAssociationScoreStore
{
    private readonly SentenceStudio.Data.Stores.EfWordAssociationScoreStore _inner = new(scopes);

    public Task<int> BestScoreAsync(string owner, DateTime? sinceUtc, CancellationToken cancellationToken) =>
        _inner.BestScoreAsync(owner, sinceUtc, cancellationToken);

    public Task AddAsync(WordAssociationScore round, CancellationToken cancellationToken) =>
        _inner.AddAsync(round, cancellationToken);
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
