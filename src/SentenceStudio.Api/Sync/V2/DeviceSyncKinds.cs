using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Sync.V2;

// The change kinds that touch more than one row, or a row devices do not write field by field
// (docs/sync-contract.md, "Change kinds"). Each runs in the push's one transaction per change.
public static partial class DeviceSyncEndpoints
{
    /// <summary>Columns of a word the server keeps: a device never sets them.</summary>
    private static readonly string[] WordServerColumns = ["Id", "UserProfileId", "CreatedAt", "UpdatedAt"];

    /// <summary>Columns of a resource the server keeps (smart resources are the server's).</summary>
    private static readonly string[] ResourceServerColumns =
        ["Id", "UserProfileId", "CreatedAt", "IsSmartResource", "SmartResourceType"];

    /// <summary>
    /// The profile fields a device may set (<c>profile.update</c>). The ID, sign-in email and
    /// creation time are the server's.
    /// </summary>
    private static readonly string[] ProfileDeviceColumns =
    [
        "Name", "NativeLanguage", "TargetLanguage", "TargetLanguages", "DisplayLanguage",
        "PreferredSessionMinutes", "TargetCEFRLevel", "IanaTimeZoneId", "VocabQuizShowTextWithPhoto", "LearningMode",
    ];

    // Words

    /// <summary>
    /// A new word, and its links to <paramref name="alsoLinkTo"/> and the resources it names. A
    /// word the server already holds for this learner is left as it is; its links are still made.
    /// A resource the learner deleted on another device meanwhile is left out: the word is kept, and
    /// the refusal tells the device which link is gone.
    /// </summary>
    private static async Task<Refusal?> CreateWordAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncVocabularyCreate word, string? alsoLinkTo, DateTime at, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(word.Id) || word.Fields.ValueKind != JsonValueKind.Object)
            return new Refusal("A new word needs its ID and its fields.");
        var (exists, wordOwner, hidden) = await LockRowAsync(connection, transaction, "VocabularyWord", "UserProfileId",
            word.Id, cancellationToken);
        if (exists && wordOwner != owner)
            return new Refusal("The word is another learner's.");
        if (hidden)
            return new Refusal("The word was deleted.");
        if (!exists && await InsertRowAsync(connection, transaction, "VocabularyWord", "UserProfileId", owner, word.Id,
                word.Fields, WordServerColumns, at, cancellationToken, [("LexicalUnitType", 0)]) is { } refused)
            return refused;

        Refusal? resourceGone = null;
        foreach (var resource in (word.ResourceIds ?? []).Append(alsoLinkTo).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            if (await LinkAsync(connection, transaction, owner, resource, [word.Id], at, cancellationToken) is not { } notLinked)
                continue;
            if (!await DeletedByAsync(connection, transaction, owner, "LearningResource", resource, cancellationToken))
                return notLinked;
            resourceGone = new Refusal("A resource of the new word was deleted meanwhile; the word is kept.", KeepWrites: true);
        }
        return resourceGone;
    }

    /// <summary>
    /// A word's fields from a device, merged field by field (<see cref="MergeFieldsAsync"/>).
    /// </summary>
    private static Task<Refusal?> UpdateWordAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncFieldsUpdate update, DateTime at, CancellationToken cancellationToken) =>
        MergeFieldsAsync(connection, transaction, owner, "VocabularyWord", "UserProfileId", update, at,
            column => !WordServerColumns.Contains(column), rowTime: "UpdatedAt", cancellationToken);

    /// <summary>
    /// A word deleted on a device: hidden, not erased, so its answers and progress stay on the
    /// server (<see cref="HiddenRows.HideWordAsync"/>, as the web's delete hides). Refused when the
    /// word was changed after the delete.
    /// </summary>
    private static async Task<Refusal?> DeleteWordAsync(ApplicationDbContext db, string owner,
        SyncVocabularyDelete delete, DateTime at, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(delete.Id))
            return new Refusal("A deleted word needs its ID.");
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
        var (exists, wordOwner, hidden) = await LockRowAsync(connection, transaction, "VocabularyWord", "UserProfileId",
            delete.Id, cancellationToken);
        // Already gone or hidden: the delete is done.
        if (!exists || hidden)
            return null;
        if (wordOwner != owner)
            return new Refusal("The word is another learner's.");
        await using (var changed = new NpgsqlCommand(
            "SELECT @at >= \"UpdatedAt\" FROM \"VocabularyWord\" WHERE \"Id\" = @id", connection, transaction))
        {
            changed.Parameters.AddWithValue("id", delete.Id);
            changed.Parameters.Add(TimeParameter("at",
                (await ColumnTypesAsync(connection, transaction, "VocabularyWord", cancellationToken))["UpdatedAt"], at));
            if (await changed.ExecuteScalarAsync(cancellationToken) is false)
                return new Refusal("The word was changed after it was deleted; the later edit is kept.");
        }

        await HiddenRows.HideWordAsync(db, owner, delete.Id, at, cancellationToken);
        return null;
    }

    /// <summary>
    /// Duplicate words merged: the merge the web runs (<see cref="LearningResourceRepository"/>),
    /// in this change's serializable transaction.
    /// </summary>
    private static async Task<Refusal?> MergeWordsAsync(ApplicationDbContext db, LearningResourceRepository? resources,
        string owner, SyncVocabularyMerge merge, CancellationToken cancellationToken)
    {
        if (resources is null)
            return new Refusal("This server cannot merge words.");
        if (string.IsNullOrWhiteSpace(merge.KeeperId) || merge.MergedIds is not { Count: > 0 })
            return new Refusal("A merge needs the word kept and the copies merged into it.");
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
        if ((await HiddenAsync(connection, transaction, "VocabularyWord", [merge.KeeperId, .. merge.MergedIds],
                cancellationToken)).Count > 0)
            return new Refusal("A deleted word cannot be merged.");
        VocabularyMergeResult result;
        if (merge.Decision is { } decision)
        {
            if (Decider(decision.DecidedBy) is not { } decidedBy)
                return new Refusal("A duplicate decision is the learner's or the AI's.");
            result = await resources.MergeAndRecordInCallerTransactionAsync(db, merge.KeeperId, merge.MergedIds, owner,
                decision.TermKey, decision.Meaning, decision.Language, decidedBy, decision.Reason, cancellationToken);
        }
        else
            result = await resources.MergeInCallerTransactionAsync(db, merge.KeeperId, merge.MergedIds, owner,
                cancellationToken);
        return result.Changed ? null : new Refusal(result.RefusalKey ?? "Vocabulary_MergeRefusedNothingToMove");
    }

    /// <summary>
    /// Copies of one term kept apart: the web's Keep Apart (<see cref="LearningResourceRepository"/>),
    /// in this change's serializable transaction. A hidden copy is not the learner's word any more,
    /// so a set naming one is refused.
    /// </summary>
    private static async Task<Refusal?> KeepApartAsync(ApplicationDbContext db, LearningResourceRepository? resources,
        string owner, SyncVocabularyKeepApart keepApart, CancellationToken cancellationToken)
    {
        if (resources is null)
            return new Refusal("This server cannot keep words apart.");
        if (Decider(keepApart.DecidedBy) is not { } decidedBy)
            return new Refusal("A duplicate decision is the learner's or the AI's.");
        if (keepApart.Copies is not { Count: > 1 } copies || copies.Any(copy => string.IsNullOrWhiteSpace(copy.Id)))
            return new Refusal("Keeping copies apart needs two or more of them.");
        if (keepApart.TermKey is { } termKey && (await db.VocabularyWords.AsNoTracking().OwnedBy(owner)
                .Where(word => copies.Select(copy => copy.Id).Contains(word.Id))
                .Select(word => word.TargetLanguageTerm).ToListAsync(cancellationToken))
            .Any(term => VocabularyDuplicatePolicy.NormalizeTargetTerm(term) != termKey))
            return new Refusal("The copies are not all of the term the device named.");
        var sets = copies.Select(copy => new VocabularyDuplicateAiSet([copy.Id], copy.Meaning ?? string.Empty,
            copy.Language)).ToArray();
        return await resources.KeepApartInCallerTransactionAsync(db, owner, sets, decidedBy, keepApart.Reason,
                cancellationToken)
            ? null
            : new Refusal("The copies are not all the learner's words of one term.");
    }

    /// <summary>A duplicate decision undone, as the web undoes it, in this change's serializable transaction.</summary>
    private static async Task<Refusal?> UndoDecisionAsync(ApplicationDbContext db, LearningResourceRepository? resources,
        string owner, SyncVocabularyUndoDecision undo, CancellationToken cancellationToken)
    {
        if (resources is null)
            return new Refusal("This server cannot undo duplicate decisions.");
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
        if (await resources.UndoDuplicateDecisionInCallerTransactionAsync(db, undo.DecisionId, owner, cancellationToken))
        {
            // The copies exist now: nothing sent for them belongs to another word any more.
            await using var back = new NpgsqlCommand(
                "DELETE FROM \"SyncWordMerge\" WHERE \"OwnerId\" = @owner AND \"MergedId\" = ANY(@words)", connection, transaction);
            back.Parameters.AddWithValue("owner", owner);
            back.Parameters.AddWithValue("words", (undo.WordIds ?? []).ToArray());
            await back.ExecuteNonQueryAsync(cancellationToken);
            return null;
        }
        return new Refusal("The decision is not the learner's, is undone already, or its kept word is gone.",
            KeepWrites: await KeepAnswersOfUnmadeCopiesAsync(connection, transaction, owner, undo, cancellationToken));
    }

    /// <summary>
    /// A refused undo of a merge (the server refused the merge too: a copy was deleted elsewhere): the copies
    /// the device brought back never exist here. What the learner answered on them before the sync counts
    /// for the words they were copies of, as an answer to a word merged away does. True when any was noted.
    /// </summary>
    private static async Task<bool> KeepAnswersOfUnmadeCopiesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncVocabularyUndoDecision undo, CancellationToken cancellationToken)
    {
        var unmade = (undo.WordIds ?? []).Where(id => id is { Length: > 0 }).ToHashSet(StringComparer.Ordinal);
        var words = new List<(string Id, string Now)>();
        await using (var select = new NpgsqlCommand(
            """
            SELECT "Id", "Id" FROM "VocabularyWord" WHERE "UserProfileId" = @owner
            UNION ALL SELECT "MergedId", "KeeperId" FROM "SyncWordMerge" WHERE "OwnerId" = @owner
            """, connection, transaction))
        {
            select.Parameters.AddWithValue("owner", owner);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                words.Add((reader.GetString(0), reader.GetString(1)));
        }
        unmade.ExceptWith(words.Select(word => word.Id));
        var any = false;
        foreach (var (id, now) in unmade.Count == 0 ? [] : words)
        {
            // The copy's ID is a hash of the decision and the word's own ID.
            var copy = SyncIds.RestoredDuplicateCopy(undo.DecisionId, id);
            if (!unmade.Remove(copy))
                continue;
            await using var note = new NpgsqlCommand(
                """
                INSERT INTO "SyncWordMerge" ("MergedId", "KeeperId", "OwnerId", "MergedAt")
                VALUES (@copy, @word, @owner, now()) ON CONFLICT ("MergedId") DO NOTHING
                """, connection, transaction);
            note.Parameters.AddWithValue("copy", copy);
            note.Parameters.AddWithValue("word", now);
            note.Parameters.AddWithValue("owner", owner);
            any |= await note.ExecuteNonQueryAsync(cancellationToken) > 0;
        }
        return any;
    }

    private static VocabularyDuplicateDecider? Decider(string? name) =>
        Enum.TryParse<VocabularyDuplicateDecider>(name, ignoreCase: false, out var decider)
        && Enum.IsDefined(decider) ? decider : null;

    /// <summary>
    /// The learner's mark on words, set as the web sets it, at the time the learner made it: a mark
    /// made after it, elsewhere, stands, and a mark that changes nothing for that reason is refused,
    /// so the device takes the server's rows.
    /// </summary>
    private static async Task<Refusal?> MarkWordsAsync(ApplicationDbContext db, string owner, SyncVocabularyMark mark,
        DateTime at, ILogger logger, CancellationToken cancellationToken)
    {
        VocabularyLearnerAction? action = mark.Mark switch
        {
            SyncVocabularyMarks.Known => VocabularyLearnerAction.MarkKnown,
            SyncVocabularyMarks.PracticeAgain => VocabularyLearnerAction.PracticeAgain,
            SyncVocabularyMarks.StartOver => VocabularyLearnerAction.StartOver,
            _ => null,
        };
        if (action is null)
            return new Refusal($"'{mark.Mark}' is not a mark.");
        var result = await VocabularyProgressRepository.ApplyLearnerActionAsync(db, mark.WordIds ?? [], action.Value,
            owner, logger, cancellationToken, madeAt: at);
        if (result.RefusalKey is { } key)
            return new Refusal(key);
        await db.SaveMadeAtAsync(at, cancellationToken);
        // Words with a later mark keep it. The refusal brings the server's rows for every word
        // the mark named back to the device, which would otherwise keep its stale mark on them;
        // the words it did change stay changed.
        return result.Superseded > 0
            ? new Refusal($"{result.Superseded} of these words were marked again after this change; the later mark stands.",
                KeepWrites: true)
            : null;
    }

    // Resources

    /// <summary>
    /// A resource's fields with its source as this server stores it. One it does not know (a newer app's)
    /// is left out and the rest applies: refusing it would remove a new resource from the device.
    /// </summary>
    private static JsonElement WithKnownSource(JsonElement fields)
    {
        if (!fields.TryGetProperty(nameof(LearningResource.SourceKind), out var sent) || sent.ValueKind == JsonValueKind.Null)
            return fields;
        var known = sent.ValueKind == JsonValueKind.String ? WordSources.Known(sent.GetString()) : null;
        var node = System.Text.Json.Nodes.JsonNode.Parse(fields.GetRawText())!.AsObject();
        if (known is null)
            node.Remove(nameof(LearningResource.SourceKind));
        else
            node[nameof(LearningResource.SourceKind)] = known;
        return JsonSerializer.SerializeToElement(node);
    }

    /// <summary>
    /// The source to store with "Harvest transcript", which makes a resource a transcript: the one its old
    /// type gave, when the stored row (locked by the caller) has none. Null when there is nothing to store.
    /// The edit says whether it is a harvest (<see cref="SyncRowUpsert.Form"/>); an older app's does not, and
    /// names the title in every edit but a harvest.
    /// </summary>
    private static async Task<string?> SourceKeptAsTranscriptAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        SyncRowUpsert upsert, CancellationToken cancellationToken)
    {
        if ((upsert.Form ?? upsert.Fields.TryGetProperty("Title", out _))
            || !upsert.Fields.TryGetProperty("MediaType", out var type) || type.ValueKind != JsonValueKind.String
            || type.GetString() != "Transcript")
            return null;
        await using var read = new NpgsqlCommand(
            """SELECT "MediaType" FROM "LearningResource" WHERE "Id" = @id AND "SourceKind" IS NULL AND "MediaType" <> 'Transcript'""",
            connection, transaction);
        read.Parameters.AddWithValue("id", upsert.Id);
        return WordSources.KeptAsTranscript(null, await read.ExecuteScalarAsync(cancellationToken) as string);
    }

    /// <summary>A new resource, the words made with it and the learner's words linked to it.</summary>
    private static async Task<Refusal?> CreateResourceAsync(ApplicationDbContext db, string owner, SyncResourceCreate create,
        DateTime at, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
        if (string.IsNullOrWhiteSpace(create.Id) || create.Fields.ValueKind != JsonValueKind.Object)
            return new Refusal("A new resource needs its ID and its fields.");
        var (exists, resourceOwner, _) = await LockRowAsync(connection, transaction, "LearningResource",
            "UserProfileId", create.Id, cancellationToken);
        if (exists && resourceOwner != owner)
            return new Refusal("The resource is another learner's.");
        if (!exists && await InsertRowAsync(connection, transaction, "LearningResource", "UserProfileId", owner,
                create.Id, WithKnownSource(create.Fields), ResourceServerColumns, at, cancellationToken,
                [("IsSmartResource", false)]) is { } refused)
            return refused;
        var kept = 0;
        foreach (var word in create.Words ?? [])
        {
            if (SyncIds.IsStartWord(word.Id)
                && await OwnWordForStartAsync(db, connection, transaction, owner, word, at, cancellationToken) is { } own)
            {
                if (own.Length > 0 && await LinkAsync(connection, transaction, owner, create.Id, [own], at, cancellationToken) is { KeepWrites: false } notLinked)
                    return notLinked;
                kept++;
                continue;
            }
            if (await CreateWordAsync(connection, transaction, owner, word, create.Id, at, cancellationToken)
                is { } wordRefused)
                return wordRefused;
        }
        var refusedLinks = create.LinkWordIds is { Count: > 0 } links
            ? await LinkAsync(connection, transaction, owner, create.Id, links, at, cancellationToken)
            : null;
        return refusedLinks ?? (kept == 0 ? null
            : new Refusal($"The learner already has {kept} of the words; theirs are linked, and one deleted since stays deleted.", KeepWrites: true));
    }

    /// <summary>
    /// The learner's own word that a word from the start (<see cref="SyncIds.StartWord"/>) would repeat, a deleted one
    /// included, which comes back with its history: the device could not know of it. Answers the device
    /// made on its copy go to this word, as after a merge. Null when there is none; empty when they deleted it after
    /// the start was saved, and it stays deleted.
    /// </summary>
    private static async Task<string?> OwnWordForStartAsync(ApplicationDbContext db, NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, SyncVocabularyCreate word, DateTime at, CancellationToken cancellationToken)
    {
        string? Field(string name) => word.Fields.ValueKind == JsonValueKind.Object && word.Fields.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (Field("TargetLanguageTerm") is not { Length: > 0 } term || Field("Language") is not { Length: > 0 } language
            || (await LockRowAsync(connection, transaction, "VocabularyWord", "UserProfileId", word.Id, cancellationToken)).Exists)
            return null;
        var made = new VocabularyWord { TargetLanguageTerm = term, NativeLanguageTerm = Field("NativeLanguageTerm") ?? string.Empty };
        var own = await db.VocabularyWords.AsNoTracking().OwnedBy(owner).InLanguage(language)
            .Select(row => new { row.Id, row.TargetLanguageTerm, row.NativeLanguageTerm }).ToListAsync(cancellationToken);
        var found = StartContent.SameWord(made, own.Select(row => (row.Id, row.TargetLanguageTerm, (string?)row.NativeLanguageTerm)));
        if (found is null)
        {
            var hidden = await HiddenRows.HiddenWordsInAsync(db, owner, language, cancellationToken);
            found = StartContent.SameWord(made, hidden.Select(row => (row.Id, row.Term, row.Meaning)));
            if (found is null)
                return null;
            if (hidden.First(row => row.Id == found).HiddenAt > at)
                return string.Empty;
            await HiddenRows.ShowWordAgainAsync(db, owner, found, at, cancellationToken);
        }
        await ExecuteAsync(connection, transaction,
            """
            INSERT INTO "SyncWordMerge" ("MergedId", "KeeperId", "OwnerId", "MergedAt") VALUES (@made, @own, @owner, @at)
            ON CONFLICT ("MergedId") DO UPDATE SET "KeeperId" = excluded."KeeperId" WHERE "SyncWordMerge"."OwnerId" = excluded."OwnerId"
            """, cancellationToken, ("made", word.Id), ("own", found), ("owner", owner),
            ("at", TimeParameter("at", "timestamp with time zone", at)));
        return found;
    }

    /// <summary>
    /// Links the learner's words to one of their resources, once per pair, under
    /// <see cref="SyncIds.ResourceLink"/> IDs. Never a smart resource (the server fills those) and
    /// never a deleted word. A pair unlinked later than <paramref name="at"/> stays unlinked
    /// (<see cref="LaterLinkChangesAsync"/>).
    /// </summary>
    private static async Task<Refusal?> LinkAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, string resourceId, IReadOnlyCollection<string> wordIds, DateTime at,
        CancellationToken cancellationToken)
    {
        if (await LockResourceForLinksAsync(connection, transaction, owner, resourceId, cancellationToken) is { } refused)
            return refused;
        var words = wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (words.Length == 0)
            return null;
        if (!await OwnsAllAsync(connection, transaction, owner, "VocabularyWord", words, cancellationToken))
            return new Refusal("A word to link is not this learner's.");
        if ((await HiddenAsync(connection, transaction, "VocabularyWord", words, cancellationToken)).Count > 0)
            return new Refusal("A deleted word cannot be linked.");
        var later = await LaterLinkChangesAsync(connection, transaction, resourceId, words, at, cancellationToken);
        var linking = words.Where(word => !later.Contains(word)).ToArray();
        await ExecuteAsync(connection, transaction,
            """
            INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId")
            SELECT x.id, @resource, x.word FROM unnest(@ids, @words) AS x(id, word)
            WHERE NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m
                WHERE m."ResourceId" = @resource AND m."VocabularyWordId" = x.word)
            """, cancellationToken, ("resource", resourceId),
            ("ids", linking.Select(word => SyncIds.ResourceLink(resourceId, word)).ToArray()), ("words", linking));
        await RecordLinkChangesAsync(connection, transaction, resourceId, linking, at, cancellationToken);
        await TakeBackPlacementsAsync(connection, transaction, owner, resourceId, linking, at, cancellationToken);
        return later.Count == 0 ? null : LaterLinkChangeRefusal(later.Count, linked: false);
    }

    private static Task<Refusal?> LinkAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string owner,
        SyncResourceLinks links, DateTime at, CancellationToken cancellationToken) =>
        LinkAsync(connection, transaction, owner, links.ResourceId, links.WordIds ?? [], at, cancellationToken);

    /// <summary>
    /// Unlinks words from one of the learner's resources (never a smart resource). A pair linked
    /// again later than <paramref name="at"/> stays linked.
    /// </summary>
    private static async Task<Refusal?> UnlinkAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncResourceLinks links, DateTime at, CancellationToken cancellationToken)
    {
        if (await LockResourceForLinksAsync(connection, transaction, owner, links.ResourceId, cancellationToken)
            is { } refused)
            return refused;
        var words = (links.WordIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).ToArray();
        var later = await LaterLinkChangesAsync(connection, transaction, links.ResourceId, words, at, cancellationToken);
        var unlinking = words.Where(word => !later.Contains(word)).ToArray();
        await ExecuteAsync(connection, transaction,
            """
            DELETE FROM "ResourceVocabularyMapping"
            WHERE "ResourceId" = @resource AND "VocabularyWordId" = ANY(@words)
            """, cancellationToken, ("resource", links.ResourceId), ("words", unlinking));
        await RecordLinkChangesAsync(connection, transaction, links.ResourceId, unlinking, at, cancellationToken);
        return later.Count == 0 ? null : LaterLinkChangeRefusal(later.Count, linked: true);
    }

    /// <summary>
    /// The words whose link to the resource was made or removed after <paramref name="at"/>: by a
    /// device (its time, recorded below) or by the web, the API or Sam (the server's time, recorded
    /// by the AddSyncChangeTimeTriggers trigger). The resource is locked, so the times cannot move
    /// meanwhile.
    /// </summary>
    private static async Task<HashSet<string>> LaterLinkChangesAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string resourceId, IReadOnlyCollection<string> words, DateTime at,
        CancellationToken cancellationToken)
    {
        var later = new HashSet<string>(StringComparer.Ordinal);
        if (words.Count == 0)
            return later;
        await using var select = new NpgsqlCommand(
            """
            SELECT "RowId" FROM "SyncFieldTime"
            WHERE "TableName" = 'ResourceVocabularyMapping' AND "ColumnName" = 'Linked'
              AND "RowId" = ANY(@keys) AND "ChangedAt" > @at
            """, connection, transaction);
        select.Parameters.AddWithValue("keys", words.Select(word => LinkKey(resourceId, word)).ToArray());
        select.Parameters.Add(TimeParameter("at", "timestamp with time zone", at));
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        var prefix = resourceId + "/";
        while (await reader.ReadAsync(cancellationToken))
            later.Add(reader.GetString(0)[prefix.Length..]);
        return later;
    }

    /// <summary>When each pair was last linked or unlinked by a device: the later of the two times kept.</summary>
    private static Task RecordLinkChangesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string resourceId, IReadOnlyCollection<string> words, DateTime at, CancellationToken cancellationToken) =>
        words.Count == 0
            ? Task.CompletedTask
            : ExecuteAsync(connection, transaction,
                """
                INSERT INTO "SyncFieldTime" AS f ("TableName", "RowId", "ColumnName", "ChangedAt")
                SELECT 'ResourceVocabularyMapping', k, 'Linked', @at FROM unnest(@keys) AS k
                ON CONFLICT ("TableName", "RowId", "ColumnName")
                DO UPDATE SET "ChangedAt" = GREATEST(f."ChangedAt", excluded."ChangedAt")
                """, cancellationToken, ("keys", words.Select(word => LinkKey(resourceId, word)).ToArray()),
                ("at", TimeParameter("at", "timestamp with time zone", at)));

    /// <summary>The key a link's time is kept under; the trigger of AddSyncChangeTimeTriggers builds the same.</summary>
    private static string LinkKey(string resourceId, string wordId) => resourceId + "/" + wordId;

    /// <summary>
    /// Some pairs were changed later than this change: they keep the later state, the rest of the
    /// change stays applied, and the device takes the server's links for every pair it named.
    /// </summary>
    private static Refusal LaterLinkChangeRefusal(int count, bool linked) => new(
        $"{count} of these words were {(linked ? "linked again" : "unlinked")} after this change; the later change is kept.",
        KeepWrites: true);

    /// <summary>
    /// Locks the resource whose links change, so two changes to one resource's links take turns
    /// (the links have no unique key of their own). Refuses another learner's and a smart resource.
    /// </summary>
    private static async Task<Refusal?> LockResourceForLinksAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, string resourceId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
            return new Refusal("A link needs its resource.");
        await using var select = new NpgsqlCommand(
            """SELECT "UserProfileId", "IsSmartResource" FROM "LearningResource" WHERE "Id" = @id FOR UPDATE""",
            connection, transaction);
        select.Parameters.AddWithValue("id", resourceId);
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(0) || reader.GetString(0) != owner)
            return new Refusal("The resource is not this learner's.");
        return reader.GetBoolean(1)
            ? new Refusal("A smart resource's words are chosen by the server; a device does not change them.")
            : null;
    }

    /// <summary>
    /// A phrase's parts, replacing those that are the learner's words (as the web's phrase editor
    /// does), under <see cref="SyncIds.PhrasePart"/> IDs.
    /// </summary>
    private static async Task<Refusal?> SetPhrasePartsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncPhraseParts parts, DateTime at, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(parts.PhraseWordId))
            return new Refusal("Phrase parts need their phrase.");
        var (exists, phraseOwner, hidden) = await LockRowAsync(connection, transaction, "VocabularyWord",
            "UserProfileId", parts.PhraseWordId, cancellationToken);
        if (!exists || phraseOwner != owner || hidden)
            return new Refusal("The phrase is not one of this learner's words.");
        var wanted = (parts.PartWordIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id) && id != parts.PhraseWordId)
            .Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length > 0
            && (!await OwnsAllAsync(connection, transaction, owner, "VocabularyWord", wanted, cancellationToken)
                || (await HiddenAsync(connection, transaction, "VocabularyWord", wanted, cancellationToken)).Count > 0))
            return new Refusal("A part is not one of this learner's words.");
        await ExecuteAsync(connection, transaction,
            """
            DELETE FROM "PhraseConstituent" p
            WHERE p."PhraseWordId" = @phrase AND NOT (p."ConstituentWordId" = ANY(@wanted))
              AND EXISTS (SELECT 1 FROM "VocabularyWord" w WHERE w."Id" = p."ConstituentWordId" AND w."UserProfileId" = @owner);
            INSERT INTO "PhraseConstituent" ("Id", "PhraseWordId", "ConstituentWordId", "CreatedAt")
            SELECT x.id, @phrase, x.part, @at FROM unnest(@ids, @wanted) AS x(id, part)
            WHERE NOT EXISTS (SELECT 1 FROM "PhraseConstituent" p
                WHERE p."PhraseWordId" = @phrase AND p."ConstituentWordId" = x.part);
            """, cancellationToken, ("phrase", parts.PhraseWordId), ("owner", owner), ("wanted", wanted),
            ("ids", wanted.Select(part => SyncIds.PhrasePart(parts.PhraseWordId, part)).ToArray()),
            ("at", TimeParameter("at", (await ColumnTypesAsync(connection, transaction, "PhraseConstituent",
                cancellationToken))["CreatedAt"], at)));
        return null;
    }

    // History and profile

    /// <summary>
    /// A history row, kept once by its ID. A Number Drill answer also moves the learner's mastery
    /// of its bucket (<see cref="NumberMasteryFold"/>), which is calculated here, not on devices.
    /// </summary>
    private static async Task<Refusal?> AddHistoryAsync(ApplicationDbContext db, string owner, SyncHistoryAdd add,
        DateTime at, CancellationToken cancellationToken)
    {
        if (DeviceSyncTables.Find(add.Table) is not { DeviceAppends: true } table)
            return new Refusal($"Devices do not add {add.Table} rows as history.");
        if (string.IsNullOrWhiteSpace(add.Id) || add.Fields.ValueKind != JsonValueKind.Object)
            return new Refusal("A history row needs its ID and its fields.");
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
        var (exists, rowOwner, _) = await LockRowAsync(connection, transaction, table.Name, table.OwnerColumn!, add.Id,
            cancellationToken);
        if (exists)
            return rowOwner == owner ? null : new Refusal("The row is another learner's.");
        // An answer made offline on a word merged away since goes to the word it was merged into.
        var fields = await FollowWordMergesAsync(connection, transaction, owner, table.History!.References, add.Fields,
            cancellationToken);
        if (await ReferenceRefusalAsync(connection, transaction, owner, table.History!.References, fields,
                cancellationToken) is { } badReference)
            return badReference;
        if (await InsertRowAsync(connection, transaction, table.Name, table.OwnerColumn!, owner, add.Id, fields,
                ["Id"], at, cancellationToken) is { } refused)
            return refused;

        if (table.Name == "NumberAttempt")
            await RefoldNumberMasteryAsync(db, owner, add.Id, cancellationToken);
        return null;
    }

    /// <summary>
    /// A Number Drill answer the learner corrected to correct after it was sent: marked correct, and
    /// the mastery of its bucket recalculated. Already correct: nothing changes (the change can
    /// arrive twice). Refused when the server has no such answer of this learner's.
    /// </summary>
    private static async Task<Refusal?> CorrectHistoryAsync(ApplicationDbContext db, string owner,
        SyncHistoryCorrect correction, CancellationToken cancellationToken)
    {
        if (correction.Table != "NumberAttempt")
            return new Refusal($"Devices do not correct {correction.Table} rows.");
        if (string.IsNullOrWhiteSpace(correction.Id))
            return new Refusal("A correction needs the answer's ID.");
        var attempt = await db.NumberAttempts.SingleOrDefaultAsync(row => row.Id == correction.Id, cancellationToken);
        if (attempt is null || attempt.UserProfileId != owner)
            return new Refusal("The server has no such answer of this learner's.");
        if (attempt.IsCorrect)
            return null;
        attempt.IsCorrect = true;
        await db.SaveChangesAsync(cancellationToken);
        await RefoldNumberMasteryAsync(db, owner, attempt.Id, cancellationToken);
        return null;
    }

    /// <summary>
    /// The mastery of the bucket <paramref name="attemptId"/> answered, folded again from every one of
    /// the learner's answers in it, oldest first (<see cref="NumberMasteryFold"/>). The same answers give
    /// the same mastery whatever order they reached the server in, and a corrected answer counts as
    /// corrected. The row keeps its ID.
    /// </summary>
    private static async Task RefoldNumberMasteryAsync(ApplicationDbContext db, string owner, string attemptId,
        CancellationToken cancellationToken)
    {
        var attempt = await db.NumberAttempts.AsNoTracking().SingleAsync(row => row.Id == attemptId, cancellationToken);
        var answers = await db.NumberAttempts.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.LanguageCode == attempt.LanguageCode
                && row.ContextCode == attempt.ContextCode && row.CounterId == attempt.CounterId
                && row.System == attempt.System && row.Bucket == attempt.Bucket)
            .ToListAsync(cancellationToken);
        answers = answers.OrderBy(row => row.AttemptedAt).ThenBy(row => row.Id, StringComparer.Ordinal).ToList();
        var folded = NumberMasteryFold.NewProgress(owner, attempt.LanguageCode, attempt.ContextCode,
            attempt.CounterId, attempt.System, attempt.Bucket, answers[0].AttemptedAt);
        foreach (var answer in answers)
            NumberMasteryFold.Apply(folded, answer.IsCorrect, answer.LatencyMs, answer.AttemptedAt);

        var progress = await db.NumberMasteryProgresses.FirstOrDefaultAsync(row =>
            row.UserProfileId == owner && row.LanguageCode == attempt.LanguageCode
            && row.ContextCode == attempt.ContextCode && row.CounterId == attempt.CounterId
            && row.System == attempt.System && row.Bucket == attempt.Bucket, cancellationToken);
        if (progress is null)
            db.NumberMasteryProgresses.Add(folded);
        else
        {
            var id = progress.Id;
            db.Entry(progress).CurrentValues.SetValues(folded);
            progress.Id = id;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The word a merged-away copy went into (following later merges), or null when
    /// <paramref name="wordId"/> was never merged away for this learner (migration AddSyncWordMerge).
    /// </summary>
    private static async Task<string?> KeeperOfMergedWordAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, string wordId, CancellationToken cancellationToken)
    {
        await using var select = new NpgsqlCommand(
            "SELECT \"KeeperId\" FROM \"SyncWordMerge\" WHERE \"MergedId\" = @id AND \"OwnerId\" = @owner",
            connection, transaction);
        select.Parameters.AddWithValue("id", wordId);
        select.Parameters.AddWithValue("owner", owner);
        return await select.ExecuteScalarAsync(cancellationToken) as string;
    }

    /// <summary>The fields with each word reference to a merged-away copy pointed at its keeper.</summary>
    private static async Task<JsonElement> FollowWordMergesAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, IReadOnlyList<DeviceSyncTables.Reference>? references,
        JsonElement fields, CancellationToken cancellationToken)
    {
        Dictionary<string, string>? moved = null;
        foreach (var reference in references ?? [])
        {
            if (reference.Table != "VocabularyWord" || !fields.TryGetProperty(reference.Column, out var value)
                || value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } word)
                continue;
            if (await KeeperOfMergedWordAsync(connection, transaction, owner, word, cancellationToken) is { } keeper)
                (moved ??= [])[reference.Column] = keeper;
        }
        if (moved is null)
            return fields;
        var node = System.Text.Json.Nodes.JsonNode.Parse(fields.GetRawText())!.AsObject();
        foreach (var (column, keeper) in moved)
            node[column] = keeper;
        return JsonSerializer.SerializeToElement(node);
    }

    /// <summary>The learner's own profile, merged field by field. It has no row time of its own.</summary>
    private static Task<Refusal?> UpdateProfileAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, SyncFieldsUpdate update, DateTime at, CancellationToken cancellationToken) =>
        update.Id != owner
            ? Task.FromResult<Refusal?>(new Refusal("A device edits only its learner's own profile."))
            : MergeFieldsAsync(connection, transaction, owner, "UserProfile", "Id", update, at,
                ProfileDeviceColumns.Contains, rowTime: null, cancellationToken);

    // Shared steps

    /// <summary>
    /// Sets a row's fields one by one. A field applies when the server's copy still holds the value
    /// the device last saw (<see cref="SyncFieldsUpdate.Base"/>: nobody else changed it), or when
    /// this edit is not older than the field's last change: the time a device last set it
    /// (<c>SyncFieldTime</c>), else the row's <paramref name="rowTime"/>, else (no time known) the
    /// edit applies. Refused when no field applies, so the device takes the server's copy.
    /// </summary>
    private static async Task<Refusal?> MergeFieldsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, string tableName, string ownerColumn, SyncFieldsUpdate update, DateTime at,
        Func<string, bool> deviceSets, string? rowTime, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(update.Id) || update.Fields.ValueKind != JsonValueKind.Object)
            return new Refusal("An edit needs the row's ID and its fields.");
        var types = await ColumnTypesAsync(connection, transaction, tableName, cancellationToken);
        JsonElement stored;
        DateTime? storedTime;
        await using (var select = new NpgsqlCommand(
            $"""
            SELECT t."{ownerColumn}", to_jsonb(t)::text, {(rowTime is null ? "NULL::timestamptz" : $"t.\"{rowTime}\"")},
                   EXISTS (SELECT 1 FROM "SyncHiddenRow" h WHERE h."TableName" = @table AND h."RowId" = t."Id")
            FROM "{tableName}" t WHERE t."Id" = @id FOR UPDATE
            """, connection, transaction))
        {
            select.Parameters.AddWithValue("id", update.Id);
            select.Parameters.AddWithValue("table", tableName);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                return new Refusal($"The server has no such {tableName} row.");
            if (reader.IsDBNull(0) || reader.GetString(0) != owner)
                return new Refusal("The row is another learner's.");
            if (reader.GetBoolean(3))
                return new Refusal($"The {tableName} row was deleted.");
            stored = Parse(reader.GetString(1));
            // The API reads timestamptz in Npgsql's legacy mode, as local times: Utc() turns them back.
            storedTime = reader.IsDBNull(2) ? null : Utc(reader.GetDateTime(2));
        }

        var fieldTimes = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        await using (var select = new NpgsqlCommand(
            """SELECT "ColumnName", "ChangedAt" FROM "SyncFieldTime" WHERE "TableName" = @table AND "RowId" = @id""",
            connection, transaction))
        {
            select.Parameters.AddWithValue("table", tableName);
            select.Parameters.AddWithValue("id", update.Id);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                fieldTimes[reader.GetString(0)] = Utc(reader.GetDateTime(1));
        }

        var sets = new List<string>();
        var applied = new List<string>();
        await using var write = new NpgsqlCommand { Connection = connection, Transaction = transaction };
        foreach (var field in update.Fields.EnumerateObject())
        {
            if (!types.TryGetValue(field.Name, out var type))
                return new Refusal($"{tableName} has no column {field.Name}.");
            if (!deviceSets(field.Name))
                return new Refusal($"{tableName}.{field.Name} is kept by the server; a device does not set it.");
            var unchangedSince = update.Base is { ValueKind: JsonValueKind.Object } seen
                && seen.TryGetProperty(field.Name, out var before)
                && stored.TryGetProperty(field.Name, out var now) && SameValue(before, now);
            var lastChange = fieldTimes.TryGetValue(field.Name, out var fieldTime) ? fieldTime : storedTime;
            if (!unchangedSince && lastChange is { } last && at < last)
                continue;
            var parameter = Parameter($"f{write.Parameters.Count}", type, field.Value);
            write.Parameters.Add(parameter);
            sets.Add($"\"{field.Name}\" = @{parameter.ParameterName}");
            applied.Add(field.Name);
        }
        if (applied.Count == 0)
            return new Refusal($"Every field of this edit was changed on the server after it; the later edits are kept.");

        if (rowTime is not null)
        {
            write.Parameters.Add(TimeParameter("rowtime", types[rowTime], at));
            sets.Add($"\"{rowTime}\" = GREATEST(\"{rowTime}\", @rowtime)");
        }
        write.Parameters.AddWithValue("id", update.Id);
        write.CommandText = $"UPDATE \"{tableName}\" SET {string.Join(", ", sets)} WHERE \"Id\" = @id";
        await write.ExecuteNonQueryAsync(cancellationToken);

        await ExecuteAsync(connection, transaction,
            """
            INSERT INTO "SyncFieldTime" AS f ("TableName", "RowId", "ColumnName", "ChangedAt")
            SELECT @table, @id, c, @at FROM unnest(@columns) AS c
            ON CONFLICT ("TableName", "RowId", "ColumnName") DO UPDATE SET "ChangedAt" = GREATEST(f."ChangedAt", excluded."ChangedAt")
            """, cancellationToken, ("table", tableName), ("id", update.Id), ("columns", applied.ToArray()),
            ("at", TimeParameter("at", "timestamp with time zone", at)));
        return null;
    }

    /// <summary>Two JSON values that mean the same stored value (a flag may come as 0 or 1).</summary>
    private static bool SameValue(JsonElement a, JsonElement b)
    {
        static bool? Flag(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when value.TryGetInt64(out var number) && number is 0 or 1 => number == 1,
            _ => null,
        };
        if (a.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return b.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
        if (a.ValueKind == JsonValueKind.String && b.ValueKind == JsonValueKind.String)
            return string.Equals(a.GetString(), b.GetString(), StringComparison.Ordinal);
        if (a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number)
            return a.TryGetDecimal(out var x) && b.TryGetDecimal(out var y) && x == y;
        return Flag(a) is { } p && Flag(b) is { } q && p == q;
    }

    /// <summary>
    /// A new row with the device's fields. The owner is the signed-in learner (a different one
    /// refuses the change), <paramref name="serverColumns"/> other than the ID are refused, and a
    /// creation or change time the device left out is the change's time.
    /// </summary>
    private static async Task<Refusal?> InsertRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string tableName, string ownerColumn, string owner, string id, JsonElement fields,
        IReadOnlyCollection<string> serverColumns, DateTime at, CancellationToken cancellationToken,
        IReadOnlyList<(string Column, object Value)>? serverValues = null)
    {
        var types = await ColumnTypesAsync(connection, transaction, tableName, cancellationToken);
        var names = new List<string> { "Id", ownerColumn };
        var values = new List<NpgsqlParameter> { new("p0", id), new("p1", owner) };
        foreach (var field in fields.EnumerateObject())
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
                return new Refusal($"{tableName} has no column {field.Name}.");
            if (serverColumns.Contains(field.Name) && field.Name is not ("CreatedAt" or "UpdatedAt"))
                return new Refusal($"{tableName}.{field.Name} is kept by the server; a device does not set it.");
            names.Add(field.Name);
            values.Add(Parameter($"p{values.Count}", type, field.Value));
        }
        foreach (var (column, value) in serverValues ?? [])
        {
            if (!names.Contains(column))
            {
                names.Add(column);
                values.Add(new NpgsqlParameter($"p{values.Count}", value));
            }
        }
        foreach (var time in new[] { "CreatedAt", "UpdatedAt" })
        {
            if (types.TryGetValue(time, out var type) && !names.Contains(time))
            {
                names.Add(time);
                values.Add(TimeParameter($"p{values.Count}", type, at));
            }
        }
        await using var insert = new NpgsqlCommand(
            $"INSERT INTO \"{tableName}\" ({string.Join(", ", names.Select(name => $"\"{name}\""))}) "
            + $"VALUES ({string.Join(", ", values.Select(value => "@" + value.ParameterName))})", connection, transaction);
        insert.Parameters.AddRange(values.ToArray());
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return null;
    }

    /// <summary>A row's owner and whether it is hidden, locked to the end of the change.</summary>
    private static async Task<(bool Exists, string? Owner, bool Hidden)> LockRowAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string tableName, string ownerColumn, string id, CancellationToken cancellationToken)
    {
        await using var select = new NpgsqlCommand(
            $"""
            SELECT t."{ownerColumn}",
                   EXISTS (SELECT 1 FROM "SyncHiddenRow" h WHERE h."TableName" = @table AND h."RowId" = t."Id")
            FROM "{tableName}" t WHERE t."Id" = @id FOR UPDATE
            """, connection, transaction);
        select.Parameters.AddWithValue("id", id);
        select.Parameters.AddWithValue("table", tableName);
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (true, reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetBoolean(1))
            : (false, null, false);
    }

    /// <summary>
    /// The row's reference columns point at the learner's own rows: a reference to another
    /// learner's row, or to none, refuses the change. Unless the learner deleted the row it points
    /// at, the refusal keeps the device's row (<see cref="Refusal.KeepDeviceRow"/>): the parent may
    /// not have reached the server yet, and whether another learner holds that ID is not told.
    /// </summary>
    private static async Task<Refusal?> ReferenceRefusalAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, IReadOnlyList<DeviceSyncTables.Reference>? references, JsonElement fields,
        CancellationToken cancellationToken)
    {
        foreach (var reference in references ?? [])
        {
            if (!fields.TryGetProperty(reference.Column, out var value) || value.ValueKind == JsonValueKind.Null)
                continue;
            if (value.ValueKind != JsonValueKind.String
                || !await OwnsAllAsync(connection, transaction, owner, reference.Table, [value.GetString()!],
                    cancellationToken))
                return new Refusal($"{reference.Column} does not name one of this learner's {reference.Table} rows.",
                    KeepDeviceRow: value.ValueKind == JsonValueKind.String
                        && !await DeletedByAsync(connection, transaction, owner, reference.Table, value.GetString()!,
                            cancellationToken));
        }
        return null;
    }

    /// <summary>Whether the newest deletion of the row (the deletion log, AddSyncDeletionLog) was this learner's.</summary>
    private static async Task<bool> DeletedByAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, string tableName, string id, CancellationToken cancellationToken)
    {
        await using var select = new NpgsqlCommand(
            """
            SELECT "OwnerId" FROM "SyncDeletion"
            WHERE "TableName" = @table AND "RowId" = @id ORDER BY "Id" DESC LIMIT 1
            """, connection, transaction);
        select.Parameters.AddWithValue("table", tableName);
        select.Parameters.AddWithValue("id", id);
        return await select.ExecuteScalarAsync(cancellationToken) is string deletedFor
            && string.Equals(deletedFor, owner, StringComparison.Ordinal);
    }

    private static async Task<bool> OwnsAllAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string owner, string tableName, IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var ownerColumn = DeviceSyncTables.Find(tableName)?.OwnerColumn
            ?? throw new InvalidOperationException($"{tableName} has no owner column.");
        var distinct = ids.Distinct(StringComparer.Ordinal).ToArray();
        await using var count = new NpgsqlCommand(
            $"SELECT COUNT(*) FROM \"{tableName}\" WHERE \"Id\" = ANY(@ids) AND \"{ownerColumn}\" = @owner",
            connection, transaction);
        count.Parameters.AddWithValue("ids", distinct);
        count.Parameters.AddWithValue("owner", owner);
        return (long)(await count.ExecuteScalarAsync(cancellationToken))! == distinct.Length;
    }

    private static async Task<HashSet<string>> HiddenAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string tableName, IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        await using var select = new NpgsqlCommand(
            """SELECT "RowId" FROM "SyncHiddenRow" WHERE "TableName" = @table AND "RowId" = ANY(@ids)""",
            connection, transaction);
        select.Parameters.AddWithValue("table", tableName);
        select.Parameters.AddWithValue("ids", ids.ToArray());
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            hidden.Add(reader.GetString(0));
        return hidden;
    }

    /// <summary>
    /// Hides rows (<c>SyncHiddenRow</c>): they and their history stay, but a pull sends them as
    /// removed. Rewriting each row's change time to itself records a change, so devices that hold
    /// it hear of it on their next pull.
    /// </summary>
    private static async Task HideAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string owner,
        DeviceSyncTables.Table table, IReadOnlyCollection<string> ids, DateTime at, CancellationToken cancellationToken)
    {
        var changedAt = table.Write?.ChangedAt ?? "UpdatedAt";
        await ExecuteAsync(connection, transaction,
            $"""
            INSERT INTO "SyncHiddenRow" ("TableName", "RowId", "OwnerId", "HiddenAt")
            SELECT @table, id, @owner, @at FROM unnest(@ids) AS id
            ON CONFLICT ("TableName", "RowId") DO NOTHING;
            UPDATE "{table.Name}" SET "{changedAt}" = "{changedAt}" WHERE "Id" = ANY(@ids) AND "{table.OwnerColumn}" = @owner;
            """, cancellationToken, ("table", table.Name), ("owner", owner), ("ids", ids.ToArray()),
            ("at", TimeParameter("at", "timestamp with time zone", at)));
    }

    /// <summary>Runs SQL with named values; a value that is already a parameter is used as it is.</summary>
    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql,
        CancellationToken cancellationToken, params (string Name, object Value)[] values)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in values)
            command.Parameters.Add(value is NpgsqlParameter parameter ? parameter : new NpgsqlParameter(name, value));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // The rows a refused change named, for the device to take in place of its copies.

    /// <summary>A refused change's rows: by ID, or every row of the owner matching some columns.</summary>
    /// <param name="Within">Rows whose <c>Column</c> names a row of <c>Table</c> whose <c>Of</c> is <c>Value</c>
    /// (a word's answers, through its progress).</param>
    private sealed record RowsTarget(DeviceSyncTables.Table Table, string? Id,
        IReadOnlyList<(string Column, string Value)>? Where = null,
        (string Column, string Table, string Of, string Value)? Within = null);

    private static List<RowsTarget>? TryReadRowsTargets(SyncPushedChange change, string owner)
    {
        static DeviceSyncTables.Table T(string name) => DeviceSyncTables.Find(name)!;
        static RowsTarget Word(string id) => new(T("VocabularyWord"), id);
        static RowsTarget Link(string resource, string word) =>
            new(T("ResourceVocabularyMapping"), SyncIds.ResourceLink(resource, word));
        static bool Ok(string? id) => !string.IsNullOrWhiteSpace(id);
        RowsTarget Decision(VocabularyDuplicateDecisionKind kind, string termKey, IEnumerable<string> copies) =>
            new(T("VocabularyDuplicateDecision"), SyncIds.VocabularyDuplicateDecision(owner, kind, termKey, copies));
        static IEnumerable<RowsTarget> MergedRows(string word) =>
        [
            Word(word),
            new(T("ResourceVocabularyMapping"), null, [("VocabularyWordId", word)]),
            new(T("ExampleSentence"), null, [("VocabularyWordId", word)]),
            new(T("DailyReviewWord"), null, [("VocabularyWordId", word)]),
            new(T("DailyReviewAnswer"), null, [("VocabularyWordId", word)]),
            new(T("MinimalPair"), null, [("VocabularyWordAId", word)]),
            new(T("MinimalPair"), null, [("VocabularyWordBId", word)]),
            new(T("MinimalPairAttempt"), null, Within: ("PairId", "MinimalPair", "VocabularyWordAId", word)),
            new(T("MinimalPairAttempt"), null, Within: ("PairId", "MinimalPair", "VocabularyWordBId", word)),
            new(T("PhraseConstituent"), null, [("PhraseWordId", word)]),
            new(T("PhraseConstituent"), null, [("ConstituentWordId", word)]),
            new(T("VocabularyProgress"), null, [("VocabularyWordId", word)]),
            new(T("VocabularyLearningContext"), null,
                Within: ("VocabularyProgressId", "VocabularyProgress", "VocabularyWordId", word)),
        ];
        try
        {
            switch (change.Kind)
            {
                case SyncChangeKinds.VocabularyCreate:
                {
                    var create = change.Data.Deserialize<SyncVocabularyCreate>(Json);
                    if (create is null || !Ok(create.Id))
                        return null;
                    return [Word(create.Id), .. (create.ResourceIds ?? []).Where(Ok).Select(r => Link(r, create.Id))];
                }
                case SyncChangeKinds.VocabularyUpdate:
                    return change.Data.Deserialize<SyncFieldsUpdate>(Json) is { Id: { Length: > 0 } updated }
                        ? [Word(updated)] : null;
                case SyncChangeKinds.VocabularyDelete:
                    // A refused delete gives the device back the word and what its delete removed or hid
                    // there: its resource links, minimal pairs, phrase parts, progress, sentences and Daily Review rows.
                    return change.Data.Deserialize<SyncVocabularyDelete>(Json) is { Id: { Length: > 0 } deleted }
                        ?
                        [
                            Word(deleted),
                            new RowsTarget(T("ResourceVocabularyMapping"), null, [("VocabularyWordId", deleted)]),
                            new RowsTarget(T("MinimalPair"), null, [("VocabularyWordAId", deleted)]),
                            new RowsTarget(T("MinimalPair"), null, [("VocabularyWordBId", deleted)]),
                            new RowsTarget(T("PhraseConstituent"), null, [("PhraseWordId", deleted)]),
                            new RowsTarget(T("PhraseConstituent"), null, [("ConstituentWordId", deleted)]),
                            new RowsTarget(T("VocabularyProgress"), null, [("VocabularyWordId", deleted)]),
                            new RowsTarget(T("ExampleSentence"), null, [("VocabularyWordId", deleted)]),
                            new RowsTarget(T("DailyReviewWord"), null, [("VocabularyWordId", deleted)]),
                            new RowsTarget(T("DailyReviewAnswer"), null, [("VocabularyWordId", deleted)]),
                        ]
                        : null;
                case SyncChangeKinds.VocabularyMerge:
                {
                    // A refused merge gives the device back every word it names and what the device's
                    // merge moved or removed for them: links, sentences, pairs and their answers,
                    // phrase parts, progress and its answers; and, for a recorded merge, its decision.
                    if (change.Data.Deserialize<SyncVocabularyMerge>(Json) is not { } merge)
                        return null;
                    var named = new[] { merge.KeeperId }.Concat(merge.MergedIds ?? []).Where(Ok)
                        .Distinct(StringComparer.Ordinal).ToList();
                    return
                    [
                        .. named.SelectMany(MergedRows),
                        .. merge.Decision is { TermKey: { Length: > 0 } mergedTerm } && named.Count > 1
                            ? [Decision(VocabularyDuplicateDecisionKind.Merged, mergedTerm, named)]
                            : Array.Empty<RowsTarget>(),
                    ];
                }
                case SyncChangeKinds.VocabularyKeepApart:
                {
                    // A refused Keep Apart gives the device back its copies (their meanings) and its decision.
                    if (change.Data.Deserialize<SyncVocabularyKeepApart>(Json) is not { } keepApart)
                        return null;
                    var copies = (keepApart.Copies ?? []).Select(copy => copy.Id).Where(Ok)
                        .Distinct(StringComparer.Ordinal).ToList();
                    return
                    [
                        .. copies.Select(Word),
                        .. keepApart.TermKey is { Length: > 0 } keptTerm && copies.Count > 1
                            ? [Decision(VocabularyDuplicateDecisionKind.KeptApart, keptTerm, copies)]
                            : Array.Empty<RowsTarget>(),
                    ];
                }
                case SyncChangeKinds.VocabularyUndoDecision:
                    // A refused Undo gives the device back the decision, and the words its undo changed or
                    // brought back with their links.
                    return change.Data.Deserialize<SyncVocabularyUndoDecision>(Json) is { DecisionId: { Length: > 0 } undone } undo
                        ?
                        [
                            new RowsTarget(T("VocabularyDuplicateDecision"), undone),
                            .. (undo.WordIds ?? []).Where(Ok).Distinct(StringComparer.Ordinal).SelectMany(word => new[]
                            {
                                Word(word),
                                new RowsTarget(T("ResourceVocabularyMapping"), null, [("VocabularyWordId", word)]),
                            }),
                        ]
                        : null;
                case SyncChangeKinds.VocabularyMark:
                    return change.Data.Deserialize<SyncVocabularyMark>(Json) is { } mark
                        ? [.. (mark.WordIds ?? []).Where(Ok).Select(word =>
                            new RowsTarget(T("VocabularyProgress"), null, [("VocabularyWordId", word)]))]
                        : null;
                case SyncChangeKinds.ResourceCreate:
                {
                    var create = change.Data.Deserialize<SyncResourceCreate>(Json);
                    if (create is null || !Ok(create.Id))
                        return null;
                    var words = (create.Words ?? []).Where(word => Ok(word.Id)).ToList();
                    return
                    [
                        new RowsTarget(T("LearningResource"), create.Id),
                        .. words.Select(word => Word(word.Id)),
                        .. words.Select(word => word.Id).Concat(create.LinkWordIds ?? []).Where(Ok)
                            .Select(word => Link(create.Id, word)),
                    ];
                }
                case SyncChangeKinds.ResourceDelete:
                    return change.Data.Deserialize<SyncResourceDelete>(Json) is { Id: { Length: > 0 } resource }
                        ?
                        [
                            new RowsTarget(T("LearningResource"), resource),
                            new RowsTarget(T("ResourceVocabularyMapping"), null, [("ResourceId", resource)]),
                        ]
                        : null;
                case SyncChangeKinds.ResourceLink:
                    return change.Data.Deserialize<SyncResourceLinks>(Json) is { ResourceId: { Length: > 0 } linked } links
                        ? [.. (links.WordIds ?? []).Where(Ok).Select(word => Link(linked, word))] : null;
                case SyncChangeKinds.ResourceUnlink:
                    return change.Data.Deserialize<SyncResourceLinks>(Json) is { ResourceId: { Length: > 0 } unlinked } unlinks
                        ? [.. (unlinks.WordIds ?? []).Where(Ok).Select(word => new RowsTarget(T("ResourceVocabularyMapping"),
                            null, [("ResourceId", unlinked), ("VocabularyWordId", word)]))]
                        : null;
                case SyncChangeKinds.PhraseSetParts:
                    return change.Data.Deserialize<SyncPhraseParts>(Json) is { PhraseWordId: { Length: > 0 } phrase }
                        ? [Word(phrase), new RowsTarget(T("PhraseConstituent"), null, [("PhraseWordId", phrase)])]
                        : null;
                case SyncChangeKinds.HistoryAdd:
                    return change.Data.Deserialize<SyncHistoryAdd>(Json) is { Id: { Length: > 0 } row } add
                        && DeviceSyncTables.Find(add.Table) is { } history
                        ? [new RowsTarget(history, row)] : null;
                case SyncChangeKinds.HistoryCorrect:
                    return change.Data.Deserialize<SyncHistoryCorrect>(Json) is { Id: { Length: > 0 } corrected } fix
                        && DeviceSyncTables.Find(fix.Table) is { } correctedTable
                        ? [new RowsTarget(correctedTable, corrected)] : null;
                case SyncChangeKinds.ProfileUpdate:
                    return change.Data.Deserialize<SyncFieldsUpdate>(Json) is { Id: { Length: > 0 } profile }
                        ? [new RowsTarget(T("UserProfile"), profile)] : null;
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
    /// The owner's copy of each target, as a pull would send it: a row by ID (a null row when
    /// the owner has none), or every matching row (none when there are none).
    /// </summary>
    private static async Task<List<SyncPulledRow>> CurrentRowsAsync(ApplicationDbContext db, string owner,
        IReadOnlyList<RowsTarget> targets, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync(cancellationToken);
        var rows = new List<SyncPulledRow>();
        foreach (var target in targets)
        {
            var table = target.Table;
            var json = await RowJsonAsync(connection, table.Name, cancellationToken);
            await using var select = new NpgsqlCommand { Connection = connection };
            var conditions = new List<string> { table.OwnerCondition };
            select.Parameters.AddWithValue("owner", owner);
            if (target.Id is { } id)
            {
                conditions.Add("t.\"Id\" = @id");
                select.Parameters.AddWithValue("id", id);
            }
            foreach (var (column, value) in target.Where ?? [])
            {
                var name = $"w{select.Parameters.Count}";
                conditions.Add($"t.\"{column}\" = @{name}");
                select.Parameters.AddWithValue(name, value);
            }
            if (target.Within is { } within)
            {
                var name = $"w{select.Parameters.Count}";
                conditions.Add($"t.\"{within.Column}\" IN (SELECT \"Id\" FROM \"{within.Table}\" WHERE \"{within.Of}\" = @{name})");
                select.Parameters.AddWithValue(name, within.Value);
            }
            select.CommandText = $"""
                SELECT t."Id", {json}::text FROM "{table.Name}" t
                WHERE {string.Join(" AND ", conditions)} ORDER BY t."Id"
                """;
            var found = false;
            await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    found = true;
                    rows.Add(new SyncPulledRow(table.Name, reader.GetString(0), Parse(reader.GetString(1))));
                }
            }
            if (!found && target.Id is { } missing)
                rows.Add(new SyncPulledRow(table.Name, missing, null));
        }
        return rows;
    }
}
