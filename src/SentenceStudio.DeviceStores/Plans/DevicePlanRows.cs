using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Plans;

/// <summary>
/// DailyPlan and DailyPlanCompletion rows on the device: reading them, and writing them with
/// their outbox change in the same transaction (both are editable rows: all fields for a new row,
/// the changed fields for an update).
/// </summary>
internal static class DevicePlanRows
{
    public const string PlanTable = "DailyPlan";
    public const string CompletionTable = "DailyPlanCompletion";

    public const string PlanColumns =
        "\"Id\", \"UserProfileId\", \"Date\", \"GeneratedAtUtc\", \"Strategy\", \"RationaleFacts\", "
        + "\"NarrativeFacts\", \"CreatedAt\", \"UpdatedAt\", \"FocusVocabularyFacts\", \"Language\"";

    public const string CompletionColumns =
        "\"Id\", \"UserProfileId\", \"Date\", \"PlanItemId\", \"ActivityType\", \"ResourceId\", \"SkillId\", "
        + "\"IsCompleted\", \"CompletedAt\", \"MinutesSpent\", \"EstimatedMinutes\", \"Priority\", \"TitleKey\", "
        + "\"DescriptionKey\", \"Rationale\", \"NarrativeJson\", \"CreatedAt\", \"UpdatedAt\", \"IsArchived\", \"Language\"";

    public static DailyPlan ReadPlan(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        UserProfileId = reader.Str("UserProfileId"),
        Date = reader.Time("Date"),
        GeneratedAtUtc = reader.Time("GeneratedAtUtc"),
        Strategy = reader.Str("Strategy"),
        RationaleFacts = reader.StrOrNull("RationaleFacts"),
        NarrativeFacts = reader.StrOrNull("NarrativeFacts"),
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        FocusVocabularyFacts = reader.StrOrNull("FocusVocabularyFacts"),
        Language = reader.StrOrNull("Language"),
    };

    public static DailyPlanCompletion ReadCompletion(SqliteDataReader reader) => new()
    {
        Id = reader.Str("Id"),
        UserProfileId = reader.Str("UserProfileId"),
        Date = reader.Time("Date"),
        PlanItemId = reader.Str("PlanItemId"),
        ActivityType = reader.Str("ActivityType"),
        ResourceId = reader.StrOrNull("ResourceId"),
        SkillId = reader.StrOrNull("SkillId"),
        IsCompleted = reader.Bool("IsCompleted"),
        CompletedAt = reader.TimeOrNull("CompletedAt"),
        MinutesSpent = reader.Int("MinutesSpent"),
        EstimatedMinutes = reader.Int("EstimatedMinutes"),
        Priority = reader.Int("Priority"),
        TitleKey = reader.Str("TitleKey"),
        DescriptionKey = reader.Str("DescriptionKey"),
#pragma warning disable CS0618 // legacy columns still on the row until the drop-legacy migration
        Rationale = reader.Str("Rationale"),
        NarrativeJson = reader.StrOrNull("NarrativeJson"),
#pragma warning restore CS0618
        CreatedAt = reader.Time("CreatedAt"),
        UpdatedAt = reader.Time("UpdatedAt"),
        IsArchived = reader.Bool("IsArchived"),
        Language = reader.StrOrNull("Language"),
    };

    /// <summary>Every column but the ID, as a new row's outbox change carries it.</summary>
    public static List<(string Column, object? Value)> Fields(DailyPlan plan) =>
    [
        ("UserProfileId", plan.UserProfileId),
        ("Date", plan.Date),
        ("GeneratedAtUtc", plan.GeneratedAtUtc),
        ("Strategy", plan.Strategy),
        ("RationaleFacts", plan.RationaleFacts),
        ("NarrativeFacts", plan.NarrativeFacts),
        ("CreatedAt", plan.CreatedAt),
        ("UpdatedAt", plan.UpdatedAt),
        ("FocusVocabularyFacts", plan.FocusVocabularyFacts),
        ("Language", plan.Language),
    ];

    public static List<(string Column, object? Value)> Fields(DailyPlanCompletion row) =>
    [
        ("UserProfileId", row.UserProfileId),
        ("Date", row.Date),
        ("PlanItemId", row.PlanItemId),
        ("ActivityType", row.ActivityType),
        ("ResourceId", row.ResourceId),
        ("SkillId", row.SkillId),
        ("IsCompleted", row.IsCompleted),
        ("CompletedAt", row.CompletedAt),
        ("MinutesSpent", row.MinutesSpent),
        ("EstimatedMinutes", row.EstimatedMinutes),
        ("Priority", row.Priority),
        ("TitleKey", row.TitleKey),
        ("DescriptionKey", row.DescriptionKey),
#pragma warning disable CS0618 // legacy columns still on the row until the drop-legacy migration
        ("Rationale", row.Rationale),
        ("NarrativeJson", row.NarrativeJson),
#pragma warning restore CS0618
        ("CreatedAt", row.CreatedAt),
        ("UpdatedAt", row.UpdatedAt),
        ("IsArchived", row.IsArchived),
        ("Language", row.Language),
    ];

