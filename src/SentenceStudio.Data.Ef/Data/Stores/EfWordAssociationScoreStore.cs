using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

/// <summary><see cref="IWordAssociationScoreStore"/> on EF Core: a scope (and context) per call.</summary>
public sealed class EfWordAssociationScoreStore(IServiceScopeFactory scopes) : IWordAssociationScoreStore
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
