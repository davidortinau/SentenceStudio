using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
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
    : INativeSceneImageRows, ISceneImageStore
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

    // The shared Scene page's calls (ISceneImageStore), for the signed-in learner. Local to this
    // device, as above.
    async Task<List<SceneImage>> ISceneImageStore.ListAsync() =>
        [.. await ListAsync(_access.ActiveOwner, CancellationToken.None).ConfigureAwait(false)];

    async Task<SceneImage?> ISceneImageStore.GetRandomAsync()
    {
        var images = await ListAsync(_access.ActiveOwner, CancellationToken.None).ConfigureAwait(false);
        return images.Count > 0 ? images[Random.Shared.Next(images.Count)] : null;
    }

    async Task<int> ISceneImageStore.SaveAsync(SceneImage item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, "SaveAsync", CancellationToken.None).ConfigureAwait(false)
                is not { } database)
            return -1;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                var stored = await connection.FirstOrDefaultAsync(transaction,
                    "SELECT \"UserProfileId\" FROM \"SceneImage\" WHERE \"Id\" = @id",
                    r => (Owner: r.StrOrNull("UserProfileId"), Found: true), CancellationToken.None,
                    ("@id", item.Id)).ConfigureAwait(false);
                if (!stored.Found)
                {
                    item.UserProfileId = owner;
                    return await connection.ExecuteAsync(transaction,
                        """
                        INSERT INTO "SceneImage" ("Id", "Url", "Description", "IsSelected", "UserProfileId")
                        VALUES (@id, @url, @description, 0, @owner)
                        """, CancellationToken.None, ("@id", item.Id), ("@url", item.Url),
                        ("@description", item.Description), ("@owner", owner)).ConfigureAwait(false);
                }
                if (stored.Owner is not null && stored.Owner != owner)
                {
                    logger.LogWarning("SceneImage save refused an image outside the active learner.");
                    return -1;
                }
                // The stored owner is kept; a caller cannot move an image to another learner.
                item.UserProfileId = stored.Owner;
                return await connection.ExecuteAsync(transaction,
                    "UPDATE \"SceneImage\" SET \"Url\" = @url, \"Description\" = @description WHERE \"Id\" = @id",
                    CancellationToken.None, ("@id", item.Id), ("@url", item.Url), ("@description", item.Description))
                    .ConfigureAwait(false);
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "A SceneImage row was not saved.");
            return -1;
        }
    }

    async Task<int> ISceneImageStore.DeleteAsync(SceneImage item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var owner = _access.ActiveOwner;
        try
        {
            return (await DeleteAsync(owner, [item.Id], () => owner == _access.ActiveOwner, CancellationToken.None)
                .ConfigureAwait(false)).Count;
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "A SceneImage row was not removed.");
            return -1;
        }
    }

    private static SceneImage Read(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Url = reader.StrOrNull("Url"),
        Description = reader.StrOrNull("Description"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };
}
