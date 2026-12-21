using System.Data;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SentenceStudio.Api.Admin.Persistence;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Feedback.Persistence;
using SentenceStudio.Api.Startup;
using SentenceStudio.Data;

namespace SentenceStudio.Api.Admin;

/// <summary>
/// Reads the diagnostics reports from the PostgreSQL catalog and the migration history tables,
/// each report in one <c>REPEATABLE READ</c> snapshot so its numbers agree with each other.
/// </summary>
/// <remarks>
/// Reading and shaping are separate: <see cref="ReadSchemaAsync"/> returns what the database said,
/// as it said it, and <see cref="BuildSchema"/> keeps only values of an allowed shape
/// (<see cref="AdminDiagnosticsPatterns"/>). The shaping is tested on hostile input without a server.
/// </remarks>
internal static class AdminDiagnosticsReader
{
    /// <summary>An EF context the API migrates, and where it records what it applied.</summary>
    internal sealed record ContextHistory(string Context, string HistoryTable);

    internal static readonly IReadOnlyList<ContextHistory> Contexts =
    [
        new("application", "__EFMigrationsHistory"),
        new("coach", StartupDbContextFactory.CoachMigrationsHistoryTable),
        new("feedback", FeedbackSchema.MigrationsHistoryTable),
        new("admin", AdminSchema.MigrationsHistoryTable)
    ];

    internal sealed record RawHistory(string Context, string HistoryTable, bool Found, IReadOnlyList<string> Applied);

    internal sealed record RawTable(string Schema, string Name);

    internal sealed record RawColumn(string Schema, string Table, string Name, string Type, bool Nullable);

    internal sealed record RawSchema(
        DateTime SnapshotUtc,
        IReadOnlyList<RawHistory> Histories,
        IReadOnlyList<RawTable> Tables,
        IReadOnlyList<RawColumn> Columns,
        IReadOnlyList<AdminDiagnosticsIndex> Indexes,
        IReadOnlyList<AdminDiagnosticsTrigger> Triggers,
        IReadOnlyList<AdminDiagnosticsFunction> Functions);

    internal sealed record RawTableCounts(DateTime SnapshotUtc, IReadOnlyList<RawTable> Tables, IReadOnlyList<long?> Rows);

    // The app's schemas: everything but PostgreSQL's own, and nothing an extension installed.
    private const string AppSchema = """
        n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_%'
        """;

    private const string AppTables = $"""
        SELECT c.oid, n.nspname, c.relname
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE c.relkind IN ('r', 'p') AND NOT c.relispartition AND {AppSchema}
          AND NOT EXISTS (SELECT 1 FROM pg_depend d
                          WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')
        """;

