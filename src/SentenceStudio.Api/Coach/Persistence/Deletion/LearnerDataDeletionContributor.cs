using SentenceStudio.Api.Coach.Persistence.History;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Coach.Persistence.Deletion;

/// <summary>
/// Everything the learner studied with and did, in the same transaction as the rest of the account's deletion
/// (<see cref="LearnerDataErasure"/>). Their photos are files, which the caller removes once this is committed.
/// </summary>
public sealed class LearnerDataDeletionContributor(
    IServiceScopeFactory scopes,
    ILogger<LearnerDataDeletionContributor> logger) : ICoachExternalStoreDeletionContributor
{
    public string Name => "LearnerData";

    public async Task<int> DeleteAllAsync(CoachOwner owner, CancellationToken cancellationToken = default)
    {
        if (owner.IsEmpty)
        {
            logger.LogWarning("{Contributor} was called with no owner: nothing is deleted.", Name);
            return 0;
        }
        int rows;
        if (AmbientApplicationDbContext.Current is { } shared)
            rows = await LearnerDataErasure.DeleteAsync(shared, owner.UserProfileId, cancellationToken);
        else
        {
            using var scope = scopes.CreateScope();
            rows = await LearnerDataErasure.DeleteAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), owner.UserProfileId, cancellationToken);
        }
        logger.LogInformation("{Contributor} deleted {RowCount} rows.", Name, rows);
        return rows;
    }
}
