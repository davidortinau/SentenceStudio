using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

// The app-level profile calls (IUserProfileAppStore) the shared Razor pages and services make. A
// device database holds the signed-in learner's profile only, so "the active profile" is that row.
public sealed partial class DeviceUserProfileStore : IUserProfileAppStore
{
    public async Task<UserProfile> GetAsync()
    {
        var owner = _access.ActiveOwner;
        if (owner.Length == 0)
        {
            logger.LogWarning("GetAsync: nobody is signed in; no profile.");
            return null!;
        }
        var profile = await GetByIdAsync(owner).ConfigureAwait(false);
        if (profile is not null && string.IsNullOrEmpty(profile.DisplayLanguage))
            profile.DisplayLanguage = "English";
        return profile!;
    }

    public async Task<UserProfile> GetOrCreateDefaultAsync() =>
        await GetAsync().ConfigureAwait(false) ?? new UserProfile
        {
            Name = string.Empty,
            Email = string.Empty,
            NativeLanguage = "English",
            TargetLanguage = "Korean",
            DisplayLanguage = "English",
        };

    public async Task<List<UserProfile>> ListAsync() =>
        await GetAsync().ConfigureAwait(false) is { } profile ? [profile] : [];

    /// <summary>
    /// Saves the learner-editable fields of the signed-in learner's profile (the server merges
    /// them field by field). A profile the device does not hold yet is made for the signed-in
    /// learner, whatever ID the caller gave it; the email stays the server's.
    /// </summary>
    public async Task<int> SaveAsync(UserProfile item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var owner = _access.ActiveOwner;
        if (owner.Length == 0)
        {
            logger.LogWarning("SaveAsync refused a profile save: nobody is signed in.");
            return -1;
        }
        var stored = await GetByIdAsync(owner).ConfigureAwait(false);
        if (stored is null)
        {
            var made = await SaveOnboardingProfileForOwnerAsync(owner, item.Name ?? string.Empty,
                item.NativeLanguage, item.TargetLanguage,
                item.PreferredSessionMinutes > 0 ? item.PreferredSessionMinutes : 20,
                item.TargetCEFRLevel ?? string.Empty, item.Email).ConfigureAwait(false);
            if (made >= 0)
                item.Id = owner;
            return made;
        }
        if (!string.Equals(item.Id, owner, StringComparison.Ordinal))
        {
            logger.LogWarning("SaveAsync refused a profile that is not the signed-in learner's.");
            return -1;
        }
        return await SaveEditableProfileForOwnerAsync(owner, item.Name ?? string.Empty,
            item.NativeLanguage, item.TargetLanguage, item.DisplayLanguage,
            item.PreferredSessionMinutes > 0 ? item.PreferredSessionMinutes : null,
            item.TargetCEFRLevel).ConfigureAwait(false);
    }

    /// <summary>A learner's profile is the server's row: a device never deletes it.</summary>
    public Task<int> DeleteAsync(UserProfile item)
    {
        logger.LogWarning("DeleteAsync refused: a device does not delete the learner's profile.");
        return Task.FromResult(-1);
    }

    public async Task<bool> SaveVocabQuizShowTextWithPhotoAsync(string userId, bool showTextWithPhoto)
    {
        var database = await _access.DatabaseAsync(userId, nameof(SaveVocabQuizShowTextWithPhotoAsync),
            CancellationToken.None).ConfigureAwait(false);
        if (database is null)
            return false;
        return await database.WriteAsync(async (connection, transaction) =>
        {
            var before = await connection.FirstOrDefaultAsync(transaction,
                "SELECT \"VocabQuizShowTextWithPhoto\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                reader => (bool?)reader.Bool("VocabQuizShowTextWithPhoto"), CancellationToken.None,
                ("@owner", userId)).ConfigureAwait(false);
            if (before is null)
            {
                logger.LogWarning("The quiz photo-text choice was not saved: the learner's profile is not on this device.");
                return false;
            }
            if (before == showTextWithPhoto)
                return true;
            await connection.ExecuteAsync(transaction,
                "UPDATE \"UserProfile\" SET \"VocabQuizShowTextWithPhoto\" = @value WHERE \"Id\" = @owner",
                CancellationToken.None, ("@value", showTextWithPhoto), ("@owner", userId)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueProfileUpdateAsync(connection, transaction, userId,
                [("VocabQuizShowTextWithPhoto", showTextWithPhoto, before.Value)], DateTime.UtcNow,
                CancellationToken.None).ConfigureAwait(false);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}
