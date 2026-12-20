using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeWordAssociationScoreStore"/> on the device: rounds are read from the owner's
/// <c>WordAssociationScore</c> rows and added through <see cref="DeviceHistoryWriter"/>
/// (<c>history.add</c>), so a round played on any device counts toward the high scores on all.
/// </summary>
public sealed class DeviceWordAssociationScoreStore(
    DeviceDatabases databases, IUserScopeProvider scope, DeviceHistoryWriter history,
    ILogger<DeviceWordAssociationScoreStore> logger) : INativeWordAssociationScoreStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<int> BestScoreAsync(string owner, DateTime? sinceUtc, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(BestScoreAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return 0;
        return (int)await connection.CountAsync(
            """
            SELECT COALESCE(MAX("RoundScore"), 0) FROM "WordAssociationScore"
            WHERE "UserProfileId" = @owner AND (@since IS NULL OR "CreatedAt" >= @since)
            """, cancellationToken, ("@owner", owner), ("@since", sinceUtc)).ConfigureAwait(false);
    }

    public Task AddAsync(WordAssociationScore round, CancellationToken cancellationToken) =>
        history.AddWordAssociationScoreAsync(round, cancellationToken);
}
