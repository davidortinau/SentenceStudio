using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Api.Sync.V2;

// A word in none of its learner's resources goes into My Words (docs/sync-contract.md, "My Words"),
// for a device from before the rule and for two devices that each took one of a word's last links.
public static partial class DeviceSyncEndpoints
{
    /// <summary>
    /// A resource deleted by a device, in the change's transaction: its words that are in no other
    /// resource go into My Words. My Words itself stays while it is some word's only resource.
    /// </summary>
    private static async Task<Refusal?> DeleteResourceAsync(ApplicationDbContext db, NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, string resourceId, DateTime at, CancellationToken cancellationToken)
    {
        var resource = await db.LearningResources.AsNoTracking()
            .Where(row => row.Id == resourceId && row.UserProfileId == owner)
            .Select(row => new { row.Language }).FirstOrDefaultAsync(cancellationToken);
        string[] words = resource is null ? [] : await db.ResourceVocabularyMappings.AsNoTracking()
            .Where(link => link.ResourceId == resourceId).Select(link => link.VocabularyWordId)
            .ToArrayAsync(cancellationToken);
        if (MyWords.Is(resourceId))
        {
            await MyWordsLinks.LockWordsAsync(db, owner, words, cancellationToken);
            if (await MyWordsLinks.OnlyIn(db, owner, resourceId).AnyAsync(cancellationToken))
                return new Refusal("My Words is the only resource of some of its words.");
        }
        if (await DeleteRowAsync(connection, transaction, owner, new SyncRowDelete("LearningResource", resourceId), at,
                cancellationToken) is { } refused)
            return refused;
        await MyWordsLinks.EnsureAsync(db, owner, words, resource?.Language, cancellationToken);
        return null;
    }

    /// <summary>
    /// A device's edit of a My Words list, whose language is fixed: one that names another language
    /// is applied without it, and its refusal brings the device the list as it stands.
    /// </summary>
    private static async Task<Refusal?> UpsertMyWordsAsync(ApplicationDbContext db, NpgsqlConnection connection,
        NpgsqlTransaction transaction, string owner, SyncRowUpsert upsert, DateTime at, CancellationToken cancellationToken)
    {
        var stored = await db.LearningResources.AsNoTracking()
            .Where(row => row.Id == upsert.Id && row.UserProfileId == owner).Select(row => new { row.Language })
            .FirstOrDefaultAsync(cancellationToken);
        var other = stored is not null && upsert.Fields.ValueKind == JsonValueKind.Object
            && upsert.Fields.TryGetProperty("Language", out var sent)
            && !(sent.ValueKind == JsonValueKind.String && sent.GetString() == stored.Language);
        if (other)
        {
            var fields = System.Text.Json.Nodes.JsonNode.Parse(upsert.Fields.GetRawText())!.AsObject();
            fields.Remove("Language");
            upsert = upsert with { Fields = JsonSerializer.SerializeToElement(fields) };
        }
        return await UpsertRowAsync(connection, transaction, owner, upsert, at, cancellationToken)
            ?? (other ? new Refusal("A My Words list keeps its language; the rest of the edit is kept.", KeepWrites: true) : null);
    }

    /// <summary>
    /// The <c>SyncFieldTime</c> column that marks a My Words link the server made for a word a push
    /// left in no resource, with the device's time of the change that left it so.
    /// </summary>
    private const string PlacedColumn = "PlacedByPush";

