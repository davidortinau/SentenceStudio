using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// The learner's target language scopes what they study: "if I select German I should only be
/// doing German whether guided or self study" (the Captain, 2026-12-15). The one place the rule is
/// written, for every client (web, MAUI, native heads) and the API:
/// <list type="bullet">
/// <item>A resource is in a language when its <see cref="LearningResource.Language"/> is.</item>
/// <item>A skill is in a language when its <see cref="SkillProfile.Language"/> is.</item>
/// <item>A word is in a language when its own <see cref="VocabularyWord.Language"/> is, or, when
/// it has none, when a resource it belongs to is (the Vocabulary filter's fallback).</item>
/// <item>Content with no language is in no language, so it is hidden whatever the target.</item>
/// </list>
/// Languages are full names ("Korean", "German") compared trimmed and ignoring case.
/// </summary>
/// <remarks>
/// <para>
/// Smart resources (Daily Review, New Words and the rest) are the learner's own lists, refilled
/// from words already in the target language (<c>SmartResourceService</c>). Their stored language
/// is only the one the profile had when they were made, so it neither hides the list nor gives a
/// word without a language of its own a language.
/// </para>
/// <para>
/// The Library's Resources list keeps its own language filter and does not use this.
/// </para>
/// </remarks>
public static class TargetLanguageScope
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
        return Normalize(language);
    }

    /// <summary>A language trimmed, or null for none.</summary>
    public static string? Normalize(string? language) =>
        string.IsNullOrWhiteSpace(language) ? null : language.Trim();

    /// <summary>Whether a piece of content's language is <paramref name="language"/>; never for content with none.</summary>
    public static bool Matches(string? contentLanguage, string? language) =>
        Normalize(contentLanguage) is { } content
        && Normalize(language) is { } wanted
        && string.Equals(content, wanted, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a loaded word is in <paramref name="language"/>: by its own language, or, when it
    /// has none, by the language of a resource it belongs to. Pass the languages of the word
    /// owner's resources other than the smart lists, as the query form keeps to them. True for
    /// every word when the language is null.
    /// </summary>
    public static bool IsWordIn(
        string? wordLanguage, IEnumerable<string?>? resourceLanguages, string? language)
    {
        if (Normalize(language) is null)
            return true;
        if (Normalize(wordLanguage) is not null)
            return Matches(wordLanguage, language);
        return resourceLanguages?.Any(resourceLanguage => Matches(resourceLanguage, language)) == true;
    }

    /// <summary>
    /// <see cref="IsWordIn(string?, IEnumerable{string?}?, string?)"/> with the word's resources;
    /// the smart lists among them give no language.
    /// </summary>
    public static bool IsWordIn(
        string? wordLanguage, IEnumerable<LearningResource>? resources, string? language) =>
        IsWordIn(wordLanguage,
            resources?.Where(resource => !resource.IsSmartResource).Select(resource => resource.Language),
            language);

    /// <summary>
    /// <see cref="IsWordIn(string?, IEnumerable{LearningResource}?, string?)"/> for a word loaded
    /// with its <see cref="VocabularyWord.LearningResources"/>.
    /// </summary>
    public static bool IsWordIn(VocabularyWord word, string? language) =>
        IsWordIn(word.Language, word.LearningResources, language);

    /// <summary>Whether a loaded resource is in <paramref name="language"/> (smart lists always are).</summary>
    public static bool IsResourceIn(LearningResource resource, string? language) =>
        Normalize(language) is null || resource.IsSmartResource || Matches(resource.Language, language);

    /// <summary>Whether a loaded skill is in <paramref name="language"/>.</summary>
    public static bool IsSkillIn(SkillProfile skill, string? language) =>
        Normalize(language) is null || Matches(skill.Language, language);

    /// <summary>The words in <paramref name="language"/>; all of them when it is null.</summary>
    public static IQueryable<VocabularyWord> InLanguage(
        this IQueryable<VocabularyWord> words, string? language) =>
        Key(language) is { } key ? words.Where(WordIn(key)) : words;

    /// <summary>The resources in <paramref name="language"/> and the smart lists; all of them when it is null.</summary>
    public static IQueryable<LearningResource> InLanguage(
        this IQueryable<LearningResource> resources, string? language) =>
        Key(language) is { } key
            ? resources.Where(resource => resource.IsSmartResource
                || resource.Language!.Trim().ToLower() == key)
            : resources;

    /// <summary>The skills in <paramref name="language"/>; all of them when it is null.</summary>
    public static IQueryable<SkillProfile> InLanguage(
        this IQueryable<SkillProfile> skills, string? language) =>
        Key(language) is { } key
            ? skills.Where(skill => skill.Language.Trim().ToLower() == key)
            : skills;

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

    // The query form: SQLite and PostgreSQL both translate Trim and ToLower; the language names
    // are ASCII, which SQLite's lower() covers.
    private static string? Key(string? language) => Normalize(language)?.ToLowerInvariant();

    private static Expression<Func<VocabularyWord, bool>> WordIn(string key) =>
        word => word.Language!.Trim().ToLower() == key
            || ((word.Language == null || word.Language.Trim() == "")
                && word.ResourceMappings.Any(mapping => !mapping.Resource.IsSmartResource
                    && mapping.Resource.UserProfileId == word.UserProfileId
                    && mapping.Resource.Language!.Trim().ToLower() == key));
}
