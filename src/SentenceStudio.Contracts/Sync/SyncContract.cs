using System.Text.Json;

namespace SentenceStudio.Contracts.Sync;

// The device sync protocol (docs/sync-contract.md): two calls, pull and push. Any client in any
// language implements it from that document and its sample JSON; these types are the .NET form.

/// <summary>
/// "Give me everything of mine that changed after <see cref="Position"/>." Position 0 with no
/// cursor starts a full copy; the server then answers page by page with a cursor until the copy
/// is done, and the last page's position is where the next pull continues. <see cref="Tables"/>
/// limits a full copy to the named tables: a device that has just added tables copies only those,
/// and keeps its own position for the rest.
/// </summary>
public sealed record SyncPullRequest(long Position, string? Cursor = null, int? Limit = null,
    IReadOnlyList<string>? Tables = null);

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
/// change also carries the server's own copy of the rows it named: <see cref="Current"/> for a
/// change about one row (<c>row.upsert</c>, <c>row.delete</c>, <c>plan.progress</c>),
/// <see cref="Rows"/> for the other kinds. <see cref="SyncPulledRow.Row"/> is null when the server
/// has no such row for this owner. No later pull would send them, because a refusal changes
/// nothing on the server, so the device puts them in place of its copies now.
/// </summary>
public sealed record SyncPushResult(string ChangeId, string Status, string? Reason = null,
    SyncPulledRow? Current = null, IReadOnlyList<SyncPulledRow>? Rows = null);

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

    /// <summary>
    /// A new word: <see cref="SyncVocabularyCreate"/>, linked to the named resources in the same
    /// change. Creating a word the server already holds changes nothing but the links.
    /// </summary>
    public const string VocabularyCreate = "vocabulary.create";

    /// <summary>
    /// A word edited: <see cref="SyncFieldsUpdate"/>, merged field by field. A field the server's
    /// copy still holds as the device last saw it (<see cref="SyncFieldsUpdate.Base"/>) takes the
    /// edit; otherwise the later edit of that field wins.
    /// </summary>
    public const string VocabularyUpdate = "vocabulary.update";

    /// <summary>
    /// A word deleted: <see cref="SyncVocabularyDelete"/>. The word is hidden, not erased: its
    /// answer history stays on the server, its resource links and phrase parts go, and its
    /// minimal pairs are hidden with it. Devices receive it as removed.
    /// </summary>
    public const string VocabularyDelete = "vocabulary.delete";

    /// <summary>
    /// Duplicate words merged into one: <see cref="SyncVocabularyMerge"/>. The server runs the
    /// same merge the web runs: links, history and progress move to the keeper, the copies go.
    /// With <see cref="SyncVocabularyMerge.Decision"/> (the AI's call) the merge is also recorded
    /// as a duplicate decision the learner can undo.
    /// </summary>
    public const string VocabularyMerge = "vocabulary.merge";

    /// <summary>
    /// Duplicate copies of one term kept apart: <see cref="SyncVocabularyKeepApart"/>. The server
    /// records the decision (the duplicate scan stops showing them) and gives each copy the meaning
    /// and language named for it.
    /// </summary>
    public const string VocabularyKeepApart = "vocabulary.keepApart";

    /// <summary>
    /// A duplicate decision undone: <see cref="SyncVocabularyUndoDecision"/>. The server puts back
    /// what the decision changed; an undone merge brings its copies back under
    /// <c>SyncIds.RestoredDuplicateCopy</c> IDs, the ones the device gave them.
    /// </summary>
    public const string VocabularyUndoDecision = "vocabulary.undoDecision";

    /// <summary>
    /// The learner's mark on words (<see cref="SyncVocabularyMarks"/>): <see cref="SyncVocabularyMark"/>.
    /// The server sets the words' progress as the web does.
    /// </summary>
    public const string VocabularyMark = "vocabulary.mark";

    /// <summary>
    /// A new resource with its words: <see cref="SyncResourceCreate"/>, all in one change. A device
    /// never makes a smart resource; the server keeps those.
    /// </summary>
    public const string ResourceCreate = "resource.create";

    /// <summary>
    /// A resource deleted: <see cref="SyncResourceDelete"/>. Its links go with it; its words, and
    /// their history, stay. Applies unless the resource was changed after the delete.
    /// </summary>
    public const string ResourceDelete = "resource.delete";

    /// <summary>Words linked to a resource: <see cref="SyncResourceLinks"/>. Never a smart resource's.</summary>
    public const string ResourceLink = "resource.link";

    /// <summary>Words unlinked from a resource: <see cref="SyncResourceLinks"/>. Never a smart resource's.</summary>
    public const string ResourceUnlink = "resource.unlink";

    /// <summary>A phrase's parts replaced: <see cref="SyncPhraseParts"/>.</summary>
    public const string PhraseSetParts = "phrase.setParts";

    /// <summary>
    /// A history row (an answer or a finished round): <see cref="SyncHistoryAdd"/>, kept once by
    /// its ID and never changed. A Number Drill answer also moves the learner's mastery, which the
    /// server calculates.
    /// </summary>
    public const string HistoryAdd = "history.add";

    /// <summary>
    /// A Number Drill answer the learner said was correct after it was sent:
    /// <see cref="SyncHistoryCorrect"/>. The server marks the answer correct and recalculates the
    /// mastery it moved; a second correction of the same answer changes nothing.
    /// </summary>
    public const string HistoryCorrect = "history.correct";

    /// <summary>
    /// The learner's own profile edited: <see cref="SyncFieldsUpdate"/> with the profile's ID,
    /// merged field by field like <see cref="VocabularyUpdate"/>.
    /// </summary>
    public const string ProfileUpdate = "profile.update";

    /// <summary>
    /// A Describe a Scene image removed: <see cref="SyncSceneImageDelete"/>. The server removes the
    /// learner's row and, for a photo, its stored file. A photo is added by uploading it
    /// (<c>PUT /api/media/scene-images/{id}</c>), never by a change.
    /// </summary>
    public const string SceneImageDelete = "sceneImage.delete";
}

