using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

// The profile's writes (IUserProfileWriteStore). The profile is the server's row: the device edits
// its learner-editable fields and queues them as profile.update with the value it held before, so
// the server merges them field by field (docs/sync-contract.md).
public sealed partial class DeviceUserProfileStore
{
    public async Task<int> SaveOnboardingProfileForOwnerAsync(
        string owner, string name, string nativeLanguage, string targetLanguage,
        int preferredSessionMinutes, string targetCefrLevel, string? email,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("SaveOnboardingProfileForOwnerAsync refused an absent owner.");
            return -1;
        }
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(nativeLanguage)
            || string.IsNullOrWhiteSpace(targetLanguage) || preferredSessionMinutes <= 0)
            return -1;
        var database = await _access.DatabaseAsync(owner, nameof(SaveOnboardingProfileForOwnerAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return -1;

        return await database.WriteAsync(async (connection, transaction) =>
        {
            var profile = await ReadProfileAsync(connection, transaction, owner, cancellationToken).ConfigureAwait(false);
            var at = TimeProvider.System.GetUtcNow().UtcDateTime;
            var created = profile is null;
            if (profile is null)
            {
                // The profile arrives with the first pull; a row made here (an onboarding before it)
                // carries the sign-in email, which only the server sets on its own copy.
                profile = new UserProfile
                {
                    Id = owner, Email = email, CreatedAt = at, NativeLanguage = string.Empty, TargetLanguage = string.Empty,
                };
                await connection.ExecuteAsync(transaction,
                    """
                    INSERT INTO "UserProfile" ("Id", "Email", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt")
                    VALUES (@id, @email, '', '', 0, @at)
                    """, cancellationToken, ("@id", owner), ("@email", email), ("@at", at)).ConfigureAwait(false);
            }
            var changed = await UpdateProfileFieldsAsync(connection, transaction, profile, at,
            [
                ("Name", name), ("NativeLanguage", nativeLanguage), ("TargetLanguage", targetLanguage),
                ("DisplayLanguage", "English"), ("PreferredSessionMinutes", preferredSessionMinutes),
                ("TargetCEFRLevel", targetCefrLevel),
            ], cancellationToken).ConfigureAwait(false);
            await AddFirstLevelAsync(connection, transaction, owner, at, cancellationToken).ConfigureAwait(false);
            return created || changed ? 1 : 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> SaveEditableProfileForOwnerAsync(
        string owner, string name, string nativeLanguage, string targetLanguage,
        string? displayLanguage, int? preferredSessionMinutes, string? targetCefrLevel,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("SaveEditableProfileForOwnerAsync refused an absent owner.");
            return -1;
        }
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(nativeLanguage)
            || string.IsNullOrWhiteSpace(targetLanguage)
            || (displayLanguage is not null && string.IsNullOrWhiteSpace(displayLanguage))
            || (targetCefrLevel is not null && string.IsNullOrWhiteSpace(targetCefrLevel))
            || preferredSessionMinutes <= 0)
        {
            logger.LogWarning("SaveEditableProfileForOwnerAsync refused incomplete fields.");
            return -1;
        }
        var database = await _access.DatabaseAsync(owner, nameof(SaveEditableProfileForOwnerAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return -1;

        return await database.WriteAsync(async (connection, transaction) =>
        {
            var profile = await ReadProfileAsync(connection, transaction, owner, cancellationToken).ConfigureAwait(false);
            if (profile is null)
                return IUserProfileWriteStore.EditableProfileSaveMissing;
            var at = TimeProvider.System.GetUtcNow().UtcDateTime;
            var edits = new List<(string Column, object? Value)>
            {
                ("Name", name), ("NativeLanguage", nativeLanguage), ("TargetLanguage", targetLanguage),
            };
            if (displayLanguage is not null)
                edits.Add(("DisplayLanguage", displayLanguage));
            if (preferredSessionMinutes is { } minutes)
                edits.Add(("PreferredSessionMinutes", minutes));
            if (targetCefrLevel is not null)
                edits.Add(("TargetCEFRLevel", targetCefrLevel));
            var changed = await UpdateProfileFieldsAsync(connection, transaction, profile, at, edits, cancellationToken)
                .ConfigureAwait(false);
            await AddFirstLevelAsync(connection, transaction, owner, at, cancellationToken).ConfigureAwait(false);
            return changed ? 1 : 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> SavePreferredSessionMinutesAsync(
        string userId, int minutes, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            logger.LogWarning("SavePreferredSessionMinutesAsync called with no userId: nothing saved.");
            return false;
        }
        return await SaveOneFieldAsync(userId, nameof(SavePreferredSessionMinutesAsync),
            "PreferredSessionMinutes", minutes, ct).ConfigureAwait(false);
    }

    public async Task<bool> SaveLearningModeAsync(string userId, LearningMode mode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || !Enum.IsDefined(mode))
        {
            logger.LogWarning("SaveLearningModeAsync called with no learner or an unknown mode; nothing saved.");
            return false;
        }
        return await SaveOneFieldAsync(userId, nameof(SaveLearningModeAsync), "LearningMode", mode, ct)
            .ConfigureAwait(false);
    }

    public async Task<bool> SaveDisplayLanguageAsync(
        string? owner, string displayLanguage, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner) || !LearnerProfileOptions.DisplayLanguages.Contains(displayLanguage))
        {
            logger.LogWarning("The app language was not saved: no owner, or not a listed display language.");
            return false;
        }
        return await SaveOneFieldAsync(owner, nameof(SaveDisplayLanguageAsync), "DisplayLanguage", displayLanguage,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>True when the value is stored for an existing profile, also when it already was.</summary>
    private async Task<bool> SaveOneFieldAsync(
        string owner, string operation, string column, object value, CancellationToken cancellationToken)
    {
        var database = await _access.DatabaseAsync(owner, operation, cancellationToken).ConfigureAwait(false);
        if (database is null)
            return false;
        try
        {
            return await database.WriteAsync(async (connection, transaction) =>
            {
                var profile = await ReadProfileAsync(connection, transaction, owner, cancellationToken)
                    .ConfigureAwait(false);
                if (profile is null)
                {
                    logger.LogWarning("{Operation}: no profile for the learner; nothing saved.", operation);
                    return false;
                }
                await UpdateProfileFieldsAsync(connection, transaction, profile,
                    TimeProvider.System.GetUtcNow().UtcDateTime, [(column, value)], cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "{Operation}: the device database refused the write.", operation);
            return false;
        }
    }

    private static Task<UserProfile?> ReadProfileAsync(
        SqliteConnection connection, SqliteTransaction transaction, string owner, CancellationToken cancellationToken) =>
        connection.FirstOrDefaultAsync(transaction, "SELECT * FROM \"UserProfile\" WHERE \"Id\" = @id",
            DeviceRows.ReadUserProfile, cancellationToken, ("@id", owner));

    /// <summary>The stored form of a profile column, so a change is told from a repeat.</summary>
    private static object? Stored(UserProfile profile, string column) => column switch
    {
        "Name" => profile.Name,
        "NativeLanguage" => profile.NativeLanguage,
        "TargetLanguage" => profile.TargetLanguage,
        "DisplayLanguage" => profile.DisplayLanguage,
        "PreferredSessionMinutes" => profile.PreferredSessionMinutes,
        "TargetCEFRLevel" => profile.TargetCEFRLevel,
        "LearningMode" => profile.LearningMode.ToString(),
        _ => throw new ArgumentOutOfRangeException(nameof(column), column, "Not a profile column a device edits."),
    };

    /// <summary>
    /// Sets the columns whose value differs and queues one <c>profile.update</c> for them, each with
    /// the value held before. False, nothing written, when every value is already stored. The
    /// column names are the fixed list above, never learner text.
    /// </summary>
    private static async Task<bool> UpdateProfileFieldsAsync(
        SqliteConnection connection, SqliteTransaction transaction, UserProfile profile, DateTime at,
        IReadOnlyList<(string Column, object? Value)> edits, CancellationToken cancellationToken)
    {
        var changes = new List<(string Column, object? Value, object? Before)>();
        foreach (var (column, value) in edits)
        {
            var written = value is Enum ? value.ToString() : value;
            var before = Stored(profile, column);
            if (!Equals(before, written))
                changes.Add((column, written, before));
        }
        if (changes.Count == 0)
            return false;
        var set = string.Join(", ", changes.Select((change, index) => $"\"{change.Column}\" = @v{index}"));
        var args = changes.Select((change, index) => ($"@v{index}", change.Value))
            .Append(("@id", (object?)profile.Id)).ToArray();
        await connection.ExecuteAsync(transaction, $"UPDATE \"UserProfile\" SET {set} WHERE \"Id\" = @id",
            cancellationToken, args).ConfigureAwait(false);
        await DeviceOutbox.EnqueueProfileUpdateAsync(connection, transaction, profile.Id, changes, at, cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The level a learner chose at onboarding is the current level of the language they study
    /// (<see cref="LearnerLevelBackfill"/>); a learner who has a current-level row is left alone.
    /// </summary>
    private async Task AddFirstLevelAsync(
        SqliteConnection connection, SqliteTransaction transaction, string owner, DateTime queuedAt,
        CancellationToken cancellationToken)
    {
        var profile = await ReadProfileAsync(connection, transaction, owner, cancellationToken).ConfigureAwait(false);
        if (profile is null || string.IsNullOrEmpty(profile.TargetCEFRLevel) || string.IsNullOrEmpty(profile.TargetLanguage))
            return;
        if (await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"LearnerSetting\" WHERE \"UserProfileId\" = @owner AND \"Name\" = @name",
                cancellationToken, ("@owner", owner), ("@name", LearnerSettings.CurrentLevel)).ConfigureAwait(false))
            return;
        var level = new LanguageLevel(LanguageLevelScales.Cefr, profile.TargetCEFRLevel.Trim().ToUpperInvariant());
        if (LearnerProfileOptions.NormalizeLanguage(profile.TargetLanguage) is not { } language
            || !LearnerSettings.IsAcceptable(LearnerSettings.CurrentLevel, language, level.Stored))
            return;
        var id = SyncIds.LearnerSetting(owner, language, LearnerSettings.CurrentLevel);
        // Stamped at the start of time, so a level chosen anywhere since wins a sync.
        var changedAt = LearnerLevelBackfill.ChangedAt;
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "LearnerSetting" ("Id", "UserProfileId", "Language", "Name", "Value", "UpdatedAt")
            VALUES (@id, @owner, @language, @name, @value, @at)
            """, cancellationToken, ("@id", id), ("@owner", owner), ("@language", language),
            ("@name", LearnerSettings.CurrentLevel), ("@value", level.Stored), ("@at", changedAt)).ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearnerSetting", id,
            [("Id", id), ("UserProfileId", owner), ("Language", language), ("Name", LearnerSettings.CurrentLevel),
             ("Value", level.Stored), ("UpdatedAt", changedAt)], queuedAt, cancellationToken).ConfigureAwait(false);
    }
}
