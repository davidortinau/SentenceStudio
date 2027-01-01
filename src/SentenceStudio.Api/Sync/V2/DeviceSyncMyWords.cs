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
    /// Runs once a push's changes are applied, not after each: a device may save a word and link it
    /// in two changes, and such a word belongs only where the learner put it. The words are read
    /// from the changes whatever their answer, so a push sent again after a failure here repeats it.
    /// </summary>
    private static async Task PutWordsInMyWordsAsync(ApplicationDbContext db, string owner,
        IReadOnlyList<SyncPushedChange> changes, CancellationToken cancellationToken)
    {
        var words = new List<(string Word, string? Leaving)>();
        foreach (var change in changes)
        {
            try
            {
                switch (change.Kind)
                {
                    case SyncChangeKinds.VocabularyCreate:
                        words.Add((Read<SyncVocabularyCreate>(change).Id, null));
                        break;
                    case SyncChangeKinds.VocabularyUpdate
                        when Read<SyncFieldsUpdate>(change) is { Fields.ValueKind: JsonValueKind.Object } update
                            && update.Fields.TryGetProperty("Language", out _):
                        words.Add((update.Id, null));
                        break;
                    // The list may have been given another language on the server meanwhile.
                    case SyncChangeKinds.ResourceCreate
                        when Read<SyncResourceCreate>(change) is { LinkWordIds: { } joining } create && MyWords.Is(create.Id):
                        words.AddRange(joining.Select(word => (word, (string?)null)));
                        break;
                    case SyncChangeKinds.ResourceUnlink:
                        var links = Read<SyncResourceLinks>(change);
                        words.AddRange((links.WordIds ?? []).Select(word => (word, (string?)links.ResourceId)));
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
                await MyWordsLinks.EnsureAsync(db, owner, group.Select(word => word.Word), group.Key, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        db.ChangeTracker.Clear();
    }
}
