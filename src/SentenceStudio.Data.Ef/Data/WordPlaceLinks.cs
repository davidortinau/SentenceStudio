using Microsoft.EntityFrameworkCore;
using SentenceStudio.Services;
using SentenceStudio.Services.WordPlaces;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// Links a learner's own words to the learner's texts that hold them (docs/word-places.md): when a text comes in or
/// changes, and when a word does. The finder (<see cref="WordPlaceFinder"/>) decides what is in a text.
/// Links are only added. A smart list and My Words are never linked here, nor is a word that was
/// taken out of the resource by hand.
/// </summary>
/// <remarks>
/// On the server's PostgreSQL database alone: a device takes the links with its pull. Each text is one
/// transaction of its own, so a stop leaves whole texts done.
/// </remarks>
public static class WordPlaceLinks
{
    /// <summary>How much text one save or push reads; what is over it is left to the pass over all texts.</summary>
    public const int CharactersPerRequest = 2_000_000;

    /// <summary>Marks a text whose words were looked for: <c>SyncFieldTime</c>, row the resource's ID.</summary>
    internal const string ReadColumn = "WordPlaces";

    private const int TextsPerRead = 20;

    /// <param name="Texts">Texts read.</param>
    /// <param name="Links">Links made, or that would be made.</param>
    /// <param name="Finished">False when the limit stopped it before the last text.</param>
    public readonly record struct Result(int Texts, int Links, bool Finished)
    {
        public static Result operator +(Result one, Result other) =>
            new(one.Texts + other.Texts, one.Links + other.Links, one.Finished && other.Finished);
    }

    private static Result Nothing => new(0, 0, true);

    /// <summary>Links the owner's words found in these texts of theirs.</summary>
    public static Task<Result> LinkTextsAsync(ApplicationDbContext db, string owner, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (resourceIds.Count == 0 || !HiddenRows.Supported(db))
            return Task.FromResult(Nothing);
        var ids = resourceIds.Distinct(StringComparer.Ordinal).ToArray();
        return RunAsync(db, owner, Texts(db, owner).Where(resource => ids.Contains(resource.Id)), null,
            new Limits(CharactersPerRequest), cancellationToken);
    }

    /// <summary>Links these words of the owner to their texts that hold them, newest text first.</summary>
    public static async Task<Result> LinkWordsAsync(ApplicationDbContext db, string owner, IReadOnlyCollection<string> wordIds,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (wordIds.Count == 0 || !HiddenRows.Supported(db))
            return Nothing;
        var ids = wordIds.ToHashSet(StringComparer.Ordinal);
        var wanted = ids.ToArray();
        var languages = await db.VocabularyWords.AsNoTracking().OwnedBy(owner).Where(word => wanted.Contains(word.Id))
            .Select(word => word.Language).Distinct().ToListAsync(cancellationToken);
        var texts = Texts(db, owner);
        // A word without a language has that of a resource it is in, so any text may be in it.
        if (languages.TrueForAll(language => TargetLanguageScope.Normalize(language) is not null))
        {
            var keys = languages.Select(language => language!.Trim().ToLowerInvariant()).ToArray();
            texts = texts.Where(resource => keys.Contains(resource.Language!.Trim().ToLower()));
        }
        return await RunAsync(db, owner, texts, ids, new Limits(CharactersPerRequest), cancellationToken);
    }

    /// <summary>What a run may read, and whether it writes.</summary>
    internal sealed class Limits(int characters)
    {
        public int Characters { get; set; } = characters;

        /// <summary>Counts the links without making them.</summary>
        public bool CountOnly { get; init; }

        /// <summary>Called before each write: a startup pass checks that it still holds the lock.</summary>
        public Action? BeforeWrite { get; init; }
    }

