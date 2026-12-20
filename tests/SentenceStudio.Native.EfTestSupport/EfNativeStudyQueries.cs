using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>The Study presenter's own queries on the lease's EF context (today's build).</summary>
internal sealed class EfNativeStudyQueries(SkillProfileRepository skills) : INativeStudyQueries
{
    public void RequireRegenerationSupport(NativeStudyScope scope)
    {
        if (!scope.Lease.RequireDatabase().Database.IsSqlite())
            throw new NotSupportedException("Native plan regeneration requires SQLite.");
    }

    public async Task<INativeStudyTransaction> BeginRegenerationAsync(
        NativeStudyScope scope, CancellationToken cancellationToken) =>
        new EfTransaction(await scope.Lease.RequireDatabase().Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken));

    public async Task<NativeResourcePresence> GetResourcePresenceAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken)
    {
        var any = await scope.Lease.RequireDatabase().LearningResources.AsNoTracking()
            .AnyAsync(resource => resource.UserProfileId == owner, cancellationToken);
        var own = any && await scope.Lease.RequireDatabase().LearningResources.AsNoTracking()
            .AnyAsync(resource => resource.UserProfileId == owner && !resource.IsSmartResource,
                cancellationToken);
        return new(any, own);
    }

    public Task<bool> HasVocabularyWordsAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        scope.Lease.RequireDatabase().VocabularyWords.AsNoTracking()
            .AnyAsync(word => word.UserProfileId == owner, cancellationToken);

    public Task<string?> GetTargetLanguageAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        TargetLanguageQueries.ForOwnerAsync(scope.Lease.RequireDatabase(), owner, cancellationToken);

    public async Task<bool> HasStudyContentAsync(
        NativeStudyScope scope, string owner, string language, CancellationToken cancellationToken)
    {
        var db = scope.Lease.RequireDatabase();
        return await db.LearningResources.AsNoTracking()
                .Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource)
                .InLanguage(language).AnyAsync(cancellationToken)
            || await db.SkillProfiles.AsNoTracking()
                .Where(skill => skill.UserProfileId == owner)
                .InLanguage(language).AnyAsync(cancellationToken)
            || await db.VocabularyWords.AsNoTracking()
                .Where(word => word.UserProfileId == owner)
                .InLanguage(language).AnyAsync(cancellationToken);
    }

    public async Task<NativeStudyProfile?> GetStudyProfileAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        await scope.Lease.RequireDatabase().UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == owner)
            .Select(profile => new NativeStudyProfile(
                profile.Name, profile.TargetLanguage, profile.TargetLanguages, profile.NativeLanguage))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<IReadOnlyList<string>> ContentLanguagesAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        TargetLanguageQueries.ContentLanguagesAsync(scope.Lease.RequireDatabase(), owner, cancellationToken);

    public async Task<IReadOnlyList<NativeNumberMasteryRow>> GetKoreanNumberMasteryAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        await scope.Lease.RequireDatabase().NumberMasteryProgresses.AsNoTracking()
            .Where(progress => progress.UserProfileId == owner && progress.LanguageCode == "ko")
            .Select(progress => new NativeNumberMasteryRow(
                progress.ContextCode, progress.CorrectCount, progress.TotalCount, progress.DueDate))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, string>> GetOwnedResourceTitlesAsync(
        NativeStudyScope scope, string owner, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken)
    {
        var ids = resourceIds.ToArray();
        var rows = await scope.Lease.RequireDatabase().LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == owner && ids.Contains(resource.Id))
            .Select(resource => new { resource.Id, resource.Title })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(resource => resource.Id, resource => resource.Title, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<NativeStageChange>> GetStageChangesSinceAsync(
        NativeStudyScope scope, string owner, DateTime sinceUtc, CancellationToken cancellationToken)
    {
        var db = scope.Lease.RequireDatabase();
        var words = db.VocabularyWords.InLanguage(
            await TargetLanguageQueries.ForOwnerAsync(db, owner, cancellationToken));
        return await db.VocabularyStageChanges.AsNoTracking()
            .Where(change => change.UserProfileId == owner && change.ChangedAt >= sinceUtc
                && words.Any(word => word.Id == change.VocabularyWordId && word.UserProfileId == owner))
            .Select(change => new NativeStageChange(
                change.VocabularyWordId, change.FromStage, change.ToStage, change.ChangedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SelfStudyRecent>> GetRecentSelfStudyAsync(
        NativeStudyScope scope, string owner, string language, int take, CancellationToken cancellationToken) =>
        await scope.Lease.RequireDatabase().SelfStudyRecents.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.Language == language)
            .OrderByDescending(row => row.LastStudiedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task RecordSelfStudyAsync(
        NativeStudyScope scope, string owner, string id, string language, string resourceIds, string? skillId,
        DateTime now, CancellationToken cancellationToken)
    {
        var db = scope.Lease.RequireDatabase();
        var row = await db.SelfStudyRecents.SingleOrDefaultAsync(
            recent => recent.Id == id && recent.UserProfileId == owner, cancellationToken);
        if (row is null)
        {
            db.SelfStudyRecents.Add(new SelfStudyRecent
            {
                Id = id,
                UserProfileId = owner,
                Language = language,
                ResourceIds = resourceIds,
                SkillId = skillId,
                LastStudiedAt = now,
                CreatedAt = now,
            });
        }
        else
        {
            row.LastStudiedAt = now;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<string> SaveStarterSkillAsync(SkillProfile skill, string owner, CancellationToken cancellationToken) =>
        skills.SaveAsync(skill, owner, triggerSync: false);

    private sealed class EfTransaction(IDbContextTransaction inner) : INativeStudyTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => inner.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}

/// <summary>
/// The Study presenter's EF-backed registrations: its queries, and the store interfaces it takes,
/// forwarding to the repositories the head registers. TryAdd, so a head that registers the device
/// stores first keeps them.
/// </summary>
internal static class EfNativeStudyRegistration
{
    internal static IServiceCollection AddEfNativeStudyQueries(this IServiceCollection services)
    {
        services.TryAddTransient<INativeStudyQueries, EfNativeStudyQueries>();
        services.TryAddTransient<IVocabularyProgressStore>(sp => sp.GetRequiredService<VocabularyProgressRepository>());
        services.TryAddTransient<ILearningResourceStore>(sp => sp.GetRequiredService<LearningResourceRepository>());
        services.TryAddTransient<ISkillProfileStore>(sp => sp.GetRequiredService<SkillProfileRepository>());
        return services;
    }
}
