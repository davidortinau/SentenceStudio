using Microsoft.EntityFrameworkCore;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// A word or minimal pair its learner deleted: hidden, not erased, so its answers and progress stay
/// (docs/sync-contract.md, "Hidden, not erased"). The table is PostgreSQL's alone (migration
/// AddSyncHiddenRowAndFieldTime, raw SQL); the model maps it only on PostgreSQL and never creates it.
/// </summary>
public sealed class SyncHiddenRow
{
    public string TableName { get; set; } = string.Empty;

    public string RowId { get; set; } = string.Empty;

    public string OwnerId { get; set; } = string.Empty;

    public DateTime HiddenAt { get; set; }
}

/// <summary>
/// The one rule for hidden rows on the server's EF model: every query of words, minimal pairs,
/// word progress and example sentences leaves out the rows a learner hid (a named query filter,
/// <see cref="Filter"/>), so the web, Sam, plans and the API never show them. Hiding and making a
/// pair again go through here too, so the web and the device sync hide the same way. On SQLite
/// (tests, the DEBUG migration check) there is no hidden-row table: nothing is filtered and a
/// delete erases, as before.
/// </summary>
public static class HiddenRows
{
    /// <summary>The query filter's name, for the few reads that must see hidden rows (history scoring).</summary>
    public const string Filter = "HiddenRows";

    public const string WordTable = "VocabularyWord";

    public const string PairTable = "MinimalPair";

    /// <summary>Whether this database keeps hidden rows (PostgreSQL).</summary>
    public static bool Supported(ApplicationDbContext db) => IsNpgsql(db.Database.ProviderName);

    internal static bool IsNpgsql(string? providerName) =>
        providerName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Hides the owner's word in the caller's transaction, as a device's <c>vocabulary.delete</c>
    /// does: its links to the owner's resources and its phrase parts go, its minimal pairs are
    /// hidden with it, and the word, its progress and its sentences are marked changed so a
    /// device that holds them is sent them as removed. The caller checked that the word is the
    /// owner's. PostgreSQL only.
    /// </summary>
    public static async Task HideWordAsync(ApplicationDbContext db, string owner, string wordId, DateTime at,
        CancellationToken ct)
    {
        RequireSupported(db);
        await db.Database.ExecuteSqlAsync($"""
            DELETE FROM "ResourceVocabularyMapping" m
            WHERE m."VocabularyWordId" = {wordId}
              AND EXISTS (SELECT 1 FROM "LearningResource" r WHERE r."Id" = m."ResourceId" AND r."UserProfileId" = {owner})
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            DELETE FROM "PhraseConstituent" p
            WHERE p."PhraseWordId" = {wordId}
               OR (p."ConstituentWordId" = {wordId} AND EXISTS (SELECT 1 FROM "VocabularyWord" w
                   WHERE w."Id" = p."PhraseWordId" AND w."UserProfileId" = {owner}))
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SyncHiddenRow" ("TableName", "RowId", "OwnerId", "HiddenAt")
            SELECT {PairTable}, "Id", {owner}, {Utc(at)} FROM "MinimalPair"
            WHERE "UserId" = {owner} AND {wordId} IN ("VocabularyWordAId", "VocabularyWordBId")
            ON CONFLICT ("TableName", "RowId") DO NOTHING
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SyncHiddenRow" ("TableName", "RowId", "OwnerId", "HiddenAt")
            VALUES ({WordTable}, {wordId}, {owner}, {Utc(at)})
            ON CONFLICT ("TableName", "RowId") DO NOTHING
            """, ct);
        // Writing a row's time to itself records a change (the sync change-log triggers), so a
        // pull sends each of these as removed to the devices that hold them.
        await db.Database.ExecuteSqlAsync($"""
            UPDATE "MinimalPair" SET "UpdatedAt" = "UpdatedAt"
            WHERE "UserId" = {owner} AND {wordId} IN ("VocabularyWordAId", "VocabularyWordBId")
            """, ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "VocabularyWord" SET "UpdatedAt" = "UpdatedAt" WHERE "Id" = {wordId} AND "UserProfileId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "VocabularyProgress" SET "UpdatedAt" = "UpdatedAt" WHERE "VocabularyWordId" = {wordId} AND "UserId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "ExampleSentence" SET "UpdatedAt" = "UpdatedAt" WHERE "VocabularyWordId" = {wordId} AND "UserProfileId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "DailyReviewWord" SET "UpdatedAt" = "UpdatedAt" WHERE "VocabularyWordId" = {wordId} AND "UserProfileId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "DailyReviewAnswer" SET "AnsweredAt" = "AnsweredAt" WHERE "VocabularyWordId" = {wordId} AND "UserProfileId" = {owner}""", ct);
    }

    /// <summary>
    /// Hides the owner's minimal pair in the caller's transaction: it and its answers stay, and a
    /// device that holds it is sent it as removed. PostgreSQL only.
    /// </summary>
    public static async Task HidePairAsync(ApplicationDbContext db, string owner, string pairId, DateTime at,
        CancellationToken ct)
    {
        RequireSupported(db);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "SyncHiddenRow" ("TableName", "RowId", "OwnerId", "HiddenAt")
            SELECT {PairTable}, "Id", {owner}, {Utc(at)} FROM "MinimalPair" WHERE "Id" = {pairId} AND "UserId" = {owner}
            ON CONFLICT ("TableName", "RowId") DO NOTHING
            """, ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "MinimalPair" SET "UpdatedAt" = "UpdatedAt" WHERE "Id" = {pairId} AND "UserId" = {owner}""", ct);
    }

    /// <summary>
    /// Whether the owner hid this row. False where hidden rows are not kept. Reads past the filter.
    /// </summary>
    public static Task<bool> IsHiddenAsync(ApplicationDbContext db, string owner, string table, string rowId,
        CancellationToken ct) =>
        Supported(db)
            ? db.Set<SyncHiddenRow>().AsNoTracking().AnyAsync(h => h.TableName == table && h.RowId == rowId
                && h.OwnerId == owner, ct)
            : Task.FromResult(false);

    /// <summary>
    /// A minimal pair the owner hid and now makes again (a pair's ID is the same for the same two
    /// words): it shows again, with its answers, as a device's pair made again after its delete
    /// does. Returns the pair, tracked; null when the owner has no such hidden pair.
    /// </summary>
    public static async Task<MinimalPair?> MakePairAgainAsync(ApplicationDbContext db, string owner, string pairId,
        string? contrastLabel, CancellationToken ct)
    {
        if (!await IsHiddenAsync(db, owner, PairTable, pairId, ct))
            return null;
        var pair = await db.MinimalPairs.IgnoreQueryFilters([Filter])
            .SingleOrDefaultAsync(row => row.Id == pairId && row.UserId == owner, ct);
        if (pair is null)
            return null;
        await db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "SyncHiddenRow" WHERE "TableName" = {PairTable} AND "RowId" = {pairId} AND "OwnerId" = {owner}""", ct);
        var now = DateTime.UtcNow;
        pair.ContrastLabel = contrastLabel;
        pair.CreatedAt = now;
        pair.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return pair;
    }