    /// <summary>The owner's resources with a text and a language, other than the smart lists and My Words.</summary>
    internal static IQueryable<LearningResource> Texts(ApplicationDbContext db, string owner) =>
        db.LearningResources.AsNoTracking().Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource
            && !resource.Id.StartsWith(SyncIds.MyWordsPrefix)
            && resource.Transcript != null && resource.Transcript != ""
            && resource.Language != null && resource.Language.Trim() != "");

    internal static async Task<Result> RunAsync(ApplicationDbContext db, string owner, IQueryable<LearningResource> texts,
        IReadOnlySet<string>? onlyWords, Limits limits, CancellationToken cancellationToken)
    {
        // The texts themselves are read a few at a time; the finder of a language is kept between them.
        var waiting = await texts.OrderByDescending(resource => resource.CreatedAt).ThenBy(resource => resource.Id)
            .Select(resource => new { resource.Id, Length = resource.Transcript!.Length }).ToListAsync(cancellationToken);
        var finders = new Dictionary<string, WordPlaceFinder>(StringComparer.OrdinalIgnoreCase);
        var result = Nothing;
        foreach (var page in waiting.Chunk(TextsPerRead))
        {
            var ids = new List<string>();
            foreach (var text in page)
            {
                if (limits.Characters < text.Length)
                    continue;
                limits.Characters -= text.Length;
                ids.Add(text.Id);
            }
            if (ids.Count < page.Length)
                result = result with { Finished = false };
            if (ids.Count == 0)
                continue;
            var read = await db.LearningResources.AsNoTracking().Where(resource => ids.Contains(resource.Id))
                .Select(resource => new { resource.Id, resource.Language, resource.Transcript }).ToListAsync(cancellationToken);
            foreach (var text in read)
            {
                if (TargetLanguageScope.Normalize(text.Language) is not { } language)
                    continue;
                if (!finders.TryGetValue(language, out var finder))
                    finders[language] = finder = await FinderAsync(db, owner, language, cancellationToken);
                var words = finder.Find(text.Transcript).Select(place => place.WordId)
                    .Where(word => onlyWords is null || onlyWords.Contains(word)).ToArray();
                limits.BeforeWrite?.Invoke();
                result += new Result(1, limits.CountOnly
                    ? await CountNewAsync(db, owner, text.Id, words, cancellationToken)
                    : await LinkAsync(db, owner, text.Id, words, wholeText: onlyWords is null, cancellationToken), true);
            }
        }
        return result;
    }

    /// <summary>
    /// A finder of all the owner's words in the language, also when only some are looked for: which word a
    /// form is depends on the others.
    /// </summary>
    private static async Task<WordPlaceFinder> FinderAsync(ApplicationDbContext db, string owner, string language,
        CancellationToken cancellationToken)
    {
        var words = await db.VocabularyWords.AsNoTracking().OwnedBy(owner).InLanguage(language)
            .Select(word => new { word.Id, word.TargetLanguageTerm, word.Lemma, word.PartOfSpeech, word.NativeLanguageTerm })
            .ToListAsync(cancellationToken);
        return WordPlaceFinder.For(words.Select(word => new WordToFind(word.Id, word.TargetLanguageTerm, word.Lemma,
            word.PartOfSpeech, word.NativeLanguageTerm)), language);
    }

    private static async Task<int> LinkAsync(ApplicationDbContext db, string owner, string resourceId, string[] words,
        bool wholeText, CancellationToken cancellationToken)
    {
        if (words.Length == 0 && !wholeText)
            return 0;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // No link time is recorded: it is kept for the learner's own links and unlinks.
            await db.Database.ExecuteSqlAsync($"SELECT set_config('sentencestudio.device_sync', 'on', true)", cancellationToken);
            // Links have no unique key: everyone who adds one to a resource takes turns on its row.
            await db.Database.ExecuteSqlAsync($"""
                SELECT 1 FROM "LearningResource" WHERE "Id" = {resourceId} AND "UserProfileId" = {owner} FOR NO KEY UPDATE
                """, cancellationToken);
            var ids = words.Select(word => SyncIds.ResourceLink(resourceId, word)).ToArray();
            var made = words.Length == 0 ? 0 : await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId")
                SELECT x.id, r."Id", w."Id" FROM unnest({ids}, {words}) AS x(id, word)
                JOIN "LearningResource" r ON r."Id" = {resourceId} AND r."UserProfileId" = {owner} AND NOT r."IsSmartResource"
                JOIN "VocabularyWord" w ON w."Id" = x.word AND w."UserProfileId" = {owner}
                WHERE NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m WHERE m."ResourceId" = r."Id" AND m."VocabularyWordId" = w."Id")
                  AND NOT EXISTS (SELECT 1 FROM "SyncFieldTime" f WHERE f."TableName" = 'ResourceVocabularyMapping'
                      AND f."RowId" = r."Id" || '/' || w."Id" AND f."ColumnName" = 'Linked')
                  AND NOT EXISTS (SELECT 1 FROM "SyncHiddenRow" h WHERE h."TableName" = 'VocabularyWord' AND h."RowId" = w."Id")
                ON CONFLICT ("Id") DO NOTHING
                """, cancellationToken);
            if (wholeText)
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "SyncFieldTime" ("TableName", "RowId", "ColumnName", "ChangedAt")
                    SELECT 'LearningResource', "Id", {ReadColumn}, now() FROM "LearningResource" WHERE "Id" = {resourceId} AND "UserProfileId" = {owner}
                    ON CONFLICT ("TableName", "RowId", "ColumnName") DO UPDATE SET "ChangedAt" = excluded."ChangedAt"
                    """, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return made;
        });
    }

    /// <summary>Whether the learner made one of the word's links to these resources: such a link has its time.</summary>
    public static Task<bool> AnyMadeByLearnerAsync(ApplicationDbContext db, string wordId, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken)
    {
        var links = resourceIds.Select(resource => resource + "/" + wordId).ToArray();
        return db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM "SyncFieldTime" WHERE "TableName" = 'ResourceVocabularyMapping'
                AND "ColumnName" = 'Linked' AND "RowId" = ANY({links})) AS "Value"
            """).SingleAsync(cancellationToken);
    }

    private static async Task<int> CountNewAsync(ApplicationDbContext db, string owner, string resourceId, string[] words,
        CancellationToken cancellationToken) => words.Length == 0 ? 0 : await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM "VocabularyWord" w
            WHERE w."Id" = ANY({words}) AND w."UserProfileId" = {owner}
              AND NOT EXISTS (SELECT 1 FROM "ResourceVocabularyMapping" m WHERE m."ResourceId" = {resourceId} AND m."VocabularyWordId" = w."Id")
              AND NOT EXISTS (SELECT 1 FROM "SyncFieldTime" f WHERE f."TableName" = 'ResourceVocabularyMapping'
                  AND f."RowId" = {resourceId} || '/' || w."Id" AND f."ColumnName" = 'Linked')
            """).SingleAsync(cancellationToken);
}