    /// <summary>Inserts a new row and queues all its fields.</summary>
    public static async Task InsertAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string table, string id, List<(string Column, object? Value)> fields, DateTime at,
        CancellationToken ct)
    {
        RequireOwner(owner, fields);
        var args = new List<(string Name, object? Value)> { ("@Id", id) };
        args.AddRange(fields.Select((field, index) => ($"@p{index}", field.Value)));
        var columns = string.Join(", ", fields.Select(field => $"\"{field.Column}\""));
        var values = string.Join(", ", fields.Select((_, index) => $"@p{index}"));
        await connection.ExecuteAsync(transaction,
            $"INSERT INTO \"{table}\" (\"Id\", {columns}) VALUES (@Id, {values})", ct, args.ToArray())
            .ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, table, id, fields, at, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the fields of <paramref name="after"/> that differ from <paramref name="before"/>
    /// to the owner's row and queues them; nothing when none changed.
    /// </summary>
    public static async Task UpdateChangedAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string table, string id, List<(string Column, object? Value)> before,
        List<(string Column, object? Value)> after, DateTime at, CancellationToken ct)
    {
        RequireOwner(owner, after);
        var changed = after.Where((field, index) => !Equals(field.Value, before[index].Value)).ToList();
        if (changed.Count == 0)
            return;
        var args = new List<(string Name, object? Value)> { ("@Id", id), ("@owner", owner) };
        args.AddRange(changed.Select((field, index) => ($"@p{index}", field.Value)));
        var sets = string.Join(", ", changed.Select((field, index) => $"\"{field.Column}\" = @p{index}"));
        var count = await connection.ExecuteAsync(transaction,
            $"UPDATE \"{table}\" SET {sets} WHERE \"Id\" = @Id AND \"UserProfileId\" = @owner", ct, args.ToArray())
            .ConfigureAwait(false);
        if (count != 1)
            throw new InvalidOperationException($"The owner's {table} row to update was not found.");
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, table, id, changed, at, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a plan item's time and completion (<paramref name="after"/>, changed from
    /// <paramref name="before"/>) and queues them as plan progress: the minutes this device added,
    /// which the server adds to its own, never a total that would overwrite another device's time.
    /// Nothing when neither changed.
    /// </summary>
    public static async Task RecordProgressAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, DailyPlanCompletion before, DailyPlanCompletion after, DateTime at, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (!string.Equals(after.UserProfileId, owner, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("A plan row is written only for its own owner.");
        var added = Math.Max(0, after.MinutesSpent - before.MinutesSpent);
        var completes = after.IsCompleted && !before.IsCompleted;
        if (added == 0 && !completes)
            return;
        var count = await connection.ExecuteAsync(transaction,
            """
            UPDATE "DailyPlanCompletion" SET "MinutesSpent" = @minutes, "IsCompleted" = @completed,
                "CompletedAt" = @completedAt, "UpdatedAt" = @updated
            WHERE "Id" = @id AND "UserProfileId" = @owner
            """, ct,
            ("@minutes", before.MinutesSpent + added), ("@completed", after.IsCompleted),
            ("@completedAt", after.CompletedAt), ("@updated", after.UpdatedAt), ("@id", after.Id), ("@owner", owner))
            .ConfigureAwait(false);
        if (count != 1)
            throw new InvalidOperationException($"The owner's {CompletionTable} row to update was not found.");
        await DeviceOutbox.EnqueuePlanProgressAsync(connection, transaction, owner,
            new SentenceStudio.Contracts.Sync.SyncPlanProgress(after.Id, after.Date, after.PlanItemId, added, completes),
            completes ? after.CompletedAt ?? at : at, ct).ConfigureAwait(false);
    }

    private static void RequireOwner(string owner, List<(string Column, object? Value)> fields)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (fields.FirstOrDefault(field => field.Column == "UserProfileId").Value is not string rowOwner
            || !string.Equals(rowOwner, owner, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("A plan row is written only for its own owner.");
    }

    /// <summary>The owner's plan for <paramref name="date"/> that holds <paramref name="planItemId"/>.</summary>
    internal static Task<PlanRow?> PlanOfItemAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string userId, string date, string planItemId, CancellationToken cancellationToken) =>
        connection.FirstOrDefaultAsync(transaction,
            """
            SELECT p."Id", p."FocusVocabularyFacts", p."NarrativeFacts" FROM "DailyPlan" p
            WHERE p."UserProfileId" = @owner AND substr(p."Date", 1, 10) = @date
              AND EXISTS (SELECT 1 FROM "DailyPlanCompletion" c
                          WHERE c."UserProfileId" = @owner AND substr(c."Date", 1, 10) = @date
                            AND c."PlanItemId" = @item AND c."Language" IS p."Language")
            ORDER BY p."GeneratedAtUtc" DESC LIMIT 1
            """, r => new PlanRow(r.Str("Id"), r.StrOrNull("FocusVocabularyFacts"), r.StrOrNull("NarrativeFacts")),
            cancellationToken, ("@owner", userId), ("@date", date), ("@item", planItemId));

    internal sealed record PlanRow(string Id, string? FocusVocabularyFacts, string? NarrativeFacts);
}
