using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// <see cref="INativeStreamHistoryLog"/> in plain SQL on the active owner's device database, with
/// the owner checks of <c>StreamHistoryRepository</c>: only the active owner's rows are listed or
/// deleted. A delete is queued as <c>row.delete</c>; the audio cache file stays as it is.
/// </summary>
public sealed class DeviceStreamHistoryLog(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceStreamHistoryLog> logger)
    : INativeStreamHistoryLog
{
    private readonly ActivityTableAccess _access = new(databases, scope, logger);

    public async Task<StreamHistory?> GetByPhraseAndVoiceAsync(string phrase, string voiceId)
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.ReadAsync(owner, nameof(GetByPhraseAndVoiceAsync),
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

    public async Task<List<StreamHistory>> GetAllAsync()
    {
        var owner = _access.ActiveOwner;
        await using var connection = await _access.ReadAsync(owner, nameof(GetAllAsync), CancellationToken.None)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            "SELECT * FROM \"StreamHistory\" WHERE \"UserProfileId\" = @owner ORDER BY \"CreatedAt\" DESC",
            Read, CancellationToken.None, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<int> DeleteAsync(StreamHistory row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var owner = _access.ActiveOwner;
        if (await _access.WriteAsync(owner, nameof(DeleteAsync), CancellationToken.None).ConfigureAwait(false)
            is not { } database)
            return 0;
        if (!string.IsNullOrWhiteSpace(row.UserProfileId)
            && !string.Equals(row.UserProfileId, owner, StringComparison.Ordinal))
        {
            logger.LogWarning("DeleteAsync refused: the supplied owner differs from the active user.");
            return 0;
        }
        return await database.WriteAsync(async (connection, transaction) =>
        {
            if (await connection.ExecuteAsync(transaction,
                    "DELETE FROM \"StreamHistory\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                    CancellationToken.None, ("@id", row.Id), ("@owner", owner)).ConfigureAwait(false) == 0)
            {
                logger.LogWarning("DeleteAsync refused: history entry is absent or owned by another user.");
                return 0;
            }
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, "StreamHistory", row.Id,
                DateTime.UtcNow, CancellationToken.None).ConfigureAwait(false);
            return 1;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static StreamHistory Read(SqliteDataReader reader) => new()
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
