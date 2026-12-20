using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.DeviceData;

/// <summary>
/// One SQLite file on the device. Reads open their own connection (WAL lets them run beside a
/// write); writes go one at a time through <see cref="WriteAsync{T}"/>, in a transaction.
/// The schema is a list of numbered scripts (Schema/NNN_name.sql) applied in order and recorded
/// in <c>PRAGMA user_version</c>.
/// </summary>
public sealed class DeviceDatabase : IDisposable
{
    private static int _initialized;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly ILogger _logger;
    private volatile bool _ready;

    public DeviceDatabase(string path, ILogger<DeviceDatabase> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        _logger = logger;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
            SQLitePCL.Batteries_V2.Init();
    }

    public string Path { get; }

    /// <summary>The schema version this build knows: the number of its last script.</summary>
    public static int SchemaVersion => Scripts().LastOrDefault().Version;

    /// <summary>Creates the file when absent and applies the scripts it has not had yet.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await _writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            await using var connection = await OpenCoreAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            var current = Convert.ToInt32(await ScalarAsync(connection, null, "PRAGMA user_version;", cancellationToken)
                .ConfigureAwait(false));
            foreach (var (version, name) in Scripts())
            {
                if (version <= current)
                    continue;
                await using var transaction = (SqliteTransaction)await connection
                    .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await ExecuteAsync(connection, transaction, ReadScript(name), cancellationToken).ConfigureAwait(false);
                // PRAGMA takes no parameters; the version is a number from this assembly.
                await ExecuteAsync(connection, transaction, $"PRAGMA user_version = {version};", cancellationToken)
                    .ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Device database: applied schema script {Script}", name);
            }
            _ready = true;
        }
        finally
        {
            _writer.Release();
        }
    }

    /// <summary>A connection for reading. The caller disposes it.</summary>
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (!_ready)
            throw new InvalidOperationException("The device database is not migrated yet.");
        return await OpenCoreAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs <paramref name="work"/> in a write transaction, one writer at a time.</summary>
    public async Task<T> WriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, Task<T>> work, CancellationToken cancellationToken)
    {
        if (!_ready)
            throw new InvalidOperationException("The device database is not migrated yet.");
        await _writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        T result;
        bool queued;
        try
        {
            await using var connection = await OpenCoreAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var before = await LastQueuedAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            result = await work(connection, transaction).ConfigureAwait(false);
            queued = await LastQueuedAsync(connection, transaction, cancellationToken).ConfigureAwait(false) > before;
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writer.Release();
        }
        if (queued)
        {
            // The write has committed: a failing listener must not report it as failed.
            try { OutboxQueued?.Invoke(); }
            catch (Exception ex) { _logger.LogError(ex, "Device database: an outbox listener failed"); }
        }
        return result;
    }

    /// <summary>
    /// Raised after a write transaction that queued a change for the server has committed, so
    /// the app can schedule a sync (every store writes through <see cref="WriteAsync{T}"/>).
    /// Raised on the writer's thread, outside the writer lock.
    /// </summary>
    public event Action? OutboxQueued;

    private static Task<long> LastQueuedAsync(SqliteConnection connection, SqliteTransaction transaction,
        CancellationToken cancellationToken) =>
        connection.CountAsync(transaction, "SELECT COALESCE(MAX(\"Seq\"), 0) FROM \"_sync_outbox\"", cancellationToken);

    public Task WriteAsync(Func<SqliteConnection, SqliteTransaction, Task> work, CancellationToken cancellationToken) =>
        WriteAsync<bool>(async (connection, transaction) =>
        {
            await work(connection, transaction).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    public void Dispose() => _writer.Dispose();

    private async Task<SqliteConnection> OpenCoreAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = OFF;",
                cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static Task<int> ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return Run(command, cancellationToken);

        static async Task<int> Run(SqliteCommand command, CancellationToken cancellationToken)
        {
            await using (command)
                return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string ScriptPrefix = "SentenceStudio.DeviceData.Schema.";

    private static IEnumerable<(int Version, string Name)> Scripts() =>
        typeof(DeviceDatabase).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ScriptPrefix, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .Select(name => (Version: int.Parse(name.AsSpan(ScriptPrefix.Length, 3)), Name: name))
            .OrderBy(script => script.Version);

    private static string ReadScript(string name)
    {
        using var stream = typeof(DeviceDatabase).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Schema script {name} is missing from the build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