    /// <summary>The migrations this build carries, per context, newest last. Read once: they are compiled in.</summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> KnownMigrations => Known.Value;

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<string>>> Known = new(() =>
    {
        // No connection is opened: the migrations are read from the assemblies.
        const string nowhere = "Host=diagnostics.invalid;Database=unused";
        using var application = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(nowhere).Options);
        using var coach = new CoachDbContext(new DbContextOptionsBuilder<CoachDbContext>().UseNpgsql(nowhere).Options);
        using var feedback = new FeedbackDbContext(
            new DbContextOptionsBuilder<FeedbackDbContext>().UseNpgsql(nowhere).Options);
        using var admin = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>().UseNpgsql(nowhere).Options);
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["application"] = [.. application.Database.GetMigrations()],
            ["coach"] = [.. coach.Database.GetMigrations()],
            ["feedback"] = [.. feedback.Database.GetMigrations()],
            ["admin"] = [.. admin.Database.GetMigrations()]
        };
    });

    /// <summary>The build's informational version: <c>1.0.0+&lt;commit&gt;</c> when the SDK knew the commit.</summary>
    internal static string? InformationalVersion() =>
        typeof(AdminDiagnosticsReader).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    public static async Task<RawSchema> ReadSchemaAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var snapshot = await SnapshotAsync(connection, transaction, ct);

        var histories = new List<RawHistory>(Contexts.Count);
        foreach (var context in Contexts)
        {
            var quoted = Quote(context.HistoryTable);
            var found = (await QueryAsync(connection, transaction, "SELECT to_regclass(@name) IS NOT NULL",
                r => r.GetBoolean(0), ct, ("name", quoted))).Single();
            var applied = found
                ? await QueryAsync(connection, transaction,
                    $"""SELECT "MigrationId" FROM {quoted} ORDER BY "MigrationId" DESC""", r => r.GetString(0), ct)
                : [];
            histories.Add(new RawHistory(context.Context, context.HistoryTable, found, applied));
        }

        var tables = await QueryAsync(connection, transaction,
            $"WITH t AS ({AppTables}) SELECT nspname, relname FROM t ORDER BY 1, 2",
            r => new RawTable(r.GetString(0), r.GetString(1)), ct);
        var columns = await QueryAsync(connection, transaction, $"""
            WITH t AS ({AppTables})
            SELECT t.nspname, t.relname, a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull
            FROM t JOIN pg_attribute a ON a.attrelid = t.oid
            WHERE a.attnum > 0 AND NOT a.attisdropped
            ORDER BY t.nspname, t.relname, a.attnum
            """, r => new RawColumn(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4)), ct);
        var indexes = await QueryAsync(connection, transaction, $"""
            WITH t AS ({AppTables})
            SELECT t.nspname, t.relname, i.relname, x.indisunique
            FROM t JOIN pg_index x ON x.indrelid = t.oid JOIN pg_class i ON i.oid = x.indexrelid
            ORDER BY 1, 2, 3
            """, r => new AdminDiagnosticsIndex(r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3)), ct);
        var triggers = await QueryAsync(connection, transaction, $"""
            WITH t AS ({AppTables})
            SELECT t.nspname, t.relname, g.tgname
            FROM t JOIN pg_trigger g ON g.tgrelid = t.oid
            WHERE NOT g.tgisinternal
            ORDER BY 1, 2, 3
            """, r => new AdminDiagnosticsTrigger(r.GetString(0), r.GetString(1), r.GetString(2)), ct);
        var functions = await QueryAsync(connection, transaction, $"""
            SELECT DISTINCT n.nspname, p.proname
            FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE {AppSchema}
              AND NOT EXISTS (SELECT 1 FROM pg_depend d
                              WHERE d.classid = 'pg_proc'::regclass AND d.objid = p.oid AND d.deptype = 'e')
            ORDER BY 1, 2
            """, r => new AdminDiagnosticsFunction(r.GetString(0), r.GetString(1)), ct);

        await transaction.CommitAsync(ct);
        return new RawSchema(snapshot, histories, tables, columns, indexes, triggers, functions);
    }

    public static async Task<RawTableCounts> ReadTableCountsAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var snapshot = await SnapshotAsync(connection, transaction, ct);
        var tables = await QueryAsync(connection, transaction,
            $"WITH t AS ({AppTables}) SELECT nspname, relname FROM t ORDER BY 1, 2",
            r => new RawTable(r.GetString(0), r.GetString(1)), ct);

        var rows = new List<long?>(tables.Count);
        foreach (var table in tables)
        {
            // Only a name of the allowed shape is put into SQL, and it is quoted as well.
            if (!AdminDiagnosticsPatterns.IsName(table.Schema) || !AdminDiagnosticsPatterns.IsName(table.Name))
            {
                rows.Add(null);
                continue;
            }

            rows.Add((await QueryAsync(connection, transaction,
                $"SELECT count(*) FROM {Quote(table.Schema)}.{Quote(table.Name)}", r => r.GetInt64(0), ct)).Single());
        }

        await transaction.CommitAsync(ct);
        return new RawTableCounts(snapshot, tables, rows);
    }

    /// <summary>The schema report, holding only values of an allowed shape and counting the rest.</summary>
    public static AdminDiagnosticsSchema BuildSchema(
        RawSchema raw,
        string? informationalVersion,
        string? revision,
        IReadOnlyDictionary<string, IReadOnlyList<string>> known)
    {
        int names = 0, types = 0, migrationIds = 0, buildValues = 0;

        bool Named(params string[] values)
        {
            if (values.All(AdminDiagnosticsPatterns.IsName))
            {
                return true;
            }

            names++;
            return false;
        }

        var (version, commit) = SplitVersion(informationalVersion);
        if (informationalVersion is not null && version is null)
        {
            buildValues++;
        }

        if (informationalVersion?.Contains('+') == true && commit is null)
        {
            buildValues++;
        }

        string? keptRevision = null;
        if (!string.IsNullOrEmpty(revision))
        {
            if (AdminDiagnosticsPatterns.IsRevision(revision))
            {
                keptRevision = revision;
            }
            else
            {
                buildValues++;
            }
        }

        var migrations = new List<AdminDiagnosticsMigrations>(raw.Histories.Count);
        foreach (var history in raw.Histories)
        {
            var applied = new List<string>(history.Applied.Count);
            foreach (var id in history.Applied)
            {
                if (AdminDiagnosticsPatterns.IsMigrationId(id))
                {
                    applied.Add(id);
                }
                else
                {
                    migrationIds++;
                }
            }

            var builds = known.TryGetValue(history.Context, out var list) ? list : [];
            migrations.Add(new AdminDiagnosticsMigrations(
                history.Context,
                history.HistoryTable,
                history.Found,
                applied,
                [.. applied.Where(id => !builds.Contains(id, StringComparer.Ordinal))],
                [.. builds.Where(id => !history.Applied.Contains(id, StringComparer.Ordinal)).Reverse()]));
        }

        var columnsByTable = raw.Columns.ToLookup(c => (c.Schema, c.Table));
        var tables = new List<AdminDiagnosticsTable>(raw.Tables.Count);
        foreach (var table in raw.Tables)
        {
            if (!Named(table.Schema, table.Name))
            {
                continue;
            }

            var columns = new List<AdminDiagnosticsColumn>();
            foreach (var column in columnsByTable[(table.Schema, table.Name)])
            {
                if (!Named(column.Name))
                {
                    continue;
                }

                var type = column.Type;
                if (!AdminDiagnosticsPatterns.IsColumnType(type))
                {
                    types++;
                    type = "unknown";
                }

                columns.Add(new AdminDiagnosticsColumn(column.Name, type, column.Nullable));
            }

            tables.Add(new AdminDiagnosticsTable(table.Schema, table.Name, columns));
        }

        return new AdminDiagnosticsSchema(
            AsUtc(raw.SnapshotUtc),
            new AdminDiagnosticsBuild(version, commit, keptRevision),
            migrations,
            tables,
            [.. raw.Indexes.Where(i => Named(i.Schema, i.Table, i.Name))],
            [.. raw.Triggers.Where(t => Named(t.Schema, t.Table, t.Name))],
            [.. raw.Functions.Where(f => Named(f.Schema, f.Name))],
            new AdminDiagnosticsNonConforming(names, types, migrationIds, buildValues));
    }

    /// <summary>The row counts, holding only tables whose names have the allowed shape and counting the rest.</summary>
    public static AdminDiagnosticsTableCounts BuildTableCounts(RawTableCounts raw)
    {
        var tables = new List<AdminDiagnosticsTableCount>(raw.Tables.Count);
        var nonConforming = 0;
        for (var i = 0; i < raw.Tables.Count; i++)
        {
            var table = raw.Tables[i];
            if (raw.Rows[i] is { } rows
                && AdminDiagnosticsPatterns.IsName(table.Schema)
                && AdminDiagnosticsPatterns.IsName(table.Name))
            {
                tables.Add(new AdminDiagnosticsTableCount(table.Schema, table.Name, rows));
            }
            else
            {
                nonConforming++;
            }
        }

        return new AdminDiagnosticsTableCounts(AsUtc(raw.SnapshotUtc), tables, nonConforming);
    }

    /// <summary>Splits <c>1.0.0+&lt;commit&gt;</c>; each half is null unless it has the expected shape.</summary>
    internal static (string? Version, string? Commit) SplitVersion(string? informationalVersion)
    {
        if (string.IsNullOrEmpty(informationalVersion))
        {
            return (null, null);
        }

        var plus = informationalVersion.IndexOf('+');
        var version = plus < 0 ? informationalVersion : informationalVersion[..plus];
        var commit = plus < 0 ? null : informationalVersion[(plus + 1)..];
        return (AdminDiagnosticsPatterns.IsVersion(version) ? version : null,
            AdminDiagnosticsPatterns.IsCommit(commit) ? commit : null);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static async Task<DateTime> SnapshotAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken ct) =>
        (await QueryAsync(connection, transaction, "SELECT now()", r => r.GetDateTime(0), ct)).Single();

    private static async Task<List<T>> QueryAsync<T>(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    // timestamptz reads back as UTC, or as local time under the legacy Npgsql switch the API runs with.
    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
