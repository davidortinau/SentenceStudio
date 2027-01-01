using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Media;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Progress;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// One device of one learner: its own folder with a real device database, the device layer's
/// stores and sync client, over its own connection to the in-process server. It can go offline,
/// restart (close and reopen its database) and lose a push's answer.
/// </summary>
internal sealed class SimulatedDevice : IDisposable
{
    private readonly string _root;
    private readonly InProcessSyncServer _server;
    private readonly HttpClient _http;

    public SimulatedDevice(string name, string owner, string folder, ApplicationOperationPostgresHarness harness,
        IServiceProvider app)
    {
        Name = name;
        Owner = owner;
        _root = Path.Combine(folder, name);
        _server = new InProcessSyncServer(harness, app);
        _http = new HttpClient(_server) { BaseAddress = new Uri("http://sync.invalid/") };
        Open();
    }

    public string Name { get; }

    /// <summary>The install's id, as an app keeps it across restarts: a GUID, which the push requires.</summary>
    public string DeviceId { get; } = Guid.NewGuid().ToString();

    public string Owner { get; }
    public bool Online { get; set; } = true;
    public DeviceDatabases Databases { get; private set; } = null!;
    public DeviceVocabularyProgressService Progress { get; private set; } = null!;
    public DeviceHistoryWriter History { get; private set; } = null!;
    public DeviceUserProfileStore Profiles { get; private set; } = null!;

    /// <summary>The start's save on this device.</summary>
    public DeviceStartStore Start => new(Databases, new SignedIn(Owner), NullLogger<DeviceStartStore>.Instance);
    private DeviceSyncClient? _client;

    public void Restart()
    {
        Close();
        Open();
    }

    /// <summary>Push then pull, when online. A lost answer leaves the push queued, as on a phone.</summary>
    public async Task<DeviceSyncResult?> SyncAsync(bool loseTheAnswer = false)
    {
        if (!Online)
            return null;
        _server.LoseNextPushAnswer = loseTheAnswer;
        var client = await ClientAsync();
        try
        {
            return await client.SyncAsync(Owner, default);
        }
        catch (HttpRequestException) when (loseTheAnswer)
        {
            return null;
        }
        finally
        {
            _server.LoseNextPushAnswer = false;
        }
    }

    /// <summary>This device's scene photos: taken here, and stored ones it has downloaded.</summary>
    public DeviceScenePhotos ScenePhotos { get; private set; } = null!;

    /// <summary>A stored scene photo, as the Scene page asks for it: the device's copy, else downloaded.</summary>
    public async Task<byte[]?> LoadScenePhotoAsync(string id, string url) =>
        await (await ClientAsync()).LoadScenePhotoAsync(Owner, id, url, default);

    private async Task<DeviceSyncClient> ClientAsync() =>
        _client ??= new DeviceSyncClient(await Databases.ForOwnerAsync(Owner, default), _http,
            _ => Task.FromResult<string?>(Owner), DeviceId, NullLogger<DeviceSyncClient>.Instance, ScenePhotos);

    public async Task<long> PendingAsync()
    {
        var database = await Databases.ForOwnerAsync(Owner, default);
        await using var connection = await database.OpenAsync(default);
        return await DeviceOutbox.PendingCountAsync(connection, Owner, default);
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<SqliteDataReader, T> map,
        params (string Name, object? Value)[] args)
    {
        var database = await Databases.ForOwnerAsync(Owner, default);
        await using var connection = await database.OpenAsync(default);
        return await connection.QueryAsync(sql, map, default, args);
    }

    /// <summary>A write as another build of the app would make it, its queued changes included.</summary>
    public async Task WriteAsync(Func<SqliteConnection, SqliteTransaction, Task> write) =>
        await (await Databases.ForOwnerAsync(Owner, default)).WriteAsync(write, default);

    /// <summary>Every synced table's rows, as text, by table: what the comparison at the end reads.</summary>
    public async Task<SortedDictionary<string, List<string>>> SnapshotAsync()
    {
        var tables = await QueryAsync(
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_%' ESCAPE '\\' AND name NOT LIKE 'sqlite%'",
            r => r.GetString(0));
        var snapshot = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            var rows = await QueryAsync($"SELECT * FROM \"{table}\" ORDER BY \"Id\"", r =>
                string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i =>
                    r.GetName(i) + "=" + (r.IsDBNull(i) ? "null" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)))));
            snapshot[table] = rows;
        }
        return snapshot;
    }

    public void Dispose()
    {
        Close();
        _http.Dispose();
    }

    private void Open()
    {
        Databases = new DeviceDatabases(_root, NullLoggerFactory.Instance);
        ScenePhotos = new DeviceScenePhotos(Path.Combine(_root, DeviceScenePhotos.FolderName),
            NullLogger<DeviceScenePhotos>.Instance);
        var scope = new SignedIn(Owner);
        Progress = new DeviceVocabularyProgressService(Databases, scope, NullLogger<DeviceVocabularyProgressService>.Instance);
        History = new DeviceHistoryWriter(Databases, scope, NullLogger<DeviceHistoryWriter>.Instance);
        Profiles = new DeviceUserProfileStore(Databases, scope, NullLogger<DeviceUserProfileStore>.Instance);
        _client = null;
    }

    private void Close()
    {
        Databases.Dispose();
        SqliteConnection.ClearAllPools();
    }

    private sealed class SignedIn(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}
