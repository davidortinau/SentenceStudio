using Microsoft.EntityFrameworkCore;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// <see cref="MyWords"/> through EF Core, in the caller's open transaction and after the caller
/// saved its own changes. Every read and write is the given owner's.
/// </summary>
public static class MyWordsLinks
{
    /// <summary>
    /// Puts each of the owner's words among <paramref name="wordIds"/> that is in none of their
    /// resources into My Words, made when needed. <paramref name="leavingLanguage"/> is the
    /// language of the resource the words are leaving, for a word without one. Returns the links made.
    /// </summary>
    public static async Task<IReadOnlyList<(string ListId, string WordId)>> EnsureAsync(ApplicationDbContext db,
        string owner, IEnumerable<string> wordIds, string? leavingLanguage, CancellationToken cancellationToken,
        string? relabelledList = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var ids = wordIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            return [];
        await LockWordsAsync(db, owner, ids, cancellationToken);
        var words = (await db.VocabularyWords.AsNoTracking().OwnedBy(owner).Where(word => ids.Contains(word.Id))
                .Select(word => new { word.Id, word.Language }).ToListAsync(cancellationToken))
            .Select(word => new MyWords.Word(word.Id, word.Language)).ToList();
        var links = (await db.ResourceVocabularyMappings.AsNoTracking()
                .Where(link => ids.Contains(link.VocabularyWordId))
                .Join(db.LearningResources.Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource),
                    link => link.ResourceId, resource => resource.Id,
                    (link, resource) => new { link.VocabularyWordId, resource.Id, resource.Language })
                .Distinct().ToListAsync(cancellationToken))
            .Select(link => new MyWords.Link(link.VocabularyWordId, link.Id, link.Language)).ToList();
        var changes = MyWords.Plan(words, links, leavingLanguage,
            await TargetLanguageQueries.ForOwnerAsync(db, owner, cancellationToken), relabelledList);
        var placed = new List<(string ListId, string WordId)>();
        foreach (var (language, joining) in changes.Join)
        {
            var list = await ListAsync(db, owner, language, cancellationToken);
            foreach (var wordId in joining)
            {
                var linkId = SyncIds.ResourceLink(list, wordId);
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId")
                    VALUES ({linkId}, {list}, {wordId}) ON CONFLICT ("Id") DO NOTHING
                    """, cancellationToken);
                placed.Add((list, wordId));
            }
        }
        foreach (var link in changes.Leave)
            await db.ResourceVocabularyMappings
                .Where(row => row.ResourceId == link.ResourceId && row.VocabularyWordId == link.WordId)
                .ExecuteDeleteAsync(cancellationToken);
        return placed;
    }

    /// <summary>
    /// After the owner's resource was saved with <paramref name="language"/>: a My Words list given
    /// another language keeps only the words that belong in it now.
    /// </summary>
    public static async Task RelabelledAsync(ApplicationDbContext db, string owner, string resourceId, string? oldLanguage,
        string? language, CancellationToken cancellationToken)
    {
        if (!MyWords.Is(resourceId) || MyWords.SameLanguage(oldLanguage, language))
            return;
        var words = await db.ResourceVocabularyMappings.AsNoTracking().Where(link => link.ResourceId == resourceId)
            .Select(link => link.VocabularyWordId).ToListAsync(cancellationToken);
        await EnsureAsync(db, owner, words, oldLanguage, cancellationToken, resourceId);
    }

    /// <summary>The owner's words in this resource and in no other (smart lists do not count).</summary>
    public static IQueryable<VocabularyWord> OnlyIn(ApplicationDbContext db, string owner, string resourceId)
    {
        var resources = db.LearningResources.Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource);
        return db.VocabularyWords.AsNoTracking().OwnedBy(owner)
            .Where(word => db.ResourceVocabularyMappings.Any(link => link.VocabularyWordId == word.Id
                    && link.ResourceId == resourceId && resources.Any(resource => resource.Id == link.ResourceId))
                && !db.ResourceVocabularyMappings.Any(link => link.VocabularyWordId == word.Id
                    && link.ResourceId != resourceId && resources.Any(resource => resource.Id == link.ResourceId)));
    }

    /// <summary>
    /// Makes writers that check the same words take turns, so two that each remove one of a word's
    /// last two links do not both see the other's. NO KEY: a new link's foreign key does not wait.
    /// </summary>
    public static async Task LockWordsAsync(ApplicationDbContext db, string owner, IReadOnlyCollection<string> wordIds,
        CancellationToken cancellationToken)
    {
        if (!HiddenRows.IsNpgsql(db.Database.ProviderName))
            return;
        var ids = wordIds.ToArray();
        await db.Database.ExecuteSqlAsync($"""
            SELECT 1 FROM "VocabularyWord" WHERE "Id" = ANY({ids}) AND "UserProfileId" = {owner}
            ORDER BY "Id" FOR NO KEY UPDATE
            """, cancellationToken);
    }

    /// <summary>The ID of the owner's My Words list in the language, made when there is none.</summary>
    private static async Task<string> ListAsync(ApplicationDbContext db, string owner, string language,
        CancellationToken cancellationToken)
    {
        for (var number = 0; ; number++)
        {
            var id = SyncIds.MyWords(owner, language, number);
            var stored = await db.LearningResources.AsNoTracking().Where(resource => resource.Id == id)
                .Select(resource => new { resource.Language }).FirstOrDefaultAsync(cancellationToken);
            if (stored is null)
            {
                // Another writer may make the same list at this moment: whichever row stands is the list.
                var list = MyWords.NewList(id, owner, language, DateTime.UtcNow);
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "LearningResource" ("Id", "UserProfileId", "Title", "Tags", "MediaType", "Language",
                        "IsSmartResource", "CreatedAt", "UpdatedAt")
                    VALUES ({list.Id}, {owner}, {list.Title}, {list.Tags}, {list.MediaType}, {list.Language},
                        {false}, {list.CreatedAt}, {list.UpdatedAt})
                    ON CONFLICT ("Id") DO NOTHING
                    """, cancellationToken);
                return id;
            }
            // The learner gave that list another language: the next one is this language's.
            if (MyWords.SameLanguage(stored.Language, language))
                return id;
        }
    }
}