    /// <summary>
    /// How long after the change that left a word in no resource a link still counts as the rest of
    /// the same action, by the device's clock: an app from before the rule saves the words of an
    /// import first and links them at its end.
    /// </summary>
    private static readonly TimeSpan SameAction = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The learner's own link of words to a resource has arrived. A My Words link only the server
    /// made, because the push that brought the word ended before its link, goes again. A link to My
    /// Words itself is the learner's from now on.
    /// </summary>
    private static Task TakeBackPlacementsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string owner,
        string resourceId, IReadOnlyCollection<string> words, DateTime at, CancellationToken cancellationToken) =>
        words.Count == 0
            ? Task.CompletedTask
            : ExecuteAsync(connection, transaction,
                """
                WITH placed AS (
                    DELETE FROM "SyncFieldTime" f
                    USING "ResourceVocabularyMapping" m JOIN "LearningResource" r ON r."Id" = m."ResourceId"
                    WHERE f."TableName" = 'ResourceVocabularyMapping' AND f."ColumnName" = @column
                      AND f."RowId" = m."ResourceId" || '/' || m."VocabularyWordId"
                      AND m."VocabularyWordId" = ANY(@words) AND r."UserProfileId" = @owner
                    RETURNING m."Id", m."ResourceId", f."ChangedAt")
                DELETE FROM "ResourceVocabularyMapping" m USING placed p
                WHERE m."Id" = p."Id" AND p."ResourceId" <> @resource AND NOT @mine
                  AND abs(extract(epoch FROM p."ChangedAt" - @at)) <= @seconds
                """, cancellationToken, ("column", PlacedColumn), ("words", words.ToArray()), ("owner", owner),
                ("resource", resourceId), ("mine", MyWords.Is(resourceId)),
                ("seconds", SameAction.TotalSeconds), ("at", TimeParameter("at", "timestamp with time zone", at)));

    /// <summary>
    /// Runs once a push's changes are applied, not after each: a device may save a word and link it
    /// in two changes, and such a word belongs only where the learner put it. The words are read
    /// from the changes whatever their answer, so a push sent again after a failure here repeats it.
    /// The link can still come with the next push: <see cref="TakeBackPlacementsAsync"/>.
    /// </summary>
    private static async Task PutWordsInMyWordsAsync(ApplicationDbContext db, string owner,
        IReadOnlyList<SyncPushedChange> changes, CancellationToken cancellationToken)
    {
        var words = new List<(string Word, string? Leaving, DateTime At)>();
        foreach (var change in changes)
        {
            try
            {
                switch (change.Kind)
                {
                    case SyncChangeKinds.VocabularyCreate:
                        words.Add((Read<SyncVocabularyCreate>(change).Id, null, Utc(change.At)));
                        break;
                    case SyncChangeKinds.VocabularyUpdate
                        when Read<SyncFieldsUpdate>(change) is { Fields.ValueKind: JsonValueKind.Object } update
                            && update.Fields.TryGetProperty("Language", out _):
                        words.Add((update.Id, null, Utc(change.At)));
                        break;
                    case SyncChangeKinds.ResourceUnlink:
                        var links = Read<SyncResourceLinks>(change);
                        words.AddRange((links.WordIds ?? []).Select(word => (word, (string?)links.ResourceId, Utc(change.At))));
                        break;
                    // A word of the list may have been given another language on another device meanwhile.
                    case SyncChangeKinds.ResourceCreate
                        when Read<SyncResourceCreate>(change) is { LinkWordIds: { } joining } create && MyWords.Is(create.Id):
                        words.AddRange(joining.Select(word => (word, (string?)null, Utc(change.At))));
                        break;
                }
            }
            catch (JsonException)
            {
                // Refused as unreadable already.
            }
        }
        if (words.Count == 0)
            return;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // No link time is recorded: a device's own later or earlier change to the link is compared
            // with the learner's changes only.
            await using (var deviceSync = new NpgsqlCommand("SELECT set_config('sentencestudio.device_sync', 'on', true)",
                (NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction()))
                await deviceSync.ExecuteNonQueryAsync(cancellationToken);
            var left = words.Select(word => word.Leaving).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
            var languages = await db.LearningResources.AsNoTracking()
                .Where(resource => resource.UserProfileId == owner && left.Contains(resource.Id))
                .ToDictionaryAsync(resource => resource.Id, resource => resource.Language, cancellationToken);
            foreach (var group in words.GroupBy(word => word.Leaving is { } id ? languages.GetValueOrDefault(id) : null))
            {
                var placed = await MyWordsLinks.EnsureAsync(db, owner, group.Select(word => word.Word), group.Key, cancellationToken);
                foreach (var byTime in placed.GroupBy(link => group.Where(word => word.Word == link.WordId).Max(word => word.At)))
                    await ExecuteAsync((NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction(),
                        """
                        INSERT INTO "SyncFieldTime" ("TableName", "RowId", "ColumnName", "ChangedAt")
                        SELECT 'ResourceVocabularyMapping', k, @column, @at FROM unnest(@keys) AS k
                        ON CONFLICT ("TableName", "RowId", "ColumnName") DO UPDATE SET "ChangedAt" = excluded."ChangedAt"
                        """, cancellationToken, ("keys", byTime.Select(link => LinkKey(link.ListId, link.WordId)).ToArray()),
                        ("column", PlacedColumn), ("at", TimeParameter("at", "timestamp with time zone", byTime.Key)));
            }
            await transaction.CommitAsync(cancellationToken);
        });
        db.ChangeTracker.Clear();
    }
}
