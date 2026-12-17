using System.Collections.ObjectModel;

namespace SentenceStudio.Contracts.Profiles;

/// <summary>
/// A learner's level in one language, on a named scale, stored as <c>scale:level</c>
/// ("topik:3", "cefr:B1"). Each language is graded on its own scale
/// (<see cref="LanguageLevelScales.ScaleFor"/>); the stored value names the scale it was chosen
/// on, so a level set before a language had its own scale is kept as it was
/// (docs/settings-by-language.md).
/// </summary>
public readonly record struct LanguageLevel(string Scale, string Level)
{
    /// <summary>The stored text, <c>scale:level</c>.</summary>
    public string Stored => Scale + ":" + Level;

    /// <summary>
    /// Reads a stored level. False for null, a scale that is not listed, or a level that is not
    /// one of its scale's.
    /// </summary>
    public static bool TryParse(string? stored, out LanguageLevel level)
    {
        level = default;
        if (string.IsNullOrWhiteSpace(stored))
            return false;
        var separator = stored.IndexOf(':');
        if (separator <= 0)
            return false;
        var scale = stored[..separator];
        var value = stored[(separator + 1)..];
        if (!LanguageLevelScales.LevelsOf(scale).Contains(value, StringComparer.Ordinal))
            return false;
        level = new LanguageLevel(scale, value);
        return true;
    }
}

/// <summary>The level scales and which one each language is graded on.</summary>
public static class LanguageLevelScales
{
    /// <summary>CEFR, A1 to C2.</summary>
    public const string Cefr = "cefr";

    /// <summary>TOPIK levels 1 to 6 (the level, not the TOPIK I and II papers).</summary>
    public const string Topik = "topik";

    private static readonly IReadOnlyList<string> TopikLevels =
        new ReadOnlyCollection<string>(["1", "2", "3", "4", "5", "6"]);

    /// <summary>The scale a language's level is chosen on: TOPIK for Korean, CEFR otherwise.</summary>
    public static string ScaleFor(string? language) =>
        string.Equals(language?.Trim(), "Korean", StringComparison.OrdinalIgnoreCase) ? Topik : Cefr;

    /// <summary>A scale's levels, lowest first; none for a scale that is not listed.</summary>
    public static IReadOnlyList<string> LevelsOf(string? scale) => scale switch
    {
        Cefr => LearnerProfileOptions.CefrLevels,
        Topik => TopikLevels,
        _ => [],
    };

    /// <summary>The levels a learner chooses from for <paramref name="language"/>, lowest first.</summary>
    public static IReadOnlyList<LanguageLevel> LevelsFor(string? language)
    {
        var scale = ScaleFor(language);
        return LevelsOf(scale).Select(level => new LanguageLevel(scale, level)).ToArray();
    }

    /// <summary>
    /// A stored level as <paramref name="language"/> shows it: on the language's own scale,
    /// whatever scale it was chosen on. Null for no level.
    /// </summary>
    public static LanguageLevel? ShownFor(LanguageLevel? level, string? language) =>
        level is { } stored ? OnScale(stored, ScaleFor(language)) : null;

    /// <summary>
    /// The same level on another scale. TOPIK 1 to 6 and CEFR A1 to C2 correspond by position,
    /// which is approximate: one published linking study maps them so, and the exam's
    /// administrator publishes no table.
    /// </summary>
    public static LanguageLevel? OnScale(LanguageLevel level, string scale)
    {
        if (level.Scale == scale)
            return level;
        var from = LevelsOf(level.Scale);
        var to = LevelsOf(scale);
        var position = from.ToList().IndexOf(level.Level);
        return position >= 0 && position < to.Count ? new LanguageLevel(scale, to[position]) : null;
    }
}
