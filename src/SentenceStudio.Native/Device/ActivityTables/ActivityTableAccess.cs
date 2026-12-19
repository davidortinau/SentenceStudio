using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// How the batch D stores reach the database: they take the owner explicitly (the launch owner),
/// as their EF counterparts do, and serve it only when it is the signed-in learner. No owner, a
/// value that is not a profile ID, or another learner than the active one is logged and reads
/// nothing and writes nothing.
/// </summary>
internal sealed class ActivityTableAccess(DeviceDatabases databases, IUserScopeProvider scope, ILogger logger)
{
    private readonly DeviceStoreAccess _inner = new(databases, scope, logger);

    public ILogger Logger => logger;

    public string ActiveOwner => _inner.ActiveOwner;

    public bool IsActive(string? owner, string operation)
    {
        if (string.IsNullOrWhiteSpace(owner) || !Guid.TryParse(owner, out _)
            || !string.Equals(owner, _inner.ActiveOwner, StringComparison.Ordinal))
        {
            logger.LogWarning("{Operation} called for an owner that is not the signed-in learner: nothing was done.",
                operation);
            return false;
        }
        return true;
    }

    public async Task<SqliteConnection?> ReadAsync(string? owner, string operation, CancellationToken cancellationToken) =>
        IsActive(owner, operation)
            ? await _inner.OpenAsync(owner, operation, cancellationToken).ConfigureAwait(false)
            : null;

    public async Task<DeviceDatabase?> WriteAsync(string? owner, string operation, CancellationToken cancellationToken) =>
        IsActive(owner, operation)
            ? await _inner.DatabaseAsync(owner, operation, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>The owner's target language lower-cased, or null for no filter.</summary>
    public static async Task<string?> LanguageKeyAsync(SqliteConnection connection, string owner,
        CancellationToken cancellationToken) =>
        DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
}
