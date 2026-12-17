namespace SentenceStudio.Shared.Models;

/// <summary>
/// One setting a learner holds for one study language (docs/settings-by-language.md): the
/// setting's name (<see cref="SentenceStudio.Contracts.Profiles.LearnerSettings"/>), the
/// language it is for and its value. Owner-scoped and synced to the owner's devices. Its ID
/// comes from owner, language and name (<see cref="Services.SyncIds.LearnerSetting"/>), so
/// changing the same setting on two devices changes one row, and the copy changed last wins.
/// Rows are never deleted: a language that goes back to the all-languages value keeps its row
/// with a null value.
/// </summary>
public class LearnerSetting
{
    public string Id { get; set; } = string.Empty;

    public string UserProfileId { get; set; } = string.Empty;

    /// <summary>The study language, as <c>LearnerProfileOptions.NormalizeLanguage</c> spells it; empty for all languages.</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>The setting's name, such as "level.current".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The value as text, or null when the language has no value of its own.</summary>
    public string? Value { get; set; }

    /// <summary>UTC instant the value was last changed; the later copy wins a sync.</summary>
    public DateTime UpdatedAt { get; set; }
}
