using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// <see cref="IStreamHistoryStore"/> in plain SQL on the active owner's device database, with the
/// owner checks of <c>StreamHistoryRepository</c>. A save queues the row for the server.
/// </summary>
public sealed class DeviceStreamHistoryStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceStreamHistoryStore> logger)
    : IStreamHistoryPageStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<StreamHistory?> GetStreamHistoryByPhraseAndVoiceAsync(string phrase, string voiceId)
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetStreamHistoryByPhraseAndVoiceAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            """
            SELECT * FROM "StreamHistory"
            WHERE "UserProfileId" = @owner AND "Phrase" = @phrase AND "VoiceId" = @voice
            ORDER BY "CreatedAt" DESC LIMIT 1
            """, Read, CancellationToken.None, ("@owner", owner), ("@phrase", phrase), ("@voice", voiceId))
            .ConfigureAwait(false);
    }

    public async Task<int> SaveStreamHistoryAsync(StreamHistory streamHistory)
    {
        ArgumentNullException.ThrowIfNull(streamHistory);
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, nameof(SaveStreamHistoryAsync), CancellationToken.None)
                .ConfigureAwait(false) is not { } database)
            return 0;
        if (!string.IsNullOrWhiteSpace(streamHistory.UserProfileId)
            && !string.Equals(streamHistory.UserProfileId, owner, StringComparison.Ordinal))
        {
            logger.LogWarning("SaveStreamHistoryAsync refused: the supplied owner differs from the active user.");
            return 0;
        }

        return await database.WriteAsync(async (connection, transaction) =>
        {
            if (string.IsNullOrWhiteSpace(streamHistory.Id))
                streamHistory.Id = Guid.NewGuid().ToString();
            var storedOwner = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"UserProfileId\" FROM \"StreamHistory\" WHERE \"Id\" = @id",
                reader => reader.StrOrNull("UserProfileId") ?? string.Empty, CancellationToken.None,
                ("@id", streamHistory.Id)).ConfigureAwait(false);
            if (storedOwner is not null && !string.Equals(storedOwner, owner, StringComparison.Ordinal))
            {
                logger.LogWarning("SaveStreamHistoryAsync refused: history entry is absent or owned by another user.");
                return 0;
            }
            var now = DateTime.UtcNow;
            if (storedOwner is null && streamHistory.CreatedAt == default)
                streamHistory.CreatedAt = now;
            streamHistory.UserProfileId = owner;
            streamHistory.UpdatedAt = now;
            (string, object?)[] fields =
            [
                ("Phrase", streamHistory.Phrase),
                ("CreatedAt", streamHistory.CreatedAt),
                ("UpdatedAt", streamHistory.UpdatedAt),
                ("Duration", streamHistory.Duration),
                ("VoiceId", streamHistory.VoiceId),
                ("AudioFilePath", streamHistory.AudioFilePath),
                ("FileName", streamHistory.FileName),
                ("Title", streamHistory.Title),
                ("Source", streamHistory.Source),
                ("SourceUrl", streamHistory.SourceUrl),
            ];
            await connection.ExecuteAsync(transaction,
                $"""
                INSERT INTO "StreamHistory" ("Id", "UserProfileId", {string.Join(", ", fields.Select(f => $"\"{f.Item1}\""))})
                VALUES (@id, @owner, {string.Join(", ", fields.Select((_, i) => $"@f{i}"))})
                ON CONFLICT ("Id") DO UPDATE SET {string.Join(", ", fields.Select((f, i) => $"\"{f.Item1}\" = @f{i}"))}
                """, CancellationToken.None,
                [("@id", streamHistory.Id), ("@owner", owner), .. fields.Select((f, i) => ($"@f{i}", f.Item2))])
                .ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "StreamHistory", streamHistory.Id,
                fields, now, CancellationToken.None).ConfigureAwait(false);
            return 1;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public string? ActiveOwnerId() =>
        string.IsNullOrWhiteSpace(_access.ActiveOwner) ? null : _access.ActiveOwner;

    public async Task<List<StreamHistory>> GetAllStreamHistoryAsync()
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetAllStreamHistoryAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            "SELECT * FROM \"StreamHistory\" WHERE \"UserProfileId\" = @owner ORDER BY \"CreatedAt\" DESC",
            Read, CancellationToken.None, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<StreamHistory?> GetStreamHistoryAsync(string id)
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.OpenAsync(owner, nameof(GetStreamHistoryAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (connection is null)
            return null;
        return await connection.FirstOrDefaultAsync(
            "SELECT * FROM \"StreamHistory\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            Read, CancellationToken.None, ("@id", id), ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<int> DeleteStreamHistoryAsync(StreamHistory streamHistory)
    {
        ArgumentNullException.ThrowIfNull(streamHistory);
        var owner = _access.ActiveOwner;
        if (await _access.DatabaseAsync(owner, nameof(DeleteStreamHistoryAsync), CancellationToken.None)
                .ConfigureAwait(false) is not { } database)
            return 0;
        if (!string.IsNullOrWhiteSpace(streamHistory.UserProfileId)
            && !string.Equals(streamHistory.UserProfileId, owner, StringComparison.Ordinal))
        {
            logger.LogWarning("DeleteStreamHistoryAsync refused: the supplied owner differs from the active user.");
            return 0;
        }
        return await database.WriteAsync(async (connection, transaction) =>
        {
            if (await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"StreamHistory\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    CancellationToken.None, ("@id", streamHistory.Id), ("@owner", owner)).ConfigureAwait(false) == 0)
            {
                logger.LogWarning("DeleteStreamHistoryAsync refused: history entry is absent or owned by another user.");
                return 0;
            }
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, "StreamHistory", streamHistory.Id,
                DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
            return 1;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static StreamHistory Read(Microsoft.Data.Sqlite.SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        Phrase = reader.StrOrNull("Phrase"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        Duration = reader.Double("Duration"),
        VoiceId = reader.StrOrNull("VoiceId"),
        AudioFilePath = reader.StrOrNull("AudioFilePath"),
        FileName = reader.StrOrNull("FileName"),
        Title = reader.StrOrNull("Title"),
        Source = reader.StrOrNull("Source"),
        SourceUrl = reader.StrOrNull("SourceUrl"),
        UserProfileId = reader.StrOrNull("UserProfileId"),
    };
}