    /// <summary>The owner's hidden words of a language and when each was hidden, by the word's own language: a hidden word is in no resource.</summary>
    public static async Task<List<(string Id, string? Term, string? Meaning, DateTime HiddenAt)>> HiddenWordsInAsync(ApplicationDbContext db,
        string owner, string language, CancellationToken ct)
    {
        RequireSupported(db);
        var key = language.Trim().ToLowerInvariant();
        var words = await db.VocabularyWords.IgnoreQueryFilters([Filter]).AsNoTracking()
            .Where(word => word.UserProfileId == owner && word.Language != null && word.Language.Trim().ToLower() == key)
            .Join(db.Set<SyncHiddenRow>().Where(h => h.TableName == WordTable && h.OwnerId == owner), word => word.Id, h => h.RowId,
                (word, h) => new { word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm, h.HiddenAt }).ToListAsync(ct);
        return words.Select(word => (word.Id, word.TargetLanguageTerm, (string?)word.NativeLanguageTerm, Utc(word.HiddenAt))).ToList();
    }

    /// <summary>
    /// The owner's hidden word is theirs again, with its answers and progress, in the caller's transaction. It
    /// counts as changed at <paramref name="at"/>, so a delete made before that on another device does not
    /// hide it again. Its links and minimal pairs stay gone. PostgreSQL only.
    /// </summary>
    public static async Task ShowWordAgainAsync(ApplicationDbContext db, string owner, string wordId, DateTime at, CancellationToken ct)
    {
        RequireSupported(db);
        await db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "SyncHiddenRow" WHERE "TableName" = {WordTable} AND "RowId" = {wordId} AND "OwnerId" = {owner}""", ct);
        await db.VocabularyWords.Where(word => word.Id == wordId && word.UserProfileId == owner)
            .ExecuteUpdateAsync(set => set.SetProperty(word => word.UpdatedAt, Utc(at)), ct);
        // As when it was hidden: a row's time written to itself tells the devices to fetch it.
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "VocabularyProgress" SET "UpdatedAt" = "UpdatedAt" WHERE "VocabularyWordId" = {wordId} AND "UserId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "ExampleSentence" SET "UpdatedAt" = "UpdatedAt" WHERE "VocabularyWordId" = {wordId} AND "UserProfileId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "DailyReviewWord" SET "UpdatedAt" = "UpdatedAt" WHERE "VocabularyWordId" = {wordId} AND "UserProfileId" = {owner}""", ct);
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "DailyReviewAnswer" SET "AnsweredAt" = "AnsweredAt" WHERE "VocabularyWordId" = {wordId} AND "UserProfileId" = {owner}""", ct);
    }

    private static DateTime Utc(DateTime at) => at.Kind switch
    {
        DateTimeKind.Utc => at,
        DateTimeKind.Local => at.ToUniversalTime(),
        _ => DateTime.SpecifyKind(at, DateTimeKind.Utc),
    };

    private static void RequireSupported(ApplicationDbContext db)
    {
        if (!Supported(db))
            throw new NotSupportedException("Hidden rows are kept only on the server's PostgreSQL database.");
    }
}
