using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Sync.V2;

/// <summary>
/// The repairs a MAUI device runs on its own database at startup, run by the server for the
/// learner whose push changed words (docs/sync-contract.md, "Server repairs"). Devices on sync v2
/// never run them: they receive the repaired rows through their next pull, which in a sync round
/// follows the push.
/// </summary>
/// <remarks>
/// They run after the push's changes are committed, each in its own step: a repair that fails
/// leaves the device's changes applied, is logged, and runs again after the learner's next push
/// that changes words (and, for the backfills, at the API's next startup).
/// </remarks>
public sealed class DeviceSyncRepairs(
    VocabularyClassificationBackfillService backfill,
    SmartResourceService smartResources,
    ILogger<DeviceSyncRepairs> logger)
{
    /// <summary>Kinds after which the learner's smart lists are refilled.</summary>
    private static readonly HashSet<string> ListKinds = new(StringComparer.Ordinal)
    {
        SyncChangeKinds.VocabularyAttempt, SyncChangeKinds.VocabularyCreate, SyncChangeKinds.VocabularyUpdate,
        SyncChangeKinds.VocabularyDelete, SyncChangeKinds.VocabularyMerge, SyncChangeKinds.VocabularyMark,
        SyncChangeKinds.ResourceCreate, SyncChangeKinds.ProfileUpdate,
    };

    /// <summary>What one push changed that the repairs read.</summary>
    public sealed class Touched
    {
        /// <summary>Words created or edited: their classification and phrase parts.</summary>
        public HashSet<string> Words { get; } = new(StringComparer.Ordinal);

        /// <summary>Resources whose text or language was written: the words in them.</summary>
        public HashSet<string> Texts { get; } = new(StringComparer.Ordinal);

        /// <summary>Words created, or given another spelling or language: the texts they are in.</summary>
        public HashSet<string> Spellings { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether the learner's smart lists may now pick other words.</summary>
        public bool Lists { get; set; }

        public bool Any => Words.Count > 0 || Lists || Texts.Count > 0 || Spellings.Count > 0;

        /// <summary>Records an applied change.</summary>
        public void Add(SyncPushedChange change)
        {
            if (ListKinds.Contains(change.Kind))
                Lists = true;
            try
            {
                switch (change.Kind)
                {
                    case SyncChangeKinds.VocabularyCreate when Read<SyncVocabularyCreate>(change) is { Id.Length: > 0 } word:
                        Words.Add(word.Id);
                        Spellings.Add(word.Id);
                        break;
                    case SyncChangeKinds.VocabularyUpdate when Read<SyncFieldsUpdate>(change) is { Id.Length: > 0 } update:
                        Words.Add(update.Id);
                        if (Names(update.Fields, "TargetLanguageTerm", "Lemma", "Language"))
                            Spellings.Add(update.Id);
                        break;
                    case SyncChangeKinds.VocabularyMerge when Read<SyncVocabularyMerge>(change) is { KeeperId.Length: > 0 } merge:
                        Words.Add(merge.KeeperId);
                        break;
                    case SyncChangeKinds.VocabularyAttempt
                        when Read<SyncVocabularyAttempt>(change) is { VocabularyWordId.Length: > 0 } attempt:
                        // A phrase gets its parts once it is practised (the backfill's rule).
                        Words.Add(attempt.VocabularyWordId);
                        break;
                    case SyncChangeKinds.ResourceCreate when Read<SyncResourceCreate>(change) is { } resource:
                        foreach (var created in resource.Words ?? [])
                        {
                            if (string.IsNullOrEmpty(created.Id))
                                continue;
                            Words.Add(created.Id);
                            Spellings.Add(created.Id);
                        }
                        if (!string.IsNullOrEmpty(resource.Id) && Names(resource.Fields, "Transcript"))
                            Texts.Add(resource.Id);
                        break;
                    case SyncChangeKinds.RowUpsert
                        when Read<SyncRowUpsert>(change) is { Table: "LearningResource", Id.Length: > 0 } edited
                            && Names(edited.Fields, "Transcript", "Language"):
                        Texts.Add(edited.Id);
                        break;
                }
            }
            catch (JsonException)
            {
                // Applied changes were read once already; nothing to repair from one that is not.
            }
        }

        private static bool Names(JsonElement fields, params ReadOnlySpan<string> columns)
        {
            if (fields.ValueKind != JsonValueKind.Object)
                return false;
            foreach (var column in columns)
                if (fields.TryGetProperty(column, out _))
                    return true;
            return false;
        }

        private static T? Read<T>(SyncPushedChange change) where T : class =>
            change.Data.ValueKind == JsonValueKind.Object ? change.Data.Deserialize<T>(Json) : null;

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    }

    /// <summary>Runs the repairs for <paramref name="owner"/> after a push changed <paramref name="touched"/>.</summary>
    public async Task RunAsync(ApplicationDbContext db, string owner, Touched touched,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (!touched.Any)
            return;

        if (touched.Words.Count > 0)
        {
            await Step("classification", async () =>
            {
                await backfill.ClassifyOwnerWordsAsync(db, owner, cancellationToken);
                var phrases = await PhrasesWithoutPartsAsync(db, owner, touched.Words, cancellationToken);
                if (phrases.Count > 0)
                    await backfill.AddOwnerPhrasePartsAsync(db, owner, phrases, cancellationToken);
            });
        }

        if (touched.Texts.Count > 0 || touched.Spellings.Count > 0)
        {
            await Step("word places", async () =>
            {
                await WordPlaceLinks.LinkTextsAsync(db, owner, touched.Texts, cancellationToken);
                await WordPlaceLinks.LinkWordsAsync(db, owner, touched.Spellings, cancellationToken);
            });
        }

        if (touched.Lists)
        {
            await Step("smart lists", async () =>
            {
                var hidden = await HiddenWordsAsync(db, owner, cancellationToken);
                await smartResources.RefreshAllSmartResourcesAsync(owner, excludedWordIds: hidden);
            });
        }

        async Task Step(string name, Func<Task> run)
        {
            try
            {
                db.ChangeTracker.Clear();
                await run();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The push's changes are committed already and stand; this repair runs again
                // after the learner's next push that changes words.
                logger.LogError(ex, "Device sync: the {Repair} repair failed after a push", name);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// The touched words that are the owner's phrases or sentences, have no parts yet and are not
    /// hidden: one query, so a push of quiz answers costs nothing more when none qualify.
    /// </summary>
    private static async Task<List<string>> PhrasesWithoutPartsAsync(ApplicationDbContext db, string owner,
        IReadOnlyCollection<string> words, CancellationToken cancellationToken)
    {
        var ids = words.ToArray();
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT w."Id" FROM "VocabularyWord" w
            WHERE w."Id" = ANY(@ids) AND w."UserProfileId" = @owner
              AND w."LexicalUnitType" IN (@phrase, @sentence)
              AND NOT EXISTS (SELECT 1 FROM "PhraseConstituent" p WHERE p."PhraseWordId" = w."Id")
              AND NOT EXISTS (SELECT 1 FROM "SyncHiddenRow" h
                              WHERE h."TableName" = 'VocabularyWord' AND h."RowId" = w."Id")
            """, connection);
        command.Parameters.AddWithValue("ids", ids);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("phrase", (int)LexicalUnitType.Phrase);
        command.Parameters.AddWithValue("sentence", (int)LexicalUnitType.Sentence);
        var found = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            found.Add(reader.GetString(0));
        return found;
    }

    /// <summary>The owner's words a device deleted: kept for their history, never in a list.</summary>
    internal static async Task<IReadOnlySet<string>> HiddenWordsAsync(ApplicationDbContext db, string owner,
        CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await db.Database.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT "RowId" FROM "SyncHiddenRow"
            WHERE "TableName" = 'VocabularyWord' AND "OwnerId" = @owner
            """, connection);
        command.Parameters.AddWithValue("owner", owner);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            hidden.Add(reader.GetString(0));
        return hidden;
    }
}
