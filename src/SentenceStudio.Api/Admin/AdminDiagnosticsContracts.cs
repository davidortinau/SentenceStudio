namespace SentenceStudio.Api.Admin;

/// <summary>The build that answered: its version, its git commit and its Container Apps revision.</summary>
/// <param name="Version">The version without the commit; null when the build carries none of the expected shape.</param>
/// <param name="Commit">The 40-character commit the build was made from; null when it carries none.</param>
/// <param name="Revision">The Container Apps revision (<c>CONTAINER_APP_REVISION</c>); null off Container Apps.</param>
public sealed record AdminDiagnosticsBuild(string? Version, string? Commit, string? Revision);

/// <summary>One EF context's migrations: what the database has applied and how it compares with this build.</summary>
/// <param name="Context">A code: <c>application</c>, <c>coach</c>, <c>feedback</c> or <c>admin</c>.</param>
/// <param name="HistoryTable">The context's history table.</param>
/// <param name="HistoryTableFound">False when the database has no such table: nothing of this context was ever applied.</param>
/// <param name="Applied">Applied migrations, newest first.</param>
/// <param name="UnknownToBuild">Applied migrations this build does not have: the database is ahead of the build.</param>
/// <param name="NotApplied">Migrations this build has that the database has not applied.</param>
public sealed record AdminDiagnosticsMigrations(
    string Context,
    string HistoryTable,
    bool HistoryTableFound,
    IReadOnlyList<string> Applied,
    IReadOnlyList<string> UnknownToBuild,
    IReadOnlyList<string> NotApplied);

public sealed record AdminDiagnosticsColumn(string Name, string Type, bool Nullable);

public sealed record AdminDiagnosticsTable(string Schema, string Name, IReadOnlyList<AdminDiagnosticsColumn> Columns);

public sealed record AdminDiagnosticsIndex(string Schema, string Table, string Name, bool Unique);

public sealed record AdminDiagnosticsTrigger(string Schema, string Table, string Name);

public sealed record AdminDiagnosticsFunction(string Schema, string Name);

/// <summary>Values read that did not have an allowed shape, so were counted and left out.</summary>
/// <param name="Names">Listed items (tables, columns, indexes, triggers, functions) left out because a name they carry had another shape; a table left out takes its columns with it uncounted.</param>
/// <param name="ColumnTypes">Column types, left out of their column, which is listed without them as <c>unknown</c>.</param>
/// <param name="MigrationIds">Migration ids read from a history table.</param>
/// <param name="BuildValues">The build's version, commit or revision.</param>
public sealed record AdminDiagnosticsNonConforming(int Names, int ColumnTypes, int MigrationIds, int BuildValues);

/// <summary>
/// <c>GET /api/admin/sync-health/schema</c>: what is deployed, and what the database holds, from
/// one snapshot.
/// </summary>
/// <param name="SnapshotUtc">When the snapshot the report read was taken (the database's clock).</param>
/// <param name="Tables">Tables in the app's schemas, by schema and name, each with its columns in order.</param>
public sealed record AdminDiagnosticsSchema(
    DateTime SnapshotUtc,
    AdminDiagnosticsBuild Build,
    IReadOnlyList<AdminDiagnosticsMigrations> Migrations,
    IReadOnlyList<AdminDiagnosticsTable> Tables,
    IReadOnlyList<AdminDiagnosticsIndex> Indexes,
    IReadOnlyList<AdminDiagnosticsTrigger> Triggers,
    IReadOnlyList<AdminDiagnosticsFunction> Functions,
    AdminDiagnosticsNonConforming NonConforming);

public sealed record AdminDiagnosticsTableCount(string Schema, string Name, long Rows);

/// <summary><c>GET /api/admin/sync-health/tables</c>: an exact row count per table, from one snapshot.</summary>
/// <param name="NonConformingNames">Tables whose name did not have the allowed shape: not counted and not listed.</param>
public sealed record AdminDiagnosticsTableCounts(
    DateTime SnapshotUtc,
    IReadOnlyList<AdminDiagnosticsTableCount> Tables,
    int NonConformingNames);
