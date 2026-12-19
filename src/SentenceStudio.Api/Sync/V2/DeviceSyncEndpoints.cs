using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Sync.V2;

/// <summary>
/// The device sync protocol's two calls (docs/sync-contract.md): POST /api/sync/v2/pull and
/// POST /api/sync/v2/push. The owner is the bearer's profile; every read filters by it in SQL and
/// every write is checked against it. No owner, no data and no write.
/// </summary>
public static class DeviceSyncEndpoints
{
    internal const int DefaultPageSize = 1000;
    internal const int MaxPageSize = 5000;
    private const string CursorPrefix = "copy1";

    public static IEndpointRouteBuilder MapDeviceSync(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/sync/v2/pull", async (SyncPullRequest request, ClaimsPrincipal user,
                ApplicationDbContext db, CancellationToken cancellationToken) =>
                Owner(user) is { } owner
                    ? Results.Ok(await PullAsync(db, owner, request, cancellationToken))
                    : Results.Unauthorized())
            .RequireAuthorization();
        app.MapPost("/api/sync/v2/push", async (SyncPushRequest request, ClaimsPrincipal user,
                ApplicationDbContext db, ILoggerFactory loggers, CancellationToken cancellationToken) =>
                Owner(user) is { } owner
                    ? Results.Ok(await PushAsync(db, owner, request,
                        loggers.CreateLogger("DeviceSync"), cancellationToken))
                    : Results.Unauthorized())
            .RequireAuthorization();
        return app;
    }

    private static string? Owner(ClaimsPrincipal user) =>
        user.FindFirstValue(AuthClaimTypes.UserProfileId) is { Length: > 0 } owner ? owner : null;

    // Pull

    internal static async Task<SyncPullResponse> PullAsync(ApplicationDbContext db, string owner,
        SyncPullRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var limit = Math.Clamp(request.Limit ?? DefaultPageSize, 1, MaxPageSize);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            return request.Cursor is not null || request.Position <= 0
                ? await CopyPageAsync(connection, owner, request.Cursor, limit, cancellationToken)
                : await ChangesPageAsync(connection, owner, request.Position, limit, cancellationToken);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// A full copy, table by table in <see cref="DeviceSyncTables.All"/> order and by ID within a
    /// table. Its position is taken before the first row is read, by moving the owner's counter
    /// one on (which waits for any of the owner's writes still in progress): every change the
    /// copy might miss has a higher number and comes with the pulls after it. A change the copy
    /// already holds may come again; applying a row twice changes nothing.
    /// </summary>
    private static async Task<SyncPullResponse> CopyPageAsync(NpgsqlConnection connection, string owner,
        string? cursor, int limit, CancellationToken cancellationToken)
    {
        long position;
        int tableIndex;
        string lastId;
        if (cursor is null)
        {
            await using var bump = new NpgsqlCommand(
                """
                INSERT INTO "SyncOwnerVersion" AS v ("OwnerId", "Version") VALUES (@owner, 1)
                ON CONFLICT ("OwnerId") DO UPDATE SET "Version" = v."Version" + 1
                RETURNING v."Version"
                """, connection);
            bump.Parameters.AddWithValue("owner", owner);
            position = (long)(await bump.ExecuteScalarAsync(cancellationToken))!;
            (tableIndex, lastId) = (0, string.Empty);
        }
        else
        {
            (position, tableIndex, lastId) = ReadCursor(cursor);
        }

        var rows = new List<SyncPulledRow>(limit);
        while (tableIndex < DeviceSyncTables.All.Count && rows.Count < limit)
        {
            var table = DeviceSyncTables.All[tableIndex];
            await using var select = new NpgsqlCommand(
                $"""
                SELECT t."Id", to_jsonb(t)::text FROM "{table.Name}" t
                WHERE {table.OwnerCondition} AND t."Id" > @last
                ORDER BY t."Id" LIMIT @limit
                """, connection);
            select.Parameters.AddWithValue("owner", owner);
            select.Parameters.AddWithValue("last", lastId);
            select.Parameters.AddWithValue("limit", limit - rows.Count);
            var read = 0;
            await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    read++;
                    lastId = reader.GetString(0);
                    rows.Add(new SyncPulledRow(table.Name, lastId, Parse(reader.GetString(1))));
                }
            }
            if (rows.Count < limit)
                (tableIndex, lastId) = (tableIndex + 1, string.Empty);
        }

        var done = tableIndex >= DeviceSyncTables.All.Count;
        return new SyncPullResponse(rows, done ? position : 0,
            done ? null : WriteCursor(position, tableIndex, lastId), More: !done);
    }

    /// <summary>The owner's changes after <paramref name="after"/>, oldest first, as rows as they are now.</summary>
    private static async Task<SyncPullResponse> ChangesPageAsync(NpgsqlConnection connection, string owner,
        long after, int limit, CancellationToken cancellationToken)
    {
        var changes = new List<(string Table, string Id, long Version, bool Deleted)>();
        await using (var select = new NpgsqlCommand(
            """
            SELECT "TableName", "RowId", "Version", "Deleted" FROM "SyncChange"
            WHERE "OwnerId" = @owner AND "Version" > @after
            ORDER BY "Version" LIMIT @limit
            """, connection))
        {
            select.Parameters.AddWithValue("owner", owner);
            select.Parameters.AddWithValue("after", after);
            select.Parameters.AddWithValue("limit", limit);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                changes.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetBoolean(3)));
        }

        var current = new Dictionary<(string, string), JsonElement>();
        foreach (var group in changes.Where(change => !change.Deleted).GroupBy(change => change.Table))
        {
            if (DeviceSyncTables.Find(group.Key) is not { } table)
                continue;
            await using var select = new NpgsqlCommand(
                $"""
                SELECT t."Id", to_jsonb(t)::text FROM "{table.Name}" t
                WHERE t."Id" = ANY(@ids) AND {table.OwnerCondition}
                """, connection);
            select.Parameters.AddWithValue("ids", group.Select(change => change.Id).ToArray());
            select.Parameters.AddWithValue("owner", owner);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                current[(table.Name, reader.GetString(0))] = Parse(reader.GetString(1));
        }

        var rows = changes
            .Where(change => DeviceSyncTables.Find(change.Table) is not null)
            .Select(change => new SyncPulledRow(change.Table, change.Id,
                // Deleted since, or no longer this owner's: the device removes its copy.
                !change.Deleted && current.TryGetValue((change.Table, change.Id), out var row) ? row : null))
            .ToList();
        var position = changes.Count > 0 ? changes[^1].Version : after;
        return new SyncPullResponse(rows, position, null, More: changes.Count == limit);
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string WriteCursor(long position, int tableIndex, string lastId) =>
        string.Join(':', CursorPrefix, position.ToString(CultureInfo.InvariantCulture),
            tableIndex.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(lastId)));

    private static (long Position, int TableIndex, string LastId) ReadCursor(string cursor)
    {
        var parts = cursor.Split(':');
        if (parts.Length != 4 || parts[0] != CursorPrefix
            || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out var position)
            || !int.TryParse(parts[2], CultureInfo.InvariantCulture, out var tableIndex)
            || tableIndex < 0 || tableIndex > DeviceSyncTables.All.Count)
            throw new BadHttpRequestException("The pull cursor is not one this server gave.");
        return (position, tableIndex, System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[3])));
    }

    // Push

    internal static async Task<SyncPushResponse> PushAsync(ApplicationDbContext db, string owner,
        SyncPushRequest request, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (string.IsNullOrWhiteSpace(request.DeviceId))
            throw new BadHttpRequestException("A push names the device it comes from.");
        var results = new List<SyncPushResult>(request.Changes.Count);
        foreach (var change in request.Changes)
        {
            if (string.IsNullOrWhiteSpace(change.ChangeId) || change.ChangeId.Length > 100)
            {
                results.Add(new SyncPushResult(change.ChangeId ?? string.Empty, SyncPushStatus.Refused,
                    "A change needs an ID of at most 100 characters."));
                continue;
            }
            results.Add(await ApplyOneAsync(db, owner, request.DeviceId, change, logger, cancellationToken));
            db.ChangeTracker.Clear();
        }
        return new SyncPushResponse(results);
    }

    private static async Task<SyncPushResult> ApplyOneAsync(ApplicationDbContext db, string owner, string deviceId,
        SyncPushedChange change, ILogger logger, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            var npgsqlTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();

            await using (var record = new NpgsqlCommand(
                """
                INSERT INTO "SyncAppliedChange" ("ChangeId", "OwnerId", "DeviceId", "Kind")
                VALUES (@change, @owner, @device, @kind) ON CONFLICT ("ChangeId") DO NOTHING
                """, connection, npgsqlTransaction))
            {
                record.Parameters.AddWithValue("change", change.ChangeId);
                record.Parameters.AddWithValue("owner", owner);
                record.Parameters.AddWithValue("device", deviceId);
                record.Parameters.AddWithValue("kind", change.Kind);
                if (await record.ExecuteNonQueryAsync(cancellationToken) == 0)
                    return new SyncPushResult(change.ChangeId, SyncPushStatus.Duplicate);
            }

            string? refusal;
            try
            {
                refusal = change.Kind switch
                {
                    SyncChangeKinds.RowUpsert => await UpsertRowAsync(connection, npgsqlTransaction, owner,
                        change.Data.Deserialize<SyncRowUpsert>(Json) ?? throw Malformed(), cancellationToken),
                    SyncChangeKinds.VocabularyAttempt => await ApplyAttemptAsync(db, owner,
                        change.Data.Deserialize<SyncVocabularyAttempt>(Json) ?? throw Malformed(), cancellationToken),
                    _ => $"This server does not know changes of kind '{change.Kind}'.",
                };
            }
            catch (JsonException ex)
            {
                refusal = $"The change's data could not be read: {ex.Message}";
            }
            catch (PostgresException ex) when (ex.SqlState.StartsWith("22", StringComparison.Ordinal)
                || ex.SqlState.StartsWith("23", StringComparison.Ordinal))
            {
                // Data or integrity errors (a value of the wrong kind, a second plan for the same
                // day): this change can never apply. Server errors of any other kind are not
                // caught, so the device keeps the change and tries again.
                refusal = $"The server's data refuses it ({ex.SqlState}): {ex.MessageText}";
            }

            if (refusal is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning("Device sync: refused a {Kind} change: {Reason}", change.Kind, refusal);
                return new SyncPushResult(change.ChangeId, SyncPushStatus.Refused, refusal);
            }
            await transaction.CommitAsync(cancellationToken);
            return new SyncPushResult(change.ChangeId, SyncPushStatus.Applied);
        });
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static JsonException Malformed() => new("The change has no data.");

    /// <summary>
    /// An answer: kept once as history under its ID, and scored into the word's progress the way
    /// the native quiz commit scores it. Returns a refusal, or null when applied.
    /// </summary>
    private static async Task<string?> ApplyAttemptAsync(ApplicationDbContext db, string owner,
        SyncVocabularyAttempt answer, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(answer.ContextId) || string.IsNullOrWhiteSpace(answer.VocabularyWordId))
            return "An answer needs its history ID and its word.";
        if (await db.VocabularyLearningContexts.AnyAsync(row => row.Id == answer.ContextId, cancellationToken))
            return null;
        var wordOwner = await db.VocabularyWords.Where(word => word.Id == answer.VocabularyWordId)
            .Select(word => word.UserProfileId).SingleOrDefaultAsync(cancellationToken);
        if (!string.Equals(wordOwner, owner, StringComparison.Ordinal))
            return "The word is not this learner's.";

        var attempt = new VocabularyAttempt
        {
            VocabularyWordId = answer.VocabularyWordId,
            UserId = owner,
            Activity = answer.Activity,
            InputMode = answer.InputMode,
            WasCorrect = answer.WasCorrect,
            DifficultyWeight = answer.DifficultyWeight,
            ContextType = answer.ContextType,
            LearningResourceId = answer.LearningResourceId,
            UserInput = answer.UserInput,
            ExpectedAnswer = answer.ExpectedAnswer,
            ResponseTimeMs = answer.ResponseTimeMs,
            UserConfidence = answer.UserConfidence,
            PenaltyOverride = answer.PenaltyOverride,
        };
        var learnedAt = DateTime.SpecifyKind(answer.LearnedAt.ToUniversalTime(), DateTimeKind.Utc);
        var now = DateTime.UtcNow;
        var progress = await db.VocabularyProgresses.SingleOrDefaultAsync(row => row.UserId == owner
            && row.VocabularyWordId == answer.VocabularyWordId, cancellationToken);
        if (progress is null)
        {
            progress = VocabularyProgressService.CreateNewProgress(owner, answer.VocabularyWordId, learnedAt);
            db.VocabularyProgresses.Add(progress);
        }
        VocabularyProgressService.ApplyAttemptScoring(progress, attempt, learnedAt,
            await db.GetLearningModeAsync(owner, cancellationToken));
        progress.UpdatedAt = now;
        var context = VocabularyProgressService.CreateLearningContext(progress.Id, attempt, learnedAt);
        context.Id = answer.ContextId;
        context.CreatedAt = now;
        context.UpdatedAt = now;
        db.VocabularyLearningContexts.Add(context);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// An editable row: made when absent, otherwise only the named fields set. Returns a refusal,
    /// or null when applied.
    /// </summary>
    private static async Task<string?> UpsertRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncRowUpsert upsert, CancellationToken cancellationToken)
    {
        if (DeviceSyncTables.Find(upsert.Table) is not { DeviceWritable: true, OwnerColumn: { } ownerColumn } table)
            return $"Devices do not write {upsert.Table} rows this way.";
        if (string.IsNullOrWhiteSpace(upsert.Id) || upsert.Fields.ValueKind != JsonValueKind.Object)
            return "A row change needs the row's ID and its fields.";

        await using (var stored = new NpgsqlCommand(
            $"SELECT t.\"{ownerColumn}\" FROM \"{table.Name}\" t WHERE t.\"Id\" = @id FOR UPDATE",
            connection, transaction))
        {
            stored.Parameters.AddWithValue("id", upsert.Id);
            if (await stored.ExecuteScalarAsync(cancellationToken) is string storedOwner
                && !string.Equals(storedOwner, owner, StringComparison.Ordinal))
                return "The row is another learner's.";
        }

        var types = await ColumnTypesAsync(connection, transaction, table.Name, cancellationToken);
        var names = new List<string> { "Id", ownerColumn };
        var values = new List<NpgsqlParameter>
        {
            new("p0", upsert.Id),
            new("p1", owner),
        };
        foreach (var field in upsert.Fields.EnumerateObject())
        {
            if (field.Name == "Id")
                continue;
            if (field.Name == ownerColumn)
            {
                if (field.Value.ValueKind != JsonValueKind.String || field.Value.GetString() != owner)
                    return "A row cannot be given to another learner.";
                continue;
            }
            if (!types.TryGetValue(field.Name, out var type))
                return $"{table.Name} has no column {field.Name}.";
            names.Add(field.Name);
            values.Add(Parameter($"p{values.Count}", type, field.Value));
        }

        var columns = string.Join(", ", names.Select(name => $"\"{name}\""));
        var parameters = string.Join(", ", values.Select(value => "@" + value.ParameterName));
        var updates = names.Skip(2).Select(name => $"\"{name}\" = excluded.\"{name}\"").ToList();
        var sql = $"INSERT INTO \"{table.Name}\" ({columns}) VALUES ({parameters}) ON CONFLICT (\"Id\") "
            + (updates.Count == 0 ? "DO NOTHING" : "DO UPDATE SET " + string.Join(", ", updates));
        await using var write = new NpgsqlCommand(sql, connection, transaction);
        write.Parameters.AddRange(values.ToArray());
        await write.ExecuteNonQueryAsync(cancellationToken);
        return null;
    }

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Columns = new();

    private static async Task<IReadOnlyDictionary<string, string>> ColumnTypesAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string table, CancellationToken cancellationToken)
    {
        if (Columns.TryGetValue(table, out var known))
            return known;
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var select = new NpgsqlCommand(
            """
            SELECT column_name, data_type FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name = @table
            """, connection, transaction);
        select.Parameters.AddWithValue("table", table);
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            types[reader.GetString(0)] = reader.GetString(1);
        return Columns[table] = types;
    }

    /// <summary>A JSON value as a parameter of the column's PostgreSQL type.</summary>
    private static NpgsqlParameter Parameter(string name, string type, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
            return new NpgsqlParameter(name, DBNull.Value);
        return type switch
        {
            "text" or "character varying" => new NpgsqlParameter(name, value.ValueKind == JsonValueKind.String
                ? value.GetString() : value.GetRawText()),
            "integer" or "smallint" => new NpgsqlParameter(name, value.GetInt32()),
            "bigint" => new NpgsqlParameter(name, value.GetInt64()),
            "boolean" => new NpgsqlParameter(name, value.ValueKind == JsonValueKind.Number
                ? value.GetInt64() != 0 : value.GetBoolean()),
            "real" => new NpgsqlParameter(name, value.GetSingle()),
            "double precision" => new NpgsqlParameter(name, value.GetDouble()),
            "numeric" => new NpgsqlParameter(name, value.GetDecimal()),
            "timestamp with time zone" => new NpgsqlParameter(name, NpgsqlDbType.TimestampTz)
            {
                Value = DateTime.Parse(value.GetString()!, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
            },
            "timestamp without time zone" => new NpgsqlParameter(name, NpgsqlDbType.Timestamp)
            {
                Value = DateTime.SpecifyKind(DateTime.Parse(value.GetString()!, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal), DateTimeKind.Unspecified),
            },
            "date" => new NpgsqlParameter(name, DateOnly.Parse(value.GetString()![..10], CultureInfo.InvariantCulture)),
            "jsonb" => new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = value.ValueKind == JsonValueKind.String
                ? value.GetString()! : value.GetRawText() },
            "uuid" => new NpgsqlParameter(name, Guid.Parse(value.GetString()!)),
            _ => throw new JsonException($"Columns of type {type} cannot be written by a device."),
        };
    }
}
