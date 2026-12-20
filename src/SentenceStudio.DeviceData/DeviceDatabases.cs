using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.DeviceData;

/// <summary>
/// One database file per signed-in owner (<c>{root}/{owner}/device.sqlite</c>), so one learner's
/// rows are never in another's file. A file is created and migrated on first use.
/// </summary>
public sealed class DeviceDatabases(string root, ILoggerFactory loggers) : IDisposable
{
    public const string FileName = "device.sqlite";
    private readonly ConcurrentDictionary<string, Lazy<Task<DeviceDatabase>>> _open = new(StringComparer.Ordinal);

    public string Root { get; } = root;

    /// <summary>
    /// Raised with the owner's ID after a write of theirs queued a change for the server (see
    /// <see cref="DeviceDatabase.OutboxQueued"/>), so the app can schedule a sync.
    /// </summary>
    public event Action<string>? OutboxQueued;

    public Task<DeviceDatabase> ForOwnerAsync(string ownerId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(ownerId, out var owner))
            throw new UnauthorizedAccessException("A device database needs a signed-in owner.");
        var key = owner.ToString("N");
        return _open.GetOrAdd(key, _ => new Lazy<Task<DeviceDatabase>>(() => OpenAsync(key))).Value
            .WaitAsync(cancellationToken);
    }

    private async Task<DeviceDatabase> OpenAsync(string key)
    {
        var database = new DeviceDatabase(Path.Combine(Root, key, FileName), loggers.CreateLogger<DeviceDatabase>());
        var ownerId = Guid.ParseExact(key, "N").ToString();
        database.OutboxQueued += () => OutboxQueued?.Invoke(ownerId);
        try
        {
            await database.MigrateAsync(CancellationToken.None).ConfigureAwait(false);
            return database;
        }
        catch
        {
            _open.TryRemove(key, out _);
            database.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var entry in _open.Values)
            if (entry.IsValueCreated && entry.Value.IsCompletedSuccessfully)
                entry.Value.Result.Dispose();
    }
}
