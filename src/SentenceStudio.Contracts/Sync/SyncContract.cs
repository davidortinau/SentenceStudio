using System.Text.Json;

namespace SentenceStudio.Contracts.Sync;

// The device sync protocol (docs/sync-contract.md): two calls, pull and push. Any client in any
// language implements it from that document and its sample JSON; these types are the .NET form.

/// <summary>
/// "Give me everything of mine that changed after <see cref="Position"/>." Position 0 with no
/// cursor starts a full copy; the server then answers page by page with a cursor until the copy
/// is done, and the last page's position is where the next pull continues.
/// </summary>
public sealed record SyncPullRequest(long Position, string? Cursor = null, int? Limit = null);

/// <summary>
/// One page of a pull. <see cref="More"/> means pull again at once with the returned position and
/// cursor. A client stores <see cref="Position"/> only together with the page's rows (one
/// transaction), and only when <see cref="Cursor"/> is null.
/// </summary>
public sealed record SyncPullResponse(
    IReadOnlyList<SyncPulledRow> Rows, long Position, string? Cursor, bool More);

/// <summary>
/// One row as the server holds it now: its table, its ID and its columns by name. A null
/// <see cref="Row"/> means the row is gone and the client removes its copy.
/// </summary>
public sealed record SyncPulledRow(string Table, string Id, JsonElement? Row);

/// <summary>The changes a device made, oldest first, each with an ID made on the device.</summary>
public sealed record SyncPushRequest(string DeviceId, IReadOnlyList<SyncPushedChange> Changes);

/// <summary>
/// One change. <see cref="Kind"/> names what happened (<see cref="SyncChangeKinds"/>), and
/// <see cref="Data"/> carries its facts. Sending the same <see cref="ChangeId"/> again changes
/// nothing the second time.
/// </summary>
public sealed record SyncPushedChange(string ChangeId, string Kind, JsonElement Data, DateTime At);

public sealed record SyncPushResponse(IReadOnlyList<SyncPushResult> Results);

/// <summary>
/// <see cref="SyncPushStatus"/> for each change, with a reason when it was refused. A refused
/// <c>row.upsert</c> also carries the server's own copy of that row (<see cref="SyncPulledRow.Row"/>
/// null when the server has none for this owner): no later pull would send it, because a refusal
/// changes nothing on the server, so the device puts it in place of its copy now.
/// </summary>
public sealed record SyncPushResult(string ChangeId, string Status, string? Reason = null,
    SyncPulledRow? Current = null);

public static class SyncPushStatus
{
    /// <summary>The server applied the change.</summary>
    public const string Applied = "applied";
    /// <summary>The server had already applied this change ID; nothing changed.</summary>
    public const string Duplicate = "duplicate";
    /// <summary>The server will never apply it (not the owner's, malformed). Do not resend.</summary>
    public const string Refused = "refused";
}

public static class SyncChangeKinds
{
    /// <summary>
    /// An editable row: <c>{ "table", "id", "fields": { column: value } }</c>. The row is made
    /// when absent; otherwise only the named fields are set.
    /// </summary>
    public const string RowUpsert = "row.upsert";

    /// <summary>
    /// A quiz or activity answer: <see cref="SyncVocabularyAttempt"/>. The answer is history
    /// (kept once by its ID); the word's progress is calculated from it by the server.
    /// </summary>
    public const string VocabularyAttempt = "vocabulary.attempt";

    /// <summary>
    /// An editable row removed: <see cref="SyncRowDelete"/>. Applies unless the server's row was
    /// changed after the delete; the server remembers the delete, so an older edit sent later does
    /// not bring the row back.
    /// </summary>
    public const string RowDelete = "row.delete";

    /// <summary>
    /// Time spent on a plan item, and whether it was completed: <see cref="SyncPlanProgress"/>.
    /// The minutes are added to the server's, so two devices' time on one item both count.
    /// </summary>
    public const string PlanProgress = "plan.progress";
}

/// <summary>An editable row removed by the device.</summary>
public sealed record SyncRowDelete(string Table, string Id);

/// <summary>
/// Minutes spent on the owner's plan item for a day, added to the server's, and whether the
/// device completed it. <see cref="Id"/> is the device's row for the item; the server finds its
/// own by <see cref="Date"/> and <see cref="PlanItemId"/>, so a row the server made under another
/// ID still counts the time.
/// </summary>
public sealed record SyncPlanProgress(string Id, DateTime Date, string PlanItemId, int AddMinutes, bool Completed);

/// <summary>
/// One answer, with everything the server needs to score it as the device did.
/// <see cref="ContextId"/> is the ID of the learning-history row it becomes.
/// </summary>
public sealed record SyncVocabularyAttempt(
    string ContextId,
    string VocabularyWordId,
    string Activity,
    string InputMode,
    bool WasCorrect,
    float DifficultyWeight,
    string? ContextType,
    string? LearningResourceId,
    string? UserInput,
    string? ExpectedAnswer,
    int ResponseTimeMs,
    float? UserConfidence,
    float? PenaltyOverride,
    DateTime LearnedAt);

public sealed record SyncRowUpsert(string Table, string Id, JsonElement Fields);
