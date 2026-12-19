using Microsoft.Data.Sqlite;

namespace SentenceStudio.DeviceData.Legacy;

/// <summary>A local change CoreSync recorded on this device and has not uploaded.</summary>
public sealed record LegacyPendingChange(string Table, string RowId, string Operation);

/// <summary>A row the learner owns in the old database that the new device database does not have.</summary>
public sealed record LegacyLocalOnlyRow(string Table, string RowId);

/// <summary>
/// Read-only access to an existing MAUI install's database (<c>sstudio.db3</c>: the EF Core schema
/// plus CoreSync's tracking tables), for moving it onto the device data layer
/// (docs/maui-device-layer-plan.md). Every connection opens the file read-only, so the old database,
/// its <c>-wal</c> and its <c>-shm</c> are never written here.
/// </summary>
public static class LegacyCoreSyncInstall
{
    /// <summary>
    /// The synced tables and how a row's owner is found, as in <c>SyncRowOwners</c>: a column that
    /// names the owner, or the owner of a parent row. A row nobody provably owns is never listed.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> OwnedRowQueries = BuildOwnedRowQueries();

    private static Dictionary<string, string> BuildOwnedRowQueries()
    {
        var queries = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["UserProfile"] = """SELECT "Id" FROM "UserProfile" WHERE lower("Id") = $owner""",
            ["VocabularyWord"] = """SELECT "Id" FROM "VocabularyWord" WHERE lower("UserProfileId") = $owner""",
            ["ResourceVocabularyMapping"] = """
                SELECT m."Id" FROM "ResourceVocabularyMapping" m
                JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                WHERE lower(r."UserProfileId") = $owner
                """,
            ["VocabularyLearningContext"] = """
                SELECT c."Id" FROM "VocabularyLearningContext" c
                JOIN "VocabularyProgress" p ON p."Id" = c."VocabularyProgressId"
                WHERE lower(p."UserId") = $owner
                """,
            ["PhraseConstituent"] = """
                SELECT pc."Id" FROM "PhraseConstituent" pc
                JOIN "VocabularyWord" w ON w."Id" = pc."PhraseWordId"
                WHERE lower(w."UserProfileId") = $owner
                """,
        };
        foreach (var table in new[] { "MinimalPair", "MinimalPairSession", "MinimalPairAttempt", "ActivitySession", "VocabularyProgress" })
            queries[table] = $"""SELECT "Id" FROM "{table}" WHERE lower("UserId") = $owner""";
        foreach (var table in new[]
                 {
                     "LearningResource", "SkillProfile", "Conversation", "ConversationChunk", "MonitoredChannel",
                     "VideoImport", "DailyPlan", "DailyPlanCompletion", "UserActivity", "DiaryEntry",
                     "NumberAttempt", "NumberMasteryProgress", "WordAssociationScore", "StreamHistory",
                     "ConversationMemoryState", "SceneImage", "ConversationScenario", "ExampleSentence",
                     "VocabularyLookup", "VocabularyDuplicateDecision", "SelfStudyRecent",
                     "VocabularyStageChange", "LearnerSetting",
                 })
            queries[table] = $"""SELECT "Id" FROM "{table}" WHERE lower("UserProfileId") = $owner""";
        return queries;
    }

    /// <summary>A connection that cannot write the file it opens.</summary>
    public static SqliteConnection OpenReadOnly(string path) =>
        new(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());

    /// <summary>
    /// The changes made on this device that CoreSync has not uploaded: tracking rows with no source
    /// (<c>SRC IS NULL</c>) above the remote anchor's <c>LOCAL_VERSION</c>. Null when the file was
    /// never provisioned for CoreSync, so its sync state cannot be read.
    /// </summary>
    public static async Task<IReadOnlyList<LegacyPendingChange>?> PendingChangesAsync(
        string path, CancellationToken cancellationToken)
    {
        await using var connection = OpenReadOnly(path);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (!await HasTableAsync(connection, "__CORE_SYNC_CT", cancellationToken).ConfigureAwait(false))
            return null;

        long anchor = 0;
        if (await HasTableAsync(connection, "__CORE_SYNC_REMOTE_ANCHOR", cancellationToken).ConfigureAwait(false))
        {
            await using var anchorCommand = connection.CreateCommand();
            anchorCommand.CommandText = "SELECT MAX(LOCAL_VERSION) FROM __CORE_SYNC_REMOTE_ANCHOR";
            if (await anchorCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long version)
                anchor = version;
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TBL, PK_TEXT, OP FROM __CORE_SYNC_CT
            WHERE SRC IS NULL AND ID > $anchor ORDER BY ID
            """;
        command.Parameters.AddWithValue("$anchor", anchor);
        var pending = new List<LegacyPendingChange>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            pending.Add(new(reader.GetString(0), reader.IsDBNull(1) ? "" : reader.GetString(1), reader.GetString(2)));
        return pending;
    }

    /// <summary>
    /// Copies the old database to <paramref name="backupPath"/> with SQLite's online backup, reading
    /// the source read-only (committed WAL content is included), then checks the copy: integrity
    /// check "ok" and the same row count in every table. Throws when the copy does not match.
    /// </summary>
    public static async Task BackupAsync(string path, string backupPath, CancellationToken cancellationToken)
    {
        if (File.Exists(backupPath))
            throw new IOException($"A backup already exists at {backupPath}.");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        await using (var source = OpenReadOnly(path))
        await using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
                     {
                         DataSource = backupPath,
                         Mode = SqliteOpenMode.ReadWriteCreate,
                         Pooling = false,
                     }.ToString()))
        {
            await source.OpenAsync(cancellationToken).ConfigureAwait(false);
            await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
            source.BackupDatabase(destination);
        }

        await using var original = OpenReadOnly(path);
        await using var copy = OpenReadOnly(backupPath);
        await original.OpenAsync(cancellationToken).ConfigureAwait(false);
        await copy.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var integrity = copy.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check";
            var result = await integrity.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
            if (!string.Equals(result, "ok", StringComparison.Ordinal))
                throw new InvalidDataException($"The backup at {backupPath} failed its integrity check: {result}.");
        }

        foreach (var table in await TablesAsync(original, cancellationToken).ConfigureAwait(false))
        {
            var expected = await CountAsync(original, table, cancellationToken).ConfigureAwait(false);
            var actual = await CountAsync(copy, table, cancellationToken).ConfigureAwait(false);
            if (expected != actual)
                throw new InvalidDataException(
                    $"The backup at {backupPath} has {actual} rows in {table}; the original has {expected}.");
        }
    }

    /// <summary>
    /// The rows <paramref name="ownerId"/> owns in the old database that the device database at
    /// <paramref name="devicePath"/> does not have, for every synced table both files hold.
    /// </summary>
    public static async Task<IReadOnlyList<LegacyLocalOnlyRow>> LocalOnlyRowsAsync(
        string legacyPath, string devicePath, string ownerId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(ownerId, out var owner))
            throw new UnauthorizedAccessException("Comparing an old install needs a signed-in owner.");
        await using var legacy = OpenReadOnly(legacyPath);
        await using var device = OpenReadOnly(devicePath);
        await legacy.OpenAsync(cancellationToken).ConfigureAwait(false);
        await device.OpenAsync(cancellationToken).ConfigureAwait(false);
        var legacyTables = (await TablesAsync(legacy, cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var deviceTables = (await TablesAsync(device, cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

        var missing = new List<LegacyLocalOnlyRow>();
        foreach (var (table, query) in OwnedRowQueries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            // A parent-owned table needs its parent in the old file to resolve an owner.
            if (!legacyTables.Contains(table) || !deviceTables.Contains(table)
                || !ParentsPresent(table, legacyTables))
                continue;
            var owned = new List<string>();
            await using (var command = legacy.CreateCommand())
            {
                command.CommandText = query;
                command.Parameters.AddWithValue("$owner", owner.ToString("D"));
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    if (!reader.IsDBNull(0))
                        owned.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
            }
            if (owned.Count == 0)
                continue;

            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = device.CreateCommand())
            {
                command.CommandText = $"""SELECT "Id" FROM "{table}" """;
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    if (!reader.IsDBNull(0))
                        present.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
            }
            missing.AddRange(owned.Where(id => !present.Contains(id)).Select(id => new LegacyLocalOnlyRow(table, id)));
        }
        return missing;
    }

    private static bool ParentsPresent(string table, HashSet<string> tables) => table switch
    {
        "ResourceVocabularyMapping" => tables.Contains("LearningResource"),
        "VocabularyLearningContext" => tables.Contains("VocabularyProgress"),
        "PhraseConstituent" => tables.Contains("VocabularyWord"),
        _ => true,
    };

    private static async Task<bool> HasTableAsync(SqliteConnection connection, string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name COLLATE NOCASE)";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) == 1;
    }

    private static async Task<List<string>> TablesAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            tables.Add(reader.GetString(0));
        return tables;
    }

    private static async Task<long> CountAsync(SqliteConnection connection, string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""SELECT COUNT(*) FROM "{table.Replace("\"", "\"\"", StringComparison.Ordinal)}" """;
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
    }
}
