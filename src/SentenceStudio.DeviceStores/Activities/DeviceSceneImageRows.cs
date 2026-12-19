using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Activities;

/// <summary>
/// <see cref="INativeSceneImageRows"/> in plain SQL on the owner's device database: the owner's
/// images and those with no owner, by ID. Adding and removing an image is local to this device:
/// protocol v2 has no write rule for <c>SceneImage</c> yet (docs/sync-table-inventory.md, "per
/// field; tombstone; needs a timestamp"), so nothing is queued, exactly as a photo never leaves its
/// device. Images other devices or the web saved arrive by pull.
/// </summary>
public sealed class DeviceSceneImageRows(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceSceneImageRows> logger)
    : INativeSceneImageRows
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<IReadOnlyList<SceneImage>> ListAsync(string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(ListAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            "SELECT * FROM \"SceneImage\" WHERE \"UserProfileId\" = @owner OR \"UserProfileId\" IS NULL ORDER BY \"Id\"",
            Read, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<SceneImage> AddAsync(string owner, SceneImage image, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (owner != _access.ActiveOwner)
            throw new UnauthorizedAccessException("A scene image is saved only for the signed-in learner.");
        var database = await _access.DatabaseAsync(owner, nameof(AddAsync), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No signed-in learner: nothing was saved.");
        image.UserProfileId = owner;
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "SceneImage" ("Id", "Url", "Description", "IsSelected", "UserProfileId")
            VALUES (@id, @url, @description, 0, @owner)
            """, cancellationToken,
            ("@id", image.Id), ("@url", image.Url), ("@description", image.Description), ("@owner", owner)),
            cancellationToken).ConfigureAwait(false);
        return new SceneImage
        {
            Id = image.Id, Url = image.Url, Description = image.Description, UserProfileId = owner
        };
    }

    public async Task<IReadOnlyList<SceneImage>> DeleteAsync(
        string owner, IReadOnlyCollection<string> ids, Func<bool> stillOwner, CancellationToken cancellationToken)
    {
        if (ids.Count == 0 || owner != _access.ActiveOwner)
            return [];
        var database = await _access.DatabaseAsync(owner, nameof(DeleteAsync), cancellationToken).ConfigureAwait(false);
        if (database is null)
            return [];
        return await database.WriteAsync<IReadOnlyList<SceneImage>>(async (connection, transaction) =>
        {
            var (placeholders, args) = Sql.InList("id", ids.Cast<object?>());
            var rows = await connection.QueryAsync(transaction,
                $"SELECT * FROM \"SceneImage\" WHERE (\"UserProfileId\" = @owner OR \"UserProfileId\" IS NULL) AND \"Id\" IN ({placeholders})",
                Read, cancellationToken, [("@owner", owner), .. args]).ConfigureAwait(false);
            if (rows.Count == 0 || !stillOwner())
                return [];
            await connection.ExecuteAsync(transaction,
                $"DELETE FROM \"SceneImage\" WHERE (\"UserProfileId\" = @owner OR \"UserProfileId\" IS NULL) AND \"Id\" IN ({placeholders})",
                cancellationToken, [("@owner", owner), .. args]).ConfigureAwait(false);
            return rows;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static SceneImage Read(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Url = reader.StrOrNull("Url"),
        Description = reader.StrOrNull("Description"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };
}
