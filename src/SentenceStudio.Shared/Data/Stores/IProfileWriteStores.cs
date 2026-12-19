using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data.Stores;

// The writes the profile, settings and skills screens make, beside the reads in IDeviceSliceStores.cs
// (docs/nativeaot-phase2-plan.md, batch A). The EF repositories implement them for the server, MAUI
// and the native apps' EF build; the device data layer implements them in plain SQL.

/// <summary>The learner's profile edits (<see cref="UserProfileRepository"/>).</summary>
public interface IUserProfileWriteStore : IUserProfileStore
{
    /// <summary>Returned by <see cref="SaveEditableProfileForOwnerAsync"/> when the owner has no row.</summary>
    public const int EditableProfileSaveMissing = -2;

    /// <summary>
    /// Updates the onboarding fields of the owner's row, or makes the row. Zero for an unchanged
    /// row, -1 for an absent owner or invalid input.
    /// </summary>
    Task<int> SaveOnboardingProfileForOwnerAsync(
        string owner, string name, string nativeLanguage, string targetLanguage,
        int preferredSessionMinutes, string targetCefrLevel, string? email,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates only the learner-editable profile fields of the owner's existing row. Zero when
    /// nothing changed, <see cref="EditableProfileSaveMissing"/> without a row, -1 for an absent
    /// owner or invalid input.
    /// </summary>
    Task<int> SaveEditableProfileForOwnerAsync(
        string owner, string name, string nativeLanguage, string targetLanguage,
        string? displayLanguage, int? preferredSessionMinutes, string? targetCefrLevel,
        CancellationToken cancellationToken = default);

    Task<bool> SavePreferredSessionMinutesAsync(string userId, int minutes, CancellationToken ct = default);

    Task<bool> SaveLearningModeAsync(string userId, LearningMode mode, CancellationToken ct = default);

    Task<bool> SaveDisplayLanguageAsync(
        string? owner, string displayLanguage, CancellationToken cancellationToken = default);
}

/// <summary>
/// The profile calls the shared Razor pages and the app services make (MAUI and the web), beside
/// <see cref="IUserProfileWriteStore"/>: the active profile and whole-profile saves. The EF
/// repository answers them on the web; the device data layer answers them on MAUI.
/// </summary>
public interface IUserProfileAppStore : IUserProfileWriteStore
{
    /// <summary>The signed-in learner's profile, or null when there is none.</summary>
    Task<UserProfile> GetAsync();

    /// <summary>The active profile, or a new one with the app's default languages.</summary>
    Task<UserProfile> GetOrCreateDefaultAsync();

    Task<List<UserProfile>> ListAsync();

    /// <summary>Saves the profile's fields; rows written, or -1 when it was refused or failed.</summary>
    Task<int> SaveAsync(UserProfile item);

    /// <summary>Rows removed, or -1 when it was refused or failed.</summary>
    Task<int> DeleteAsync(UserProfile item);

    Task<bool> SaveVocabQuizShowTextWithPhotoAsync(string userId, bool showTextWithPhoto);

    /// <summary>
    /// The EF database's own repair of rows saved before profiles had owners. The device data
    /// layer has no such rows: the server owns its data.
    /// </summary>
    Task EnsureMultiUserBackfillAsync() => Task.CompletedTask;
}

/// <summary>The learner's skills, listed and edited (<see cref="SkillProfileRepository"/>).</summary>
public interface ISkillProfileEditStore : ISkillProfileStore
{
    Task<List<SkillProfile>> ListAsync(string? userProfileId = null, bool includeArchived = false);

    /// <summary>Saves a skill of the owner's; the skill's ID, or empty when nothing was saved.</summary>
    Task<string> SaveAsync(SkillProfile item, string? userProfileId = null, bool triggerSync = true);

    /// <summary>Rows removed: zero for a missing or unowned skill, -1 when the write failed.</summary>
    Task<int> DeleteAsync(SkillProfile item, string? userProfileId = null);

    /// <summary>Rows changed: zero for a missing, unowned or already-so skill, -1 when the write failed.</summary>
    Task<int> SetArchivedAsync(string skillId, bool isArchived, string? userProfileId = null);
}
