using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Native;

/// <summary>What the Library list's rows count for one owner.</summary>
/// <param name="Words">Words recorded to the owner (the Vocabulary page lists these).</param>
/// <param name="Skills">The owner's skill profiles that are not archived.</param>
/// <param name="Pairs">The owner's minimal pairs whose two words are both theirs.</param>
public sealed record NativeLibraryCountSet(int Words, int Skills, int Pairs);

/// <summary>
/// The Library list's counts (every row shows its count), read with one
/// COUNT per section, so the rows have numbers without loading each page. Each count uses
/// the rule its page lists by; an empty owner reads nothing.
/// </summary>
public sealed class NativeLibraryCounts(IServiceScopeFactory scopes)
{
    public async Task<NativeLibraryCountSet?> CountAsync(string owner,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        using var scope = scopes.CreateScope();
        // The device build registers its own source; every other build reads through EF.
        var source = scope.ServiceProvider.GetService<ILibraryCountSource>()
            ?? new EfLibraryCountSource(scope.ServiceProvider);
        return await source.CountAsync(owner, cancellationToken);
    }
}

/// <summary>Where the Library's counts are read: EF, or the device's own database.</summary>
public interface ILibraryCountSource
{
    Task<NativeLibraryCountSet> CountAsync(string owner, CancellationToken cancellationToken);
}

internal sealed class EfLibraryCountSource(IServiceProvider services) : ILibraryCountSource
{
    public async Task<NativeLibraryCountSet> CountAsync(string owner, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var words = await db.VocabularyWords.AsNoTracking().OwnedBy(owner)
            .CountAsync(cancellationToken);
        // The repository's own active-skill rule (the one the dashboard counts by).
        var skills = await services.GetRequiredService<SkillProfileRepository>()
            .CountActiveSkillsAsync(owner, cancellationToken);
        var pairs = await NativeMinimalPairStore.OwnedPairs(db, owner).AsNoTracking()
            .CountAsync(cancellationToken);
        return new(words, skills, pairs);
    }
}
