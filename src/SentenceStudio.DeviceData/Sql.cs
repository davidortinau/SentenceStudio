using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SentenceStudio.DeviceData;

/// <summary>
/// Plain SQL against the device database: parameters by name (<c>@owner</c>) and rows read by
/// column name. Values go in through <see cref="DeviceValues.ToDb"/>, so times, dates, flags and
/// enums are stored one way everywhere.
/// </summary>
public static class Sql
{
    public static async Task<int> ExecuteAsync(this SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static Task<int> ExecuteAsync(this SqliteConnection connection,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] args) =>
        connection.ExecuteAsync(null, sql, cancellationToken, args);

    public static async Task<List<T>> QueryAsync<T>(this SqliteConnection connection, SqliteTransaction? transaction,
        string sql, Func<SqliteDataReader, T> map, CancellationToken cancellationToken,
        params (string Name, object? Value)[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            rows.Add(map(reader));
        return rows;
    }

    public static Task<List<T>> QueryAsync<T>(this SqliteConnection connection,
        string sql, Func<SqliteDataReader, T> map, CancellationToken cancellationToken,
        params (string Name, object? Value)[] args) =>
        connection.QueryAsync(null, sql, map, cancellationToken, args);

    public static async Task<T?> FirstOrDefaultAsync<T>(this SqliteConnection connection, SqliteTransaction? transaction,
        string sql, Func<SqliteDataReader, T> map, CancellationToken cancellationToken,
        params (string Name, object? Value)[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? map(reader) : default;
    }

    public static Task<T?> FirstOrDefaultAsync<T>(this SqliteConnection connection,
        string sql, Func<SqliteDataReader, T> map, CancellationToken cancellationToken,
        params (string Name, object? Value)[] args) =>
        connection.FirstOrDefaultAsync(null, sql, map, cancellationToken, args);

    public static async Task<long> CountAsync(this SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    public static Task<long> CountAsync(this SqliteConnection connection,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] args) =>
        connection.CountAsync(null, sql, cancellationToken, args);

    public static async Task<bool> ExistsAsync(this SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] args) =>
        await connection.CountAsync(transaction, $"SELECT EXISTS ({sql})", cancellationToken, args)
            .ConfigureAwait(false) != 0;

    public static Task<bool> ExistsAsync(this SqliteConnection connection,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] args) =>
        connection.ExistsAsync(null, sql, cancellationToken, args);

    /// <summary>
    /// <c>@name0, @name1, ...</c> for an IN list, with the matching arguments. SQLite allows
    /// 32,766 parameters; callers chunk lists beyond a few thousand.
    /// </summary>
    public static (string Placeholders, (string Name, object? Value)[] Args) InList(string name, IEnumerable<object?> values)
    {
        var args = values.Select((value, index) => ($"@{name}{index}", value)).ToArray();
        return (args.Length == 0 ? "NULL" : string.Join(", ", args.Select(arg => arg.Item1)), args);
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, (string Name, object? Value)[] args)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue(name, DeviceValues.ToDb(value));
        return command;
    }

    // Reading a row by column name.

    public static string Str(this SqliteDataReader reader, string column) => reader.GetString(reader.GetOrdinal(column));

    public static string? StrOrNull(this SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    public static int Int(this SqliteDataReader reader, string column) => reader.GetInt32(reader.GetOrdinal(column));

    public static int? IntOrNull(this SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    public static long Long(this SqliteDataReader reader, string column) => reader.GetInt64(reader.GetOrdinal(column));

    public static double Double(this SqliteDataReader reader, string column) => reader.GetDouble(reader.GetOrdinal(column));

    public static double? DoubleOrNull(this SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
    }

    public static float Float(this SqliteDataReader reader, string column) => (float)reader.Double(column);

    public static float? FloatOrNull(this SqliteDataReader reader, string column) => (float?)reader.DoubleOrNull(column);

    public static bool Bool(this SqliteDataReader reader, string column) => reader.GetInt64(reader.GetOrdinal(column)) != 0;

    public static bool? BoolOrNull(this SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal) != 0;
    }

    /// <summary>A stored time, as UTC.</summary>
    public static DateTime Time(this SqliteDataReader reader, string column) =>
        DeviceValues.ParseTime(reader.GetString(reader.GetOrdinal(column)));

    public static DateTime? TimeOrNull(this SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : DeviceValues.ParseTime(reader.GetString(ordinal));
    }

    public static DateOnly Date(this SqliteDataReader reader, string column) =>
        DateOnly.ParseExact(reader.GetString(reader.GetOrdinal(column))[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool Has(this SqliteDataReader reader, string column)
    {
        for (var i = 0; i < reader.FieldCount; i++)
            if (string.Equals(reader.GetName(i), column, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}

/// <summary>How the device stores values. Times are UTC text that sorts as it reads.</summary>
public static class DeviceValues
{
    /// <summary>Fixed width, so stored times compare correctly as text.</summary>
    public const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fffffff";

    public static string Time(DateTime value) =>
        (value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value).ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTime ParseTime(string value) =>
        Infinity(value) ?? DateTime.Parse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    // PostgreSQL keeps DateTime.MinValue and MaxValue written through Npgsql as -infinity and
    // infinity, and to_jsonb sends them as those words. Production has such rows.
    private static DateTime? Infinity(string value) => value switch
    {
        "-infinity" => DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
        "infinity" => DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc),
        _ => null,
    };

    /// <summary>
    /// A time sent by the server (ISO 8601, with or without an offset, any number of fraction
    /// digits, or PostgreSQL's -infinity and infinity) in the stored form; null when
    /// <paramref name="value"/> is not a time.
    /// </summary>
    public static string? NormalizeTime(string value)
    {
        if (Infinity(value) is { } bound)
            return Time(bound);
        if (value.Length < 19 || value[4] != '-' || value[7] != '-' || (value[10] != 'T' && value[10] != ' ')
            || value[13] != ':' || value[16] != ':')
            return null;
        return DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? Time(parsed)
            : null;
    }

    public static object ToDb(object? value) => value switch
    {
        null => DBNull.Value,
        DateTime time => Time(time),
        DateTimeOffset offset => Time(offset.UtcDateTime),
        DateOnly date => Date(date),
        bool flag => flag ? 1L : 0L,
        Enum e => Convert.ToInt64(e, CultureInfo.InvariantCulture),
        Guid guid => guid.ToString(),
        float number => (double)number,
        _ => value,
    };
}
