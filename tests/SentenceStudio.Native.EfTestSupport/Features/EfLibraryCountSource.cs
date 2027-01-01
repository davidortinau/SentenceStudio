using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
namespace SentenceStudio.Native;

internal sealed class EfLibraryCountSource(IServiceProvider services) : ILibraryCountSource
{
    public async Task<NativeLibraryCountSet> CountAsync(string owner, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var words = await db.VocabularyWords.AsNoTracking()
            .MetBy(owner, await TargetLanguageQueries.ForOwnerAsync(db, owner, cancellationToken))
            .CountAsync(cancellationToken);
        // The repository's own active-skill rule (the one the dashboard counts by).
        var skills = await services.GetRequiredService<SkillProfileRepository>()
            .CountActiveSkillsAsync(owner, cancellationToken);
        var pairs = await NativeMinimalPairStore.OwnedPairs(db, owner).AsNoTracking()
            .CountAsync(cancellationToken);
        return new(words, skills, pairs);
    }
}
