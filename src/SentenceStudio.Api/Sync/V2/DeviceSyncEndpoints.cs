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
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Sync.V2;

/// <summary>
/// The device sync protocol's two calls (docs/sync-contract.md): POST /api/sync/v2/pull and
/// POST /api/sync/v2/push. The owner is the bearer's profile; every read filters by it in SQL and
/// every write is checked against it. No owner, no data and no write.
/// </summary>
public static partial class DeviceSyncEndpoints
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
                ApplicationDbContext db, ILoggerFactory loggers, LearningResourceRepository resources,
                DeviceSyncRepairs repairs, [Microsoft.AspNetCore.Mvc.FromServices] Media.IScenePhotoStore? photos,
                CancellationToken cancellationToken) =>
                // A device can still hold a valid token when its account was deleted: what it sends would bring rows back.
                Owner(user) is { } owner && await db.UserProfiles.AnyAsync(profile => profile.Id == owner, cancellationToken)
                    ? Results.Ok(await PushAsync(db, owner, request,
                        loggers.CreateLogger("DeviceSync"), cancellationToken, resources, repairs, photos))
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
                ? await CopyPageAsync(connection, owner, request.Cursor, limit, request.Tables, cancellationToken)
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
    /// already holds may come again; applying a row twice changes nothing. With
    /// <paramref name="only"/>, the copy skips every other table.
    /// </summary>
    private static async Task<SyncPullResponse> CopyPageAsync(NpgsqlConnection connection, string owner,
        string? cursor, int limit, IReadOnlyList<string>? only, CancellationToken cancellationToken)
    {
        var wanted = only is { Count: > 0 } ? only.ToHashSet(StringComparer.Ordinal) : null;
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
            if (wanted is not null && !wanted.Contains(table.Name))
            {
                (tableIndex, lastId) = (tableIndex + 1, string.Empty);
                continue;
            }
            var json = await RowJsonAsync(connection, table.Name, cancellationToken);
            await using var select = new NpgsqlCommand(
                $"""
                SELECT t."Id", {json}::text FROM "{table.Name}" t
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
            var json = await RowJsonAsync(connection, table.Name, cancellationToken);
            await using var select = new NpgsqlCommand(
                $"""
                SELECT t."Id", {json}::text FROM "{table.Name}" t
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
        try
        {
            return (position, tableIndex, System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[3])));
        }
        catch (FormatException)
        {
            throw new BadHttpRequestException("The pull cursor is not one this server gave.");
        }
    }

    // Push

    /// <summary>
    /// Why a change was refused. <see cref="KeepWrites"/>: what the change wrote before it was
    /// refused stays (a losing run kept as its own record), but the change is not recorded as
    /// applied, so a resend is refused again and brings the server's row back again.
    /// <see cref="KeepDeviceRow"/>: the change points at a row the server does not hold for this
    /// learner and the learner did not delete (it has not arrived yet), so when the server holds no
    /// copy of the changed row either, the answer carries none and the device keeps its own.
    /// </summary>
    private sealed record Refusal(string Reason, bool KeepWrites = false, bool KeepDeviceRow = false);

    /// <param name="resources">Runs <c>vocabulary.merge</c> (the web's merge); without it a merge is refused.</param>
    /// <param name="repairs">
    /// The server's repairs after the push's changes are applied (<see cref="DeviceSyncRepairs"/>);
    /// without it none run.
    /// </param>
    /// <param name="photos">
    /// Where scene photos are kept: a removed scene image's photo goes once the push's changes are
    /// committed. Without it the rows go and their photos stay.
    /// </param>
    internal static async Task<SyncPushResponse> PushAsync(ApplicationDbContext db, string owner,
        SyncPushRequest request, ILogger logger, CancellationToken cancellationToken,
        LearningResourceRepository? resources = null, DeviceSyncRepairs? repairs = null,
        Media.IScenePhotoStore? photos = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        // Every client names its install with a GUID; anything else is text a client chose, which
        // the admin and diagnostics reads would otherwise hand on (AdminDiagnosticsPatterns).
        if (!Admin.AdminDiagnosticsPatterns.IsGuid(request.DeviceId))
            throw new BadHttpRequestException("A push names the device it comes from by its install's GUID.");
        var results = new List<SyncPushResult>(request.Changes.Count);
        var touched = new DeviceSyncRepairs.Touched();
        var removedScenes = new List<string>();
        foreach (var change in request.Changes)
        {
            if (string.IsNullOrWhiteSpace(change.ChangeId) || change.ChangeId.Length > 100)
            {
                results.Add(new SyncPushResult(change.ChangeId ?? string.Empty, SyncPushStatus.Refused,
                    "A change needs an ID of at most 100 characters."));
                continue;
            }
            var (result, keepDeviceRow, wrote) = await ApplyOneAsync(db, owner, request.DeviceId, change, logger, resources,
                cancellationToken);
            db.ChangeTracker.Clear();
            if (result.Status == SyncPushStatus.Refused)
            {
                if (TryReadTarget(change) is { } target)
                {
                    var current = await CurrentRowAsync(db, owner, target, cancellationToken);
                    // A null row would remove the device's copy: not for a row whose parent is
                    // still on its way (a conversation queued after its message).
                    if (!keepDeviceRow || current.Row is not null)
                        result = result with { Current = current };
                }
                else if (TryReadRowsTargets(change, owner) is { Count: > 0 } targets)
                    result = result with { Rows = await CurrentRowsAsync(db, owner, targets, cancellationToken) };
            }
            if (wrote)
            {
                // What a change refused in part did write, and a duplicate too: the push that applied it may have failed before the steps below.
                touched.Add(change);
            }
            // A resent removal tries the photo again, in case it stayed the first time.
            if (result.Status != SyncPushStatus.Refused && change.Kind == SyncChangeKinds.SceneImageDelete)
                removedScenes.Add(Read<SyncSceneImageDelete>(change).Id);
            results.Add(result);
        }
        foreach (var id in removedScenes)
            await Media.ScenePhotoEndpoints.RemovePhotoAsync(photos, owner, id, logger, cancellationToken);
        try
        {
            await PutWordsInMyWordsAsync(db, owner, request.Changes, cancellationToken);
        }
        finally
        {
            // Also when it failed: that fails the push, and the device sends it again.
            if (repairs is not null)
                await repairs.RunAsync(db, owner, touched, cancellationToken);
        }
        return new SyncPushResponse(results);
    }

    /// <summary>The row a change is about: by ID, else by the table's key in <see cref="KeyFields"/>.</summary>
    private sealed record Target(DeviceSyncTables.Table Table, string Id, JsonElement? KeyFields);

    private static Target? TryReadTarget(SyncPushedChange change)
    {
        try
        {
            switch (change.Kind)
            {
                case SyncChangeKinds.RowUpsert:
                    return change.Data.Deserialize<SyncRowUpsert>(Json) is { Id: { Length: > 0 } id } upsert
                        && DeviceSyncTables.Find(upsert.Table) is { } table
                        ? new Target(table, id, upsert.Fields.ValueKind == JsonValueKind.Object ? upsert.Fields : null)
                        : null;
                case SyncChangeKinds.RowDelete:
                    return change.Data.Deserialize<SyncRowDelete>(Json) is { Id: { Length: > 0 } deletedId } delete
                        && DeviceSyncTables.Find(delete.Table) is { } deletedTable
                        ? new Target(deletedTable, deletedId, null)
                        : null;
                case SyncChangeKinds.PlanProgress:
                    return change.Data.Deserialize<SyncPlanProgress>(Json) is { Id: { Length: > 0 } rowId } progress
                        && DeviceSyncTables.Find("DailyPlanCompletion") is { } completions
                        ? new Target(completions, rowId, JsonSerializer.SerializeToElement(new Dictionary<string, object>
                        {
                            ["Date"] = progress.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            ["PlanItemId"] = progress.PlanItemId,
                        }))
                        : null;
                default:
                    return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The owner's row as a pull would send it: the row with the change's ID, else the row that
    /// holds the same key (another device's plan for that day), else a null row under the
    /// change's ID.
    /// </summary>
    private static async Task<SyncPulledRow> CurrentRowAsync(ApplicationDbContext db, string owner,
        Target target, CancellationToken cancellationToken)
    {
        var table = target.Table;
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);
        var json = await RowJsonAsync(connection, table.Name, cancellationToken);
        await using (var select = new NpgsqlCommand(
            $"""
            SELECT {json}::text FROM "{table.Name}" t
            WHERE t."Id" = @id AND {table.OwnerCondition}
            """, connection))
        {
            select.Parameters.AddWithValue("id", target.Id);
            select.Parameters.AddWithValue("owner", owner);
            if (await select.ExecuteScalarAsync(cancellationToken) is string row)
                return new SyncPulledRow(table.Name, target.Id, Parse(row));
        }

        if (table.Write?.Key is { } key && target.KeyFields is { ValueKind: JsonValueKind.Object } fields)
        {
            var types = await ColumnTypesAsync(connection, null, table.Name, cancellationToken);
            await using var byKey = new NpgsqlCommand { Connection = connection };
            var conditions = new List<string> { table.OwnerCondition };
            byKey.Parameters.AddWithValue("owner", owner);
            foreach (var column in key)
            {
                if (column == table.OwnerColumn)
                    continue;
                if (!fields.TryGetProperty(column, out var value) || !types.TryGetValue(column, out var type))
                    return new SyncPulledRow(table.Name, target.Id, null);
                var parameter = Parameter($"k{byKey.Parameters.Count}", type, value);
                byKey.Parameters.Add(parameter);
                conditions.Add($"t.\"{column}\" IS NOT DISTINCT FROM @{parameter.ParameterName}");
            }
            if (table.Write.KeyCondition is { } condition)
                conditions.Add(condition);
            byKey.CommandText = $"""
                SELECT t."Id", {json}::text FROM "{table.Name}" t
                WHERE {string.Join(" AND ", conditions)}
                ORDER BY t."Id" LIMIT 1
                """;
            await using var reader = await byKey.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
                return new SyncPulledRow(table.Name, reader.GetString(0), Parse(reader.GetString(1)));
        }
        return new SyncPulledRow(table.Name, target.Id, null);
    }

    private static async Task<(SyncPushResult Result, bool KeepDeviceRow, bool Wrote)> ApplyOneAsync(ApplicationDbContext db, string owner, string deviceId,
        SyncPushedChange change, ILogger logger, LearningResourceRepository? resources,
        CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        // A merge reads which rows other learners use before it moves or removes any: it runs
        // serializable, as the web's merge does, so a row added meanwhile fails it instead. Keep
        // Apart and Undo run serializable as the web's do.
        var isolation = change.Kind is SyncChangeKinds.VocabularyMerge or SyncChangeKinds.VocabularyKeepApart
            or SyncChangeKinds.VocabularyUndoDecision
            ? System.Data.IsolationLevel.Serializable
            : System.Data.IsolationLevel.ReadCommitted;
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(isolation, cancellationToken);
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            var npgsqlTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();

            // The change-time triggers (AddSyncChangeTimeTriggers) record the server's time for the
            // web's edits; a device's change records its own time where it is compared.
            await using (var deviceSync = new NpgsqlCommand(
                "SELECT set_config('sentencestudio.device_sync', 'on', true)", connection, npgsqlTransaction))
                await deviceSync.ExecuteNonQueryAsync(cancellationToken);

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
                    return (new SyncPushResult(change.ChangeId, SyncPushStatus.Duplicate), false, true);
            }

            var at = Utc(change.At);
            Refusal? refusal;
            try
            {
                refusal = change.Kind switch
                {
                    SyncChangeKinds.RowUpsert => Read<SyncRowUpsert>(change) is { Table: "LearningResource" } resource
                            && MyWords.Is(resource.Id)
                        ? await UpsertMyWordsAsync(db, connection, npgsqlTransaction, owner, resource, at, cancellationToken)
                        : await UpsertRowAsync(connection, npgsqlTransaction, owner, Read<SyncRowUpsert>(change), at,
                            cancellationToken),
                    SyncChangeKinds.RowDelete => Read<SyncRowDelete>(change) is { Table: "LearningResource" } resource
                        ? await DeleteResourceAsync(db, connection, npgsqlTransaction, owner, resource.Id, at,
                            cancellationToken)
                        : await DeleteRowAsync(connection, npgsqlTransaction, owner, Read<SyncRowDelete>(change), at,
                            cancellationToken),
                    SyncChangeKinds.PlanProgress => await ApplyPlanProgressAsync(connection, npgsqlTransaction, owner,
                        change.Data.Deserialize<SyncPlanProgress>(Json) ?? throw Malformed(), at, cancellationToken),
                    SyncChangeKinds.VocabularyAttempt => await ApplyAttemptAsync(db, owner,
                        change.Data.Deserialize<SyncVocabularyAttempt>(Json) ?? throw Malformed(), cancellationToken)
                            is { } reason ? new Refusal(reason) : null,
                    SyncChangeKinds.VocabularyCreate => await CreateWordAsync(connection, npgsqlTransaction, owner,
                        Read<SyncVocabularyCreate>(change), null, at, cancellationToken),
                    SyncChangeKinds.VocabularyUpdate => await UpdateWordAsync(connection, npgsqlTransaction, owner,
                        Read<SyncFieldsUpdate>(change), at, cancellationToken),
                    SyncChangeKinds.VocabularyDelete => await DeleteWordAsync(db, owner,
                        Read<SyncVocabularyDelete>(change), at, cancellationToken),
                    SyncChangeKinds.VocabularyMerge => await MergeWordsAsync(db, resources, owner,
                        Read<SyncVocabularyMerge>(change), cancellationToken),
                    SyncChangeKinds.VocabularyKeepApart => await KeepApartAsync(db, resources, owner,
                        Read<SyncVocabularyKeepApart>(change), cancellationToken),
                    SyncChangeKinds.VocabularyUndoDecision => await UndoDecisionAsync(db, resources, owner,
                        Read<SyncVocabularyUndoDecision>(change), cancellationToken),
                    SyncChangeKinds.VocabularyMark => await MarkWordsAsync(db, owner,
                        Read<SyncVocabularyMark>(change), at, logger, cancellationToken),
                    SyncChangeKinds.ResourceCreate => await CreateResourceAsync(db, owner,
                        Read<SyncResourceCreate>(change), at, cancellationToken),
                    SyncChangeKinds.ResourceDelete => await DeleteResourceAsync(db, connection, npgsqlTransaction,
                        owner, Read<SyncResourceDelete>(change).Id, at, cancellationToken),
                    SyncChangeKinds.ResourceLink => await LinkAsync(connection, npgsqlTransaction, owner,
                        Read<SyncResourceLinks>(change), at, cancellationToken),
                    SyncChangeKinds.ResourceUnlink => await UnlinkAsync(connection, npgsqlTransaction, owner,
                        Read<SyncResourceLinks>(change), at, cancellationToken),
                    SyncChangeKinds.PhraseSetParts => await SetPhrasePartsAsync(connection, npgsqlTransaction, owner,
                        Read<SyncPhraseParts>(change), at, cancellationToken),
                    SyncChangeKinds.HistoryAdd => await AddHistoryAsync(db, owner, Read<SyncHistoryAdd>(change), at,
                        cancellationToken),
                    SyncChangeKinds.HistoryCorrect => await CorrectHistoryAsync(db, owner, Read<SyncHistoryCorrect>(change),
                        cancellationToken),
                    SyncChangeKinds.ProfileUpdate => await UpdateProfileAsync(connection, npgsqlTransaction, owner,
                        Read<SyncFieldsUpdate>(change), at, cancellationToken),
                    SyncChangeKinds.SceneImageDelete => await DeleteSceneImageAsync(connection, npgsqlTransaction, owner,
                        Read<SyncSceneImageDelete>(change), cancellationToken),
                    _ => new Refusal($"This server does not know changes of kind '{change.Kind}'."),
                };
            }
            catch (JsonException ex)
            {
                refusal = new Refusal($"The change's data could not be read: {ex.Message}");
            }
            catch (Exception ex) when (DataRefusal(ex) is { } data)
            {
                // Data or integrity errors (a value of the wrong kind, a second plan for the same
                // day): this change can never apply. Server errors of any other kind are not
                // caught, so the device keeps the change and tries again.
                refusal = new Refusal($"The server's data refuses it ({data.SqlState}): {data.MessageText}");
            }

            if (refusal is { KeepWrites: true })
            {
                await using var forget = new NpgsqlCommand(
                    "DELETE FROM \"SyncAppliedChange\" WHERE \"ChangeId\" = @change", connection, npgsqlTransaction);
                forget.Parameters.AddWithValue("change", change.ChangeId);
                await forget.ExecuteNonQueryAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            else if (refusal is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            if (refusal is not null)
            {
                logger.LogWarning("Device sync: refused a {Kind} change: {Reason}", change.Kind, refusal.Reason);
                return (new SyncPushResult(change.ChangeId, SyncPushStatus.Refused, refusal.Reason),
                    refusal.KeepDeviceRow, refusal.KeepWrites);
            }
            await transaction.CommitAsync(cancellationToken);
            return (new SyncPushResult(change.ChangeId, SyncPushStatus.Applied), false, true);
        });
    }

    /// <summary>
    /// A scene image the learner removed: the row goes (other devices pull it as removed); its
    /// photo goes after the push commits. A row already gone is done; another learner's is refused.
    /// </summary>
    private static async Task<Refusal?> DeleteSceneImageAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, SyncSceneImageDelete delete, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(delete.Id))
            return new Refusal("A scene image removal names the image.");
        await using var remove = new NpgsqlCommand(
            "DELETE FROM \"SceneImage\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", connection, transaction);
        remove.Parameters.AddWithValue("id", delete.Id);
        remove.Parameters.AddWithValue("owner", owner);
        if (await remove.ExecuteNonQueryAsync(cancellationToken) > 0)
            return null;
        await using var other = new NpgsqlCommand(
            "SELECT 1 FROM \"SceneImage\" WHERE \"Id\" = @id", connection, transaction);
        other.Parameters.AddWithValue("id", delete.Id);
        return await other.ExecuteScalarAsync(cancellationToken) is null
            ? null
            : new Refusal("The scene image is not this learner's.");
    }

    private static PostgresException? DataRefusal(Exception ex) =>
        (ex as PostgresException ?? ex.InnerException as PostgresException) is { } postgres
        && (postgres.SqlState.StartsWith("22", StringComparison.Ordinal)
            || postgres.SqlState.StartsWith("23", StringComparison.Ordinal))
            ? postgres : null;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly JsonElement NullValue = JsonDocument.Parse("null").RootElement.Clone();

    private static JsonException Malformed() => new("The change has no data.");

    private static T Read<T>(SyncPushedChange change) where T : class =>
        change.Data.Deserialize<T>(Json) ?? throw Malformed();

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
        // An answer to a word the learner hid since still counts as history (hidden, not erased).
        var wordOwner = await db.VocabularyWords.IgnoreQueryFilters([HiddenRows.Filter])
            .Where(word => word.Id == answer.VocabularyWordId)
            .Select(word => word.UserProfileId).SingleOrDefaultAsync(cancellationToken);
        // An answer made offline on a word merged away since counts for the word it went into.
        if (wordOwner is null
            && await KeeperOfMergedWordAsync((NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction(), owner, answer.VocabularyWordId,
                cancellationToken) is { } keeper)
        {
            answer = answer with { VocabularyWordId = keeper };
            wordOwner = await db.VocabularyWords.IgnoreQueryFilters([HiddenRows.Filter]).Where(word => word.Id == keeper)
                .Select(word => word.UserProfileId).SingleOrDefaultAsync(cancellationToken);
        }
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
        var progress = await db.VocabularyProgresses.IgnoreQueryFilters([HiddenRows.Filter]).SingleOrDefaultAsync(row => row.UserId == owner
            && row.VocabularyWordId == answer.VocabularyWordId, cancellationToken);
        if (progress is null)
        {
            progress = VocabularyProgressRules.CreateNewProgress(owner, answer.VocabularyWordId, learnedAt);
            db.VocabularyProgresses.Add(progress);
        }
        if (VocabularyKnownMarks.ScoreSetFromScratchAt(progress) is { } setAt && Utc(setAt) > learnedAt)
        {
            // Answered before a Practice again or Start over made elsewhere (or before the practice
            // that grew the word back from one): it counts, but the score, streak and schedule stay
            // as the reset and the answers after it set them.
            var kept = (progress.MasteryScore, progress.CurrentStreak, progress.ProductionInStreak,
                progress.ReviewInterval, progress.EaseFactor, progress.NextReviewDate, progress.MasteredAt,
                progress.LastPracticedAt);
            VocabularyProgressRules.ReplayAttemptScoring(progress, attempt, learnedAt);
            (progress.MasteryScore, progress.CurrentStreak, progress.ProductionInStreak, progress.ReviewInterval,
                progress.EaseFactor, progress.NextReviewDate, progress.MasteredAt) =
                (kept.MasteryScore, kept.CurrentStreak, kept.ProductionInStreak, kept.ReviewInterval,
                    kept.EaseFactor, kept.NextReviewDate, kept.MasteredAt);
            if (Utc(kept.LastPracticedAt) > learnedAt)
                progress.LastPracticedAt = kept.LastPracticedAt;
        }
        else
        {
            VocabularyProgressRules.ApplyAttemptScoring(progress, attempt, learnedAt,
                await db.GetLearningModeAsync(owner, cancellationToken));
        }
        progress.UpdatedAt = now;
        var context = VocabularyProgressRules.CreateLearningContext(progress.Id, attempt, learnedAt);
        context.Id = answer.ContextId;
        context.CreatedAt = now;
        context.UpdatedAt = now;
        db.VocabularyLearningContexts.Add(context);
        await db.SaveMadeAtAsync(learnedAt, cancellationToken);
        return null;
    }

    /// <summary>
    /// An editable row, settled by its table's <see cref="DeviceSyncTables.WriteRule"/>: made when
    /// absent (unless deleted later than this edit), otherwise the named fields set when this edit
    /// is not older than the stored row. Returns a refusal, or null when applied.
    /// </summary>
    private static async Task<Refusal?> UpsertRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncRowUpsert upsert, DateTime at, CancellationToken cancellationToken)
    {
        if (DeviceSyncTables.Find(upsert.Table) is not { DeviceWritable: true } table)
            return new Refusal($"Devices do not write {upsert.Table} rows this way.");
        var (rule, ownerColumn) = (table.Write!, table.OwnerColumn!);
        if (string.IsNullOrWhiteSpace(upsert.Id) || upsert.Fields.ValueKind != JsonValueKind.Object)
            return new Refusal("A row change needs the row's ID and its fields.");
        if (table.Name == "LearningResource")
            upsert = upsert with { Fields = WithKnownSource(upsert.Fields) };
        // Made offline on a word that was merged away since: it counts for the word kept, as a late answer does.
        if (rule.FollowsMerges)
            upsert = upsert with
            {
                Fields = await FollowWordMergesAsync(connection, transaction, owner, rule.References, upsert.Fields, cancellationToken),
            };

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
                    return new Refusal("A row cannot be given to another learner.");
                continue;
            }
            if (!types.TryGetValue(field.Name, out var type))
                return new Refusal($"{table.Name} has no column {field.Name}.");
            if (rule.Fixed?.Contains(field.Name) == true)
                return new Refusal($"{table.Name}.{field.Name} is kept by the server; a device does not set it.");
            names.Add(field.Name);
            values.Add(Parameter($"p{values.Count}", type, field.Value));
        }
        if (await ReferenceRefusalAsync(connection, transaction, owner, rule.References, upsert.Fields,
                cancellationToken) is { } badReference)
            return badReference;

        // When the device made this edit: the rule's column as sent, else the change's own time.
        var changedAt = upsert.Fields.TryGetProperty(rule.ChangedAt, out var sent) && sent.ValueKind != JsonValueKind.Null
            ? ReadUtc(sent)
            : at;
        var changedType = types[rule.ChangedAt];
        var created = rule.FirstCreationWins && upsert.Fields.TryGetProperty("CreatedAt", out var sentCreated)
            && sentCreated.ValueKind != JsonValueKind.Null
            ? Parameter("created", types["CreatedAt"], sentCreated) : null;

        // The stored row, locked to the end of this change: whose it is, whether this edit is not
        // older, and whether it is the same creation (PostgreSQL compares both times at its own
        // microsecond precision, as it stored them).
        bool exists, newer = true, sameCreation = true, readOnly = false, hidden = false, madeAgain = false;
        await using (var stored = new NpgsqlCommand(
            $"""
            SELECT t."{ownerColumn}", (@changed >= t."{rule.ChangedAt}") IS NOT FALSE,
                   {(created is null ? "TRUE" : "t.\"CreatedAt\" IS NOT DISTINCT FROM @created")},
                   ({rule.ReadOnlyWhen ?? "FALSE"}) IS TRUE,
                   EXISTS (SELECT 1 FROM "SyncHiddenRow" h WHERE h."TableName" = @table AND h."RowId" = t."Id"),
                   EXISTS (SELECT 1 FROM "SyncHiddenRow" h WHERE h."TableName" = @table AND h."RowId" = t."Id"
                           AND h."HiddenAt" < @madeAt)
            FROM "{table.Name}" t WHERE t."Id" = @id FOR UPDATE
            """, connection, transaction))
        {
            stored.Parameters.AddWithValue("id", upsert.Id);
            stored.Parameters.AddWithValue("table", table.Name);
            stored.Parameters.Add(TimeParameter("changed", changedType, changedAt));
            // A hidden row sent with a creation time after it was hidden was made again.
            stored.Parameters.Add(upsert.Fields.TryGetProperty("CreatedAt", out var madeAt)
                && madeAt.ValueKind != JsonValueKind.Null && types.ContainsKey("CreatedAt")
                ? TimeParameter("madeAt", "timestamp with time zone", ReadUtc(madeAt))
                : new NpgsqlParameter("madeAt", NpgsqlTypes.NpgsqlDbType.TimestampTz) { Value = DBNull.Value });
            if (created is not null)
                stored.Parameters.Add(created);
            await using var reader = await stored.ExecuteReaderAsync(cancellationToken);
            exists = await reader.ReadAsync(cancellationToken);
            if (exists)
            {
                // A row nobody owns (a legacy resource or skill) is no device's to change.
                if (reader.IsDBNull(0) || !string.Equals(reader.GetString(0), owner, StringComparison.Ordinal))
                    return new Refusal("The row is another learner's.");
                newer = reader.GetBoolean(1);
                sameCreation = reader.GetBoolean(2);
                readOnly = reader.GetBoolean(3);
                hidden = reader.GetBoolean(4);
                madeAgain = reader.GetBoolean(5);
            }
        }

        if (exists && table.Name == "ActivitySession"
            && await DailyReviewSentIsFurtherAsync(connection, transaction, owner, upsert, cancellationToken) is { } further)
            newer = further;
        if (exists)
        {
            if (readOnly)
                return new Refusal($"This {table.Name} row is kept by the server; a device does not change it.");
            // A hidden row (a deleted minimal pair) stays deleted against an edit, but the learner
            // making it again (sent with a creation time after it was hidden; a pair's ID is the
            // same every time) brings it back, with its earlier answers.
            if (hidden && !madeAgain)
                return new Refusal($"The {table.Name} row was deleted.");
            if (hidden)
            {
                await using var unhide = new NpgsqlCommand(
                    "DELETE FROM \"SyncHiddenRow\" WHERE \"TableName\" = @table AND \"RowId\" = @id",
                    connection, transaction);
                unhide.Parameters.AddWithValue("table", table.Name);
                unhide.Parameters.AddWithValue("id", upsert.Id);
                await unhide.ExecuteNonQueryAsync(cancellationToken);
            }
            if (!sameCreation)
                return new Refusal($"Another device made this {table.Name} row first; the server keeps that one.");
            if (table.Name == "ActivitySession"
                && await KeepOtherRunAsync(connection, transaction, owner, upsert.Id, upsert.Fields, newer, types,
                    cancellationToken))
                return new Refusal("A later save of another run of this activity is kept; this run is kept as its own record.",
                    KeepWrites: true);
            if (!newer)
            {
                // An older edit loses, but a column that keeps the earliest value still takes an earlier
                // one it carries (a lookup made first on a device that was offline).
                var keptEarliest = await KeepEarliestAsync(connection, transaction, table.Name, ownerColumn,
                    rule.KeepEarliest, names, values, cancellationToken);
                return new Refusal($"The server's {table.Name} row was changed after this edit; the later edit is kept.",
                    KeepWrites: keptEarliest);
            }
            if (rule.AddedTo?.FirstOrDefault(names.Contains) is { } counter)
                return new Refusal($"{table.Name}.{counter} is only added to (plan.progress), never set on a stored row.");
            if (names.Count == 2)
                return null;
            if (table.Name == "LearningResource" && !names.Contains("SourceKind")
                && await SourceKeptAsTranscriptAsync(connection, transaction, upsert, cancellationToken) is { } source)
            {
                names.Add("SourceKind");
                values.Add(new NpgsqlParameter($"p{values.Count}", source));
            }
            var earliest = rule.KeepEarliest ?? [];
            var sets = names.Select((name, index) => (name, index)).Skip(2)
                .Select(column => earliest.Contains(column.name)
                    ? $"\"{column.name}\" = LEAST(\"{column.name}\", @{values[column.index].ParameterName})"
                    : $"\"{column.name}\" = @{values[column.index].ParameterName}");
            await using var update = new NpgsqlCommand(
                $"UPDATE \"{table.Name}\" SET {string.Join(", ", sets)} WHERE \"Id\" = @p0 AND \"{ownerColumn}\" = @p1",
                connection, transaction);
            update.Parameters.AddRange(values.ToArray());
            await update.ExecuteNonQueryAsync(cancellationToken);
            return null;
        }

        // An absent row that was deleted (by a device, the web or a cascade: the deletion
        // log has them all) stays deleted unless this edit is later than the last delete. A
        // device's delete is timed by the device, any other by the server.
        await using (var deleted = new NpgsqlCommand(
            """
            SELECT "OwnerId", @changed > COALESCE("ChangedAt", "DeletedAt") FROM "SyncDeletion"
            WHERE "TableName" = @table AND "RowId" = @id ORDER BY "Id" DESC LIMIT 1
            """, connection, transaction))
        {
            deleted.Parameters.AddWithValue("table", table.Name);
            deleted.Parameters.AddWithValue("id", upsert.Id);
            deleted.Parameters.Add(TimeParameter("changed", "timestamp with time zone", changedAt));
            await using var reader = await deleted.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0) && !string.Equals(reader.GetString(0), owner, StringComparison.Ordinal))
                    return new Refusal("The row is another learner's.");
                if (!reader.GetBoolean(1))
                    return new Refusal($"The {table.Name} row was deleted after this edit.");
            }
        }

        // INSERT .. ON CONFLICT would not do for the update above: PostgreSQL checks NOT NULL on the
        // proposed new row before it finds the conflict, so a change that names some fields of a
        // stored row would be refused. A new row therefore names every required field.
        var columns = string.Join(", ", names.Select(name => $"\"{name}\""));
        var parameters = string.Join(", ", values.Select(value => "@" + value.ParameterName));
        await using var insert = new NpgsqlCommand(
            $"INSERT INTO \"{table.Name}\" ({columns}) VALUES ({parameters})", connection, transaction);
        insert.Parameters.AddRange(values.ToArray());
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Applies only the rule's keep-the-earliest columns the change sent, as <c>LEAST</c> with the
    /// stored value. True when one was sent (the refusal then keeps that write).
    /// </summary>
    private static async Task<bool> KeepEarliestAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string tableName, string ownerColumn, IReadOnlyList<string>? keepEarliest, List<string> names,
        List<NpgsqlParameter> values, CancellationToken cancellationToken)
    {
        var columns = names.Select((name, index) => (name, index)).Skip(2)
            .Where(column => keepEarliest?.Contains(column.name) == true).ToList();
        if (columns.Count == 0)
            return false;
        var sets = columns.Select(column =>
            $"\"{column.name}\" = LEAST(\"{column.name}\", @{values[column.index].ParameterName})");
        await using var update = new NpgsqlCommand(
            $"UPDATE \"{tableName}\" SET {string.Join(", ", sets)} WHERE \"Id\" = @p0 AND \"{ownerColumn}\" = @p1",
            connection, transaction);
        update.Parameters.Add(values[0].Clone());
        update.Parameters.Add(values[1].Clone());
        foreach (var column in columns)
            update.Parameters.Add(values[column.index].Clone());
        await update.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Whether a Daily Review session as sent is further along than the one stored; null for another
    /// activity, or when neither is. A page left open on one device never undoes what another finished.
    /// </summary>
    private static async Task<bool?> DailyReviewSentIsFurtherAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncRowUpsert upsert, CancellationToken cancellationToken)
    {
        if (!upsert.Fields.TryGetProperty("StateJson", out var sent) || sent.ValueKind != JsonValueKind.String)
            return null;
        await using var select = new NpgsqlCommand(
            "SELECT \"StateJson\", \"LaunchContextKey\" FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @owner AND \"ActivityType\" = @type",
            connection, transaction);
        select.Parameters.AddWithValue("id", upsert.Id);
        select.Parameters.AddWithValue("owner", owner);
        select.Parameters.AddWithValue("type", ActivitySessionTypes.DailyReview);
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) && !reader.IsDBNull(0) && !reader.IsDBNull(1)
            ? SentenceStudio.Services.DailyReview.DailyReviewSessionRows.SentIsFurther(reader.GetString(0), sent.GetString(), owner, reader.GetString(1)) : null;
    }

    /// <summary>
    /// A quiz run row is one per learner, activity and launch, so two devices can each save a
    /// different run under one ID (ActivitySessionUploadMerge, carried over). The run that loses
    /// is kept as its own record (<see cref="SyncIds.ActivitySessionRecord"/>), ended if it was in
    /// progress. True when the sent run lost and was kept that way.
    /// </summary>
    private static async Task<bool> KeepOtherRunAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, string id, JsonElement fields, bool sentWins, IReadOnlyDictionary<string, string> types,
        CancellationToken cancellationToken)
    {
        if (!fields.TryGetProperty("StartedAt", out var sentStarted) || sentStarted.ValueKind == JsonValueKind.Null)
            return false;
        DateTime storedStarted;
        await using (var select = new NpgsqlCommand(
            "SELECT \"StartedAt\" FROM \"ActivitySession\" WHERE \"Id\" = @id AND \"UserId\" = @owner",
            connection, transaction))
        {
            select.Parameters.AddWithValue("id", id);
            select.Parameters.AddWithValue("owner", owner);
            storedStarted = (DateTime)(await select.ExecuteScalarAsync(cancellationToken))!;
        }
        var storedRecord = SyncIds.ActivitySessionRecord(id, storedStarted);
        var sentRecord = SyncIds.ActivitySessionRecord(id, ReadUtc(sentStarted));
        // The same run saved twice: the older save is only an earlier position.
        if (storedRecord == sentRecord)
            return false;

        const string Columns = "\"ActivityType\", \"LaunchContextKey\", \"StateJson\", \"Status\", \"StartedAt\", \"UpdatedAt\", \"CompletedAt\"";
        var recordId = sentWins ? storedRecord : sentRecord;
        string? state;
        if (sentWins)
        {
            await using var read = new NpgsqlCommand(
                "SELECT \"StateJson\" FROM \"ActivitySession\" WHERE \"Id\" = @id", connection, transaction);
            read.Parameters.AddWithValue("id", id);
            state = (string?)await read.ExecuteScalarAsync(cancellationToken);
        }
        else
        {
            string? Text(string name) => fields.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            if (Text("ActivityType") is not { Length: > 0 } activityType || ActivitySessionTypes.IsDeviceOnly(activityType, id)
                || Text("LaunchContextKey") is null || Text("StateJson") is null || Text("Status") is null
                || Text("UpdatedAt") is null)
                return false;
            state = Text("StateJson");
        }

        // A record already kept with the same state is the same run kept twice: one row. A
        // different run that started in the same second gets an ID of its own.
        await using (var existing = new NpgsqlCommand(
            "SELECT \"StateJson\" FROM \"ActivitySession\" WHERE \"Id\" = @record", connection, transaction))
        {
            existing.Parameters.AddWithValue("record", recordId);
            if (await existing.ExecuteScalarAsync(cancellationToken) is string kept)
            {
                if (kept == state)
                    return !sentWins;
                recordId = Guid.NewGuid().ToString();
            }
        }

        const string Ended = "CASE WHEN {0} = 'InProgress' THEN 'Abandoned' ELSE {0} END";
        await using var insert = new NpgsqlCommand { Connection = connection, Transaction = transaction };
        insert.Parameters.AddWithValue("record", recordId);
        insert.Parameters.AddWithValue("owner", owner);
        if (sentWins)
        {
            insert.CommandText = $"""
                INSERT INTO "ActivitySession" ("Id", "UserId", {Columns})
                SELECT @record, "UserId", "ActivityType", "LaunchContextKey", "StateJson",
                       {string.Format(CultureInfo.InvariantCulture, Ended, "\"Status\"")},
                       "StartedAt", "UpdatedAt", "CompletedAt"
                FROM "ActivitySession" WHERE "Id" = @id AND "UserId" = @owner
                """;
            insert.Parameters.AddWithValue("id", id);
        }
        else
        {
            var names = new[] { "ActivityType", "LaunchContextKey", "StateJson", "Status", "StartedAt", "UpdatedAt", "CompletedAt" };
            foreach (var name in names)
                insert.Parameters.Add(Parameter("r" + name, types[name],
                    fields.TryGetProperty(name, out var value) ? value : NullValue));
            insert.CommandText = $"""
                INSERT INTO "ActivitySession" ("Id", "UserId", {Columns})
                VALUES (@record, @owner, @rActivityType, @rLaunchContextKey, @rStateJson,
                        {string.Format(CultureInfo.InvariantCulture, Ended, "@rStatus")},
                        @rStartedAt, @rUpdatedAt, @rCompletedAt)
                """;
        }
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return !sentWins;
    }

    /// <summary>
    /// An editable row removed, unless the stored row was changed after the delete. The delete is
    /// remembered (the deletion log, <c>SyncDeletion</c>), so an older edit that arrives later does not bring the
    /// row back. Deleting a row the server does not hold is still remembered.
    /// </summary>
    private static async Task<Refusal?> DeleteRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncRowDelete delete, DateTime at, CancellationToken cancellationToken)
    {
        if (DeviceSyncTables.Find(delete.Table) is not { DeviceWritable: true } table)
            return new Refusal($"Devices do not delete {delete.Table} rows this way.");
        if (string.IsNullOrWhiteSpace(delete.Id))
            return new Refusal("A delete needs the row's ID.");
        var (rule, ownerColumn) = (table.Write!, table.OwnerColumn!);
        var types = await ColumnTypesAsync(connection, transaction, table.Name, cancellationToken);

        var exists = false;
        await using (var stored = new NpgsqlCommand(
            $"""
            SELECT t."{ownerColumn}", (@changed >= t."{rule.ChangedAt}") IS NOT FALSE,
                   ({rule.ReadOnlyWhen ?? "FALSE"}) IS TRUE
            FROM "{table.Name}" t WHERE t."Id" = @id FOR UPDATE
            """, connection, transaction))
        {
            stored.Parameters.AddWithValue("id", delete.Id);
            stored.Parameters.Add(TimeParameter("changed", types[rule.ChangedAt], at));
            await using var reader = await stored.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                exists = true;
                if (reader.IsDBNull(0) || !string.Equals(reader.GetString(0), owner, StringComparison.Ordinal))
                    return new Refusal("The row is another learner's.");
                if (reader.GetBoolean(2))
                    return new Refusal($"This {table.Name} row is kept by the server; a device does not delete it.");
                if (!reader.GetBoolean(1))
                    return new Refusal($"The {table.Name} row was changed after it was deleted; the later edit is kept.");
            }
        }

        // A row whose history must stay is hidden, not removed (a minimal pair and its answers).
        if (exists && rule.HideOnDelete)
        {
            await HideAsync(connection, transaction, owner, table, [delete.Id], at, cancellationToken);
            return null;
        }

        // A row the server does not hold may have been deleted for another learner already.
        if (!exists)
        {
            await using var earlier = new NpgsqlCommand(
                """
                SELECT "OwnerId" FROM "SyncDeletion"
                WHERE "TableName" = @table AND "RowId" = @id ORDER BY "Id" DESC LIMIT 1
                """, connection, transaction);
            earlier.Parameters.AddWithValue("table", table.Name);
            earlier.Parameters.AddWithValue("id", delete.Id);
            if (await earlier.ExecuteScalarAsync(cancellationToken) is string earlierOwner
                && !string.Equals(earlierOwner, owner, StringComparison.Ordinal))
                return new Refusal("The row is another learner's.");
        }

        await using (var remove = new NpgsqlCommand(
            $"DELETE FROM \"{table.Name}\" WHERE \"Id\" = @id AND \"{ownerColumn}\" = @owner", connection, transaction))
        {
            remove.Parameters.AddWithValue("id", delete.Id);
            remove.Parameters.AddWithValue("owner", owner);
            await remove.ExecuteNonQueryAsync(cancellationToken);
        }
        await RecordDeviceDeleteAsync(connection, transaction, table.Name, delete.Id, owner, at, cancellationToken);
        return null;
    }

    /// <summary>
    /// Adds the device's time to the deletion log row this transaction's delete wrote (the table's
    /// BEFORE DELETE trigger, AddSyncDeletionLog), or writes one when there was none: a row the
    /// server never held, or a table without the trigger. A later device delete of the same row
    /// keeps the later time, as the log's newest row is the one compared.
    /// </summary>
    private static async Task RecordDeviceDeleteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string tableName, string rowId, string owner, DateTime at, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            WITH latest AS (
                SELECT "Id", COALESCE("ChangedAt", "DeletedAt") AS "When", "DeletedAt" = now() AS "Mine"
                FROM "SyncDeletion" WHERE "TableName" = @table AND "RowId" = @id
                ORDER BY "Id" DESC LIMIT 1),
            stamped AS (
                UPDATE "SyncDeletion" d SET "ChangedAt" = @at, "OwnerId" = COALESCE(d."OwnerId", @owner)
                FROM latest WHERE d."Id" = latest."Id" AND latest."Mine" AND d."ChangedAt" IS NULL
                RETURNING d."Id")
            INSERT INTO "SyncDeletion" ("TableName", "RowId", "OwnerId", "ChangedAt")
            SELECT @table, @id, @owner, GREATEST(@at, COALESCE((SELECT "When" FROM latest), @at))
            WHERE NOT EXISTS (SELECT 1 FROM stamped)
            """, connection, transaction);
        command.Parameters.AddWithValue("table", tableName);
        command.Parameters.AddWithValue("id", rowId);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.Add(TimeParameter("at", "timestamp with time zone", at));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Time on a plan item: the minutes are added to the server's (capped as every client caps
    /// them), and a completion keeps the earliest completion time. The item is found by day and
    /// plan item, so it counts even when the server's row for it has another ID.
    /// </summary>
    private static async Task<Refusal?> ApplyPlanProgressAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, SyncPlanProgress progress, DateTime at,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(progress.PlanItemId))
            return new Refusal("Plan progress needs its plan item.");
        if (progress.AddMinutes is < 0 or > PlanDayRules.MaxMinutesSpent)
            return new Refusal($"Plan progress adds 0 to {PlanDayRules.MaxMinutesSpent} minutes.");
        var types = await ColumnTypesAsync(connection, transaction, "DailyPlanCompletion", cancellationToken);
        await using var update = new NpgsqlCommand(
            """
            UPDATE "DailyPlanCompletion" t SET
                "MinutesSpent" = LEAST(t."MinutesSpent" + @add, @max),
                "IsCompleted" = t."IsCompleted" OR @completed,
                "CompletedAt" = CASE WHEN @completed THEN LEAST(COALESCE(t."CompletedAt", @at), @at) ELSE t."CompletedAt" END,
                "UpdatedAt" = GREATEST(t."UpdatedAt", @updated)
            WHERE t."UserProfileId" = @owner AND t."Date" = @date AND t."PlanItemId" = @item AND t."IsArchived" = FALSE
            """, connection, transaction);
        update.Parameters.AddWithValue("add", progress.AddMinutes);
        update.Parameters.AddWithValue("max", PlanDayRules.MaxMinutesSpent);
        update.Parameters.AddWithValue("completed", progress.Completed);
        update.Parameters.Add(TimeParameter("at", types["CompletedAt"], at));
        update.Parameters.Add(TimeParameter("updated", types["UpdatedAt"], at));
        update.Parameters.AddWithValue("owner", owner);
        update.Parameters.Add(TimeParameter("date", types["Date"], Utc(progress.Date)));
        update.Parameters.AddWithValue("item", progress.PlanItemId);
        return await update.ExecuteNonQueryAsync(cancellationToken) == 0
            ? new Refusal("The server's plan has no such item that day.")
            : null;
    }

    private static DateTime Utc(DateTime time) => time.Kind switch
    {
        DateTimeKind.Local => time.ToUniversalTime(),
        _ => DateTime.SpecifyKind(time, DateTimeKind.Utc),
    };

    /// <summary>A sent time, as UTC; a value that is not one refuses the change.</summary>
    private static DateTime ReadUtc(JsonElement value)
    {
        try
        {
            return DateTime.Parse(value.GetString()!, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
        {
            throw new JsonException($"A time is not one: {ex.Message}", ex);
        }
    }

    /// <summary>A UTC time as a parameter of a time column's PostgreSQL type.</summary>
    private static NpgsqlParameter TimeParameter(string name, string type, DateTime utc) => type switch
    {
        "timestamp with time zone" => new NpgsqlParameter(name, NpgsqlDbType.TimestampTz)
            { Value = DateTime.SpecifyKind(utc, DateTimeKind.Utc) },
        "timestamp without time zone" => new NpgsqlParameter(name, NpgsqlDbType.Timestamp)
            { Value = DateTime.SpecifyKind(utc, DateTimeKind.Unspecified) },
        "date" => new NpgsqlParameter(name, NpgsqlDbType.Date) { Value = DateOnly.FromDateTime(utc) },
        _ => throw new InvalidOperationException($"A {type} column does not order edits."),
    };

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Columns = new();

    /// <summary>
    /// A row as JSON. A <c>date</c> column is sent as a midnight time: the models hold those days as
    /// times (<c>DailyPlan.Date</c>), so every client stores and compares them as times
    /// (docs/sync-contract.md).
    /// </summary>
    private static async Task<string> RowJsonAsync(NpgsqlConnection connection, string table,
        CancellationToken cancellationToken)
    {
        var dates = (await ColumnTypesAsync(connection, null, table, cancellationToken))
            .Where(column => column.Value == "date")
            .Select(column => $"'{column.Key}', t.\"{column.Key}\"::timestamp")
            .Order(StringComparer.Ordinal)
            .ToList();
        return dates.Count == 0 ? "to_jsonb(t)" : $"(to_jsonb(t) || jsonb_build_object({string.Join(", ", dates)}))";
    }

    private static async Task<IReadOnlyDictionary<string, string>> ColumnTypesAsync(NpgsqlConnection connection,
        NpgsqlTransaction? transaction, string table, CancellationToken cancellationToken)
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
        try
        {
            return ParameterCore(name, type, value);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentException)
        {
            // A value of the wrong kind can never be written: the change is refused, not retried.
            throw new JsonException($"A value for a {type} column is not one: {ex.Message}", ex);
        }
    }

    private static NpgsqlParameter ParameterCore(string name, string type, JsonElement value)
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
