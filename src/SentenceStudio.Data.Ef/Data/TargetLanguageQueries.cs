using Microsoft.EntityFrameworkCore;

namespace SentenceStudio.Data;

/// <summary>The <see cref="TargetLanguageScope"/> reads that go through EF Core.</summary>
public static class TargetLanguageQueries
{
    /// <summary>
    /// The owner's target language, trimmed; null when the owner has no profile or the profile has
    /// no target language. A null language scopes nothing (see the <c>InLanguage</c> methods):
    /// every profile is made with a target language, so only a device that has the owner but not
    /// yet their profile meets it, and there it keeps the app as it was before the rule.
    /// </summary>
    public static async Task<string?> ForOwnerAsync(
        ApplicationDbContext db, string? owner, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return null;
        var language = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.Id == owner)
            .Select(profile => profile.TargetLanguage)
            .FirstOrDefaultAsync(cancellationToken);
        return TargetLanguageScope.Normalize(language);
    }

    /// <summary>
    /// The languages the owner has content in: those of their resources other than the smart
    /// lists, trimmed, one entry per language ignoring case.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ContentLanguagesAsync(
        ApplicationDbContext db, string owner, CancellationToken cancellationToken = default)
    {
        var stored = await db.LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource
                && resource.Language != null && resource.Language.Trim() != "")
            .Select(resource => resource.Language!)
            .Distinct()
            .ToListAsync(cancellationToken);
        return stored.Select(language => language.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