/// <summary>A Describe a Scene image the learner removed.</summary>
public sealed record SyncSceneImageDelete(string Id);

/// <summary>The learner's marks a <c>vocabulary.mark</c> change carries.</summary>
public static class SyncVocabularyMarks
{
    /// <summary>Mark Known (Learner-led only).</summary>
    public const string Known = "known";
    /// <summary>Practice again: a Known word back to Learning.</summary>
    public const string PracticeAgain = "practiceAgain";
    /// <summary>Start over from a score of zero.</summary>
    public const string StartOver = "startOver";
}

/// <summary>
/// A new word. <see cref="Fields"/> are its columns by name (the owner is the signed-in learner,
/// never sent); <see cref="ResourceIds"/> are the learner's resources it is linked to, under
/// <c>SyncIds.ResourceLink</c> IDs.
/// </summary>
public sealed record SyncVocabularyCreate(string Id, JsonElement Fields, IReadOnlyList<string>? ResourceIds = null);

/// <summary>
/// Fields of one row, merged field by field. <see cref="Base"/> holds, for each field in
/// <see cref="Fields"/>, the value the device's copy had before the edit.
/// </summary>
public sealed record SyncFieldsUpdate(string Id, JsonElement Fields, JsonElement? Base = null);

/// <summary>A word the learner deleted.</summary>
public sealed record SyncVocabularyDelete(string Id);

/// <summary>
/// Duplicate words: <see cref="MergedIds"/> fold into <see cref="KeeperId"/>. <see cref="Decision"/>,
/// when present, records the merge as a duplicate decision (the AI's call).
/// </summary>
public sealed record SyncVocabularyMerge(string KeeperId, IReadOnlyList<string> MergedIds,
    SyncDuplicateRecord? Decision = null);

/// <summary>
/// A merge recorded as a duplicate decision: the group's term key, who decided
/// (<c>VocabularyDuplicateDecider</c> by name: "Learner" or "Ai") and why, and the meaning and
/// language the kept word takes (null keeps its own).
/// </summary>
public sealed record SyncDuplicateRecord(string TermKey, string DecidedBy, string? Reason = null,
    string? Meaning = null, string? Language = null);

/// <summary>
/// Copies of one term kept apart. Each copy may name the meaning and language it takes (the
/// AI's clarified sense); null keeps its own. <see cref="DecidedBy"/> is "Learner" or "Ai".
/// <see cref="TermKey"/> is the copies' normalized target term, the one their decision's ID is
/// built from; the server refuses a set whose copies are not all of that term.
/// </summary>
public sealed record SyncVocabularyKeepApart(IReadOnlyList<SyncDuplicateCopy> Copies, string DecidedBy,
    string? Reason = null, string? TermKey = null);

/// <summary>One copy in a <see cref="SyncVocabularyKeepApart"/>.</summary>
public sealed record SyncDuplicateCopy(string Id, string? Meaning = null, string? Language = null);

/// <summary>
/// A duplicate decision the learner undid. <see cref="WordIds"/> are the words the device's undo
/// changed or brought back: a refused undo gives each back as the server has it (a copy the
/// device brought back, as removed).
/// </summary>
public sealed record SyncVocabularyUndoDecision(string DecisionId, IReadOnlyList<string>? WordIds = null);

/// <summary>A mark (<see cref="SyncVocabularyMarks"/>) on the learner's words.</summary>
public sealed record SyncVocabularyMark(IReadOnlyList<string> WordIds, string Mark);

/// <summary>
/// A new resource: its columns, the new words made with it (each linked to it), and the
/// learner's existing words linked to it.
/// </summary>
public sealed record SyncResourceCreate(string Id, JsonElement Fields,
    IReadOnlyList<SyncVocabularyCreate>? Words = null, IReadOnlyList<string>? LinkWordIds = null);

/// <summary>A resource the learner deleted.</summary>
public sealed record SyncResourceDelete(string Id);

/// <summary>Words linked to or unlinked from one of the learner's resources.</summary>
public sealed record SyncResourceLinks(string ResourceId, IReadOnlyList<string> WordIds);

/// <summary>
/// A phrase's parts: the learner's words it is built from, replacing the parts it had
/// (under <c>SyncIds.PhrasePart</c> IDs).
/// </summary>
public sealed record SyncPhraseParts(string PhraseWordId, IReadOnlyList<string> PartWordIds);

/// <summary>
/// A history row of <see cref="Table"/> (NumberAttempt, WordAssociationScore, MinimalPairAttempt,
/// UserActivity): its columns by name. The owner is the signed-in learner.
/// </summary>
public sealed record SyncHistoryAdd(string Table, string Id, JsonElement Fields);

/// <summary>A history row of <see cref="Table"/> (only NumberAttempt) the learner corrected to correct.</summary>
public sealed record SyncHistoryCorrect(string Table, string Id);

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

/// <param name="Form">
/// Whether the edit was made in the row's own form. A resource's tells a type chosen there (true) from a
/// harvested transcript's (false); null, from an older app, leaves it to whether the title is named.
/// </param>
public sealed record SyncRowUpsert(string Table, string Id, JsonElement Fields, bool? Form = null);
