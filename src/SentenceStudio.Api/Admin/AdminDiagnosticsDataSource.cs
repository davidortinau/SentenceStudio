using Npgsql;
using SentenceStudio.Api.Coach.Opportunities.Digest;

namespace SentenceStudio.Api.Admin;

/// <summary>
/// The diagnostics reports' own small pool on the API's database, which PostgreSQL holds to
/// read-only.
/// </summary>
/// <remarks>
/// <para>
/// Not the EF contexts' connection: those write, and an EF transaction cannot be started under
/// the retry strategy (<c>RetryableTransaction</c>). The read-only setting is a startup option of
/// every session in this pool (<see cref="CoachOpportunityDigestConnection.ForReadOnly"/>), so a
/// write through it is refused by the server, whatever a report's code does.
/// </para>
/// <para>
/// Two connections at most, and each statement and lock wait bounded, so a slow report cannot
/// take the database's connections. The reports hold no transaction open
/// (<see cref="AdminDiagnosticsReader"/>), so a table's lock lasts only as long as its read. Created on first use:
/// a host that never serves a report opens nothing.
/// </para>
/// </remarks>
internal sealed class AdminDiagnosticsDataSource(string? connectionString) : IAsyncDisposable
{
    /// <summary>What the pool's sessions call themselves in <c>pg_stat_activity</c>.</summary>
    public const string ApplicationName = "sentencestudio-admin-diagnostics";

    public const int StatementTimeoutMilliseconds = 5000;
    public const int LockTimeoutMilliseconds = 1000;
    public const int MaxPoolSize = 2;

    private readonly Lazy<NpgsqlDataSource> _source = new(() => NpgsqlDataSource.Create(
        ConnectionStringFor(connectionString
            ?? throw new InvalidOperationException("The diagnostics reports need ConnectionStrings:sentencestudio."))));

    /// <summary>The API's connection string with the read-only session, the timeouts and the pool size applied.</summary>
    public static string ConnectionStringFor(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(
            CoachOpportunityDigestConnection.ForReadOnly(connectionString, ApplicationName));
        builder.Options =
            $"{builder.Options} -c statement_timeout={StatementTimeoutMilliseconds} -c lock_timeout={LockTimeoutMilliseconds}";
        builder.MaxPoolSize = MaxPoolSize;
        builder.MinPoolSize = 0;
        builder.CommandTimeout = 15;
        return builder.ConnectionString;
    }

    public ValueTask<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken) =>
        _source.Value.OpenConnectionAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_source.IsValueCreated)
        {
            await _source.Value.DisposeAsync();
        }
    }
}
