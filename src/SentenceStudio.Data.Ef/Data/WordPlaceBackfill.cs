using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Data;

/// <summary>What the pass over the texts that are there already does at the API's start.</summary>
public enum WordPlaceBackfillMode
{
    Off,
    /// <summary>Counts and logs the links it would make, and writes nothing.</summary>
    Count,
    /// <summary>Makes them.</summary>
    Link,
}

/// <summary>The settings under <c>WordPlaces</c> (docs/word-places.md).</summary>
public sealed class WordPlaceOptions
{
    public const string Section = "WordPlaces";

    public WordPlaceBackfillMode Backfill { get; set; } = WordPlaceBackfillMode.Off;

    /// <summary>How much text one start reads; the next start goes on after it.</summary>
    public int CharactersPerStart { get; set; } = 10_000_000;
}

/// <summary>
/// Once over the texts from before words were linked as they come in: learner by learner, each text a
/// transaction that also marks it as read, so a pass that stops goes on where it was and a second one does
/// nothing. Off unless <see cref="WordPlaceOptions.Backfill"/> says otherwise.
/// </summary>
public static class WordPlaceBackfill
{
    public static async Task<WordPlaceLinks.Result> RunAsync(ApplicationDbContext db, WordPlaceOptions options, ILogger logger,
        Action? assertSession = null, CancellationToken cancellationToken = default)
    {
        var total = new WordPlaceLinks.Result(0, 0, true);
        if (options.Backfill is not (WordPlaceBackfillMode.Count or WordPlaceBackfillMode.Link) || !HiddenRows.Supported(db))
            return total;
        var count = options.Backfill == WordPlaceBackfillMode.Count;
        var limits = new WordPlaceLinks.Limits(options.CharactersPerStart) { CountOnly = count, BeforeWrite = assertSession };
        var owners = await db.UserProfiles.AsNoTracking().OrderBy(profile => profile.Id).Select(profile => profile.Id)
            .ToListAsync(cancellationToken);
        foreach (var owner in owners)
        {
            assertSession?.Invoke();
            var read = await db.Database.SqlQuery<string>($"""
                SELECT f."RowId" AS "Value" FROM "SyncFieldTime" f JOIN "LearningResource" r ON r."Id" = f."RowId"
                WHERE f."TableName" = 'LearningResource' AND f."ColumnName" = {WordPlaceLinks.ReadColumn} AND r."UserProfileId" = {owner}
                """).ToListAsync(cancellationToken);
            total += await WordPlaceLinks.RunAsync(db, owner,
                WordPlaceLinks.Texts(db, owner).Where(resource => !read.Contains(resource.Id)), null, limits, cancellationToken);
        }
        logger.LogInformation("Word places ({Mode}): {Links} links {Made} in {Texts} texts of {Owners} learners; {State}",
            options.Backfill, total.Links, count ? "to make" : "made", total.Texts, owners.Count,
            total.Finished ? "every text was read" : "the limit was reached, the next start goes on");
        return total;
    }
}
