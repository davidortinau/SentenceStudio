using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Data;

public partial class UserProfileRepository : SentenceStudio.Application.Learners.ILearnerProfileQueries,
    SentenceStudio.Data.Stores.IUserProfileStore
{
    private readonly IServiceProvider _serviceProvider;
    private ISyncService? _syncService;
    private readonly ILogger<UserProfileRepository> _logger;
    private readonly SentenceStudio.Abstractions.IPreferencesService? _preferences;
    // The system clock unless the host registers another (a test of the refresh interval does).
    private readonly TimeProvider _clock;

    /// <summary>Preference key storing the active profile's ID (set during login).</summary>
    public const string ActiveProfileIdKey = SentenceStudio.Services.ActiveProfile.PreferenceKey;

    public UserProfileRepository(IServiceProvider serviceProvider, ILogger<UserProfileRepository> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _syncService = serviceProvider.GetService<ISyncService>();
        _preferences = serviceProvider.GetService<SentenceStudio.Abstractions.IPreferencesService>();
        _clock = serviceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
    }

    public async Task<List<UserProfile>> ListAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.UserProfiles.ToListAsync();
    }

    /// <summary>
    /// Returns the <see cref="UserProfile"/> with the given id, or <c>null</c> when no
    /// row exists. Uses an indexed primary-key lookup — never load all profiles to
    /// filter in memory.
    /// </summary>
    public async Task<UserProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(id)) return null;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.UserProfiles.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    private static bool _backfillDone;

    /// <summary>
    /// Backfills UserProfileId on existing rows that predate multi-user support.
    /// Runs once per app session. Column creation is handled by EF migration.
    /// </summary>
    public async Task EnsureMultiUserBackfillAsync()
    {
        if (_backfillDone) return;
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await BackfillUserProfileIdsAsync(db);
        _backfillDone = true;
    }

    // When each profile's smart resources were last ensured in this process. The ensure also
    // brings the lists up to date with the learner's progress, so it runs again once this much
    // time has passed: a server process lives for days, and "once per process" left Daily Review
    // holding the words of the day the process started (issue 490). In between, a profile load
    // costs one dictionary read.
    internal static readonly TimeSpan SmartResourcesRefreshInterval = TimeSpan.FromMinutes(15);
    private static readonly Dictionary<string, DateTime> _smartResourcesEnsured = new(StringComparer.Ordinal);
    private static readonly object _smartResourcesLock = new();

    /// <summary>
    /// Ensures smart resources (Daily Review, New Words, Struggling Words, Phrases, Sentences)
    /// are seeded for the given profile and hold what the learner's progress now says, at most
    /// once per <see cref="SmartResourcesRefreshInterval"/> per profile in this process. Safe to
    /// call repeatedly: the underlying service performs per-type idempotency against existing DB
    /// rows, so upgraded users receive newly-added smart resource types without duplicating
    /// existing ones, and a list that has not changed is not written. Failures are swallowed with
    /// a warning so profile load is never blocked.
    /// </summary>
    async Task<UserProfile?> SentenceStudio.Data.Stores.IUserProfileStore.GetActiveProfileAsync(
        CancellationToken cancellationToken) => await GetAsync();

    Task SentenceStudio.Data.Stores.IUserProfileStore.EnsureSmartResourcesAsync(
        UserProfile profile, CancellationToken cancellationToken) => EnsureSmartResourcesAsync(profile);

    public async Task EnsureSmartResourcesAsync(UserProfile profile)
    {
        if (profile == null || string.IsNullOrEmpty(profile.Id)) return;

        lock (_smartResourcesLock)
        {
            if (_smartResourcesEnsured.TryGetValue(profile.Id, out var ensuredAt)
                && _clock.GetUtcNow().UtcDateTime - ensuredAt < SmartResourcesRefreshInterval)
            {
                return;
            }
        }

        try
        {
            var smartResources = _serviceProvider.GetService<SentenceStudio.Services.SmartResourceService>();
            if (smartResources == null)
            {
                _logger.LogDebug("SmartResourceService not registered; skipping smart-resource ensure for profile {ProfileId}", profile.Id);
            }
            else
            {
                var targetLanguage = string.IsNullOrWhiteSpace(profile.TargetLanguage) ? "Korean" : profile.TargetLanguage;
                await smartResources.InitializeSmartResourcesAsync(targetLanguage, profile.Id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Smart resource ensure failed for profile {ProfileId} (non-fatal)", profile.Id);
        }
        finally
        {
            lock (_smartResourcesLock)
            {
                _smartResourcesEnsured[profile.Id] = _clock.GetUtcNow().UtcDateTime;
            }
        }
    }

    public async Task<UserProfile> GetAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Ensure performance indexes exist (CREATE IF NOT EXISTS is idempotent)
        // PostgreSQL requires quoted identifiers for PascalCase table/column names
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_VocabularyWord_TargetLanguageTerm\" ON \"VocabularyWord\"(\"TargetLanguageTerm\")");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_VocabularyWord_NativeLanguageTerm\" ON \"VocabularyWord\"(\"NativeLanguageTerm\")");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_ResourceVocabularyMapping_VocabularyWordId\" ON \"ResourceVocabularyMapping\"(\"VocabularyWordId\")");

        // Backfill UserProfileId for existing data (idempotent, runs once per session)
        await EnsureMultiUserBackfillAsync();

        // Load the active profile if one was selected during login
        UserProfile profile = null;
        var activeId = _preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;
        if (!string.IsNullOrEmpty(activeId))
        {
            profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.Id == activeId);
            if (profile is null)
                _logger.LogWarning("GetAsync: active_profile_id '{ActiveId}' not found in UserProfiles — returning null", activeId);
        }
        else
        {
            _logger.LogWarning("GetAsync: no active_profile_id set — returning null");
        }

        // Ensure DisplayLanguage is never null or empty for existing profiles
        if (profile != null && string.IsNullOrEmpty(profile.DisplayLanguage))
        {
            profile.DisplayLanguage = "English";
        }

        // Ensure smart resources exist for this user (per-type idempotent,
        // sibling to EnsureMultiUserBackfillAsync — seeds Phrases etc. for upgraded users).
        if (profile != null)
        {
            await EnsureSmartResourcesAsync(profile);
        }

        return profile; // Return null if no profile exists
    }

    private static async Task BackfillUserProfileIdsAsync(ApplicationDbContext db)
    {
        bool isSqlite = db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;
        // Never on the server: there every learner shares the database, and this guesses an owner
        // (the first profile, or one with the same language), which AGENTS.md forbids. /auth, which
        // calls it, is open to anyone. A device's own database keeps the legacy single-user
        // backfill until the Captain decides (issue 704).
        if (!isSqlite)
            return;

        // Check if UserProfileId column exists before attempting backfill.
        bool hasColumn;
        if (isSqlite)
        {
            var cols = await db.Database.SqlQueryRaw<string>(
                "SELECT name FROM pragma_table_info('SkillProfile') WHERE name = 'UserProfileId'").ToListAsync();
            hasColumn = cols.Count > 0;
        }
        else
        {
            var cols = await db.Database.SqlQueryRaw<string>(
                "SELECT column_name FROM information_schema.columns WHERE table_name = 'SkillProfile' AND column_name = 'UserProfileId'").ToListAsync();
            hasColumn = cols.Count > 0;
        }
        if (!hasColumn)
            return; // Column doesn't exist yet — skip backfill

        // Assign unowned SkillProfiles by matching Language → UserProfile.TargetLanguage
        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE SkillProfile SET UserProfileId = (
                SELECT UP.Id FROM UserProfile UP WHERE UP.TargetLanguage = SkillProfile.Language LIMIT 1
            ) WHERE UserProfileId IS NULL");

        // Assign unowned LearningResources by matching Language → UserProfile.TargetLanguage
        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE LearningResource SET UserProfileId = (
                SELECT UP.Id FROM UserProfile UP WHERE UP.TargetLanguage = LearningResource.Language LIMIT 1
            ) WHERE UserProfileId IS NULL");

        // Fall back: assign any remaining unowned LearningResources to first profile
        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE LearningResource SET UserProfileId = (
                SELECT Id FROM UserProfile ORDER BY Id LIMIT 1
            ) WHERE UserProfileId IS NULL");

        // Assign unowned UserActivities to first profile
        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE UserActivity SET UserProfileId = (
                SELECT Id FROM UserProfile ORDER BY Id LIMIT 1
            ) WHERE UserProfileId IS NULL");

        // Backfill VocabularyWord.Language from associated LearningResources
        bool hasLangCol;
        if (isSqlite)
        {
            var langCol = await db.Database.SqlQueryRaw<string>(
                "SELECT name FROM pragma_table_info('VocabularyWord') WHERE name = 'Language'").ToListAsync();
            hasLangCol = langCol.Count > 0;
        }
        else
        {
            var langCol = await db.Database.SqlQueryRaw<string>(
                "SELECT column_name FROM information_schema.columns WHERE table_name = 'VocabularyWord' AND column_name = 'Language'").ToListAsync();
            hasLangCol = langCol.Count > 0;
        }
        if (hasLangCol)
        {
            await db.Database.ExecuteSqlRawAsync(@"
                UPDATE VocabularyWord SET Language = (
                    SELECT LR.Language FROM ResourceVocabularyMapping RVM
                    JOIN LearningResource LR ON LR.Id = RVM.ResourceId
                    WHERE RVM.VocabularyWordId = VocabularyWord.Id
                    AND LR.Language IS NOT NULL AND LR.Language != ''
                    LIMIT 1
                ) WHERE Language IS NULL OR Language = ''");
        }
    }

    /// <summary>
    /// One-time compat fix: if UserProfileId columns were added via raw SQL before the EF migration
    /// existed, mark the migration as applied so MigrateAsync() doesn't try to add them again.
    /// </summary>
    private static bool _migrationChecked;
    private static async Task MarkMigrationIfColumnsExistAsync(ApplicationDbContext db)
    {
        if (_migrationChecked) return;
        _migrationChecked = true;

        const string migrationId = "20260302040632_AddUserProfileIdToEntities";
        try
        {
            bool isSqlite = db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;

            // Check if the column already exists but the migration hasn't been recorded
            bool hasColumn;
            if (isSqlite)
            {
                var cols = await db.Database.SqlQueryRaw<string>(
                    "SELECT name FROM pragma_table_info('SkillProfile') WHERE name = 'UserProfileId'").ToListAsync();
                hasColumn = cols.Count > 0;
            }
            else
            {
                var cols = await db.Database.SqlQueryRaw<string>(
                    "SELECT column_name FROM information_schema.columns WHERE table_name = 'SkillProfile' AND column_name = 'UserProfileId'").ToListAsync();
                hasColumn = cols.Count > 0;
            }
            if (hasColumn)
            {
                // Column exists — check if migration is already recorded
                var applied = await db.Database.SqlQueryRaw<string>(
                    isSqlite
                        ? "SELECT MigrationId FROM __EFMigrationsHistory WHERE MigrationId = {0}"
                        : "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = {0}",
                    migrationId).ToListAsync();
                if (applied.Count == 0)
                {
                    // Column exists but migration not recorded — mark it as applied
                    await db.Database.ExecuteSqlRawAsync(
                        isSqlite
                            ? "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({0}, '10.0.2')"
                            : "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({0}, '10.0.2')",
                        migrationId);
                }
            }
        }
        catch (System.Data.Common.DbException)
        {
            // __EFMigrationsHistory does not exist yet on a fresh database.
        }
    }

    public async Task<UserProfile> GetOrCreateDefaultAsync()
    {
        var profile = await GetAsync();

        // Provide defaults for a new or invalid profile
        if (profile == null)
        {
            profile = new UserProfile
            {
                Name = string.Empty,
                Email = string.Empty,
                NativeLanguage = "English",
                TargetLanguage = "Korean",
                DisplayLanguage = "English",
                OpenAI_APIKey = string.Empty
            };
        }

        return profile;
    }

    public async Task<int> SaveAsync(UserProfile item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Set timestamps
        if (item.CreatedAt == default)
            item.CreatedAt = DateTime.UtcNow;

        try
        {
            // With GUID PKs, Id is always pre-set by the model constructor.
            // Check DB existence to determine Add vs Update.
            var exists = !string.IsNullOrEmpty(item.Id)
                && await db.UserProfiles.AnyAsync(p => p.Id == item.Id);

            if (exists)
            {
                db.UserProfiles.Update(item);
            }
            else
            {
                db.UserProfiles.Add(item);
            }

            int result = await db.SaveChangesAsync();
            await AddFirstLevelAsync(db, item.Id, CancellationToken.None);

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in SaveAsync");
            if (string.IsNullOrEmpty(item.Id))
            {
                // UXDivers popup removed - error already logged above
            }
            return -1;
        }
    }

    /// <summary>
    /// Updates only onboarding fields on the exact authenticated owner row,
    /// or creates that same owner's local row after the caller verified the token.
    /// Returns zero for an unchanged owned row and -1 for invalid ownership or input.
    /// </summary>
    public async Task<int> SaveOnboardingProfileForOwnerAsync(
        string owner, string name, string nativeLanguage, string targetLanguage,
        int preferredSessionMinutes, string targetCefrLevel, string? email,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            _logger.LogWarning("SaveOnboardingProfileForOwnerAsync refused an absent owner.");
            return -1;
        }
        if (string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(nativeLanguage)
            || string.IsNullOrWhiteSpace(targetLanguage)
            || preferredSessionMinutes <= 0)
            return -1;

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(
            item => item.Id == owner, cancellationToken);
        if (profile is null)
        {
            profile = new UserProfile {
                Id = owner, Email = email, CreatedAt = DateTime.UtcNow
            };
            db.UserProfiles.Add(profile);
        }
        profile.Name = name;
        profile.NativeLanguage = nativeLanguage;
        profile.TargetLanguage = targetLanguage;
        profile.DisplayLanguage = "English";
        profile.PreferredSessionMinutes = preferredSessionMinutes;
        profile.TargetCEFRLevel = targetCefrLevel;
        var affected = await db.SaveChangesAsync(cancellationToken);
        await AddFirstLevelAsync(db, owner, cancellationToken);
        return affected;
    }

    /// <summary>
    /// Returned by <see cref="SaveEditableProfileForOwnerAsync"/> when the owner has no row.
    /// </summary>
    public const int EditableProfileSaveMissing = -2;

    /// <summary>
    /// Updates only the learner-editable profile fields (the web Profile page's name,
    /// languages, session length and level) on the exact owner's existing row. Email,
    /// API keys and every other column are left as stored, so this never overwrites a
    /// concurrent change to them. A null display language, session length or level is left
    /// as stored too: Settings and Sam change those. Never creates a row. Returns the affected row count
    /// (zero when nothing changed), <see cref="EditableProfileSaveMissing"/> when the
    /// owner's row does not exist, and -1 for an absent owner or invalid input.
    /// </summary>
    public async Task<int> SaveEditableProfileForOwnerAsync(
        string owner, string name, string nativeLanguage, string targetLanguage,
        string? displayLanguage, int? preferredSessionMinutes, string? targetCefrLevel,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            _logger.LogWarning("SaveEditableProfileForOwnerAsync refused an absent owner.");
            return -1;
        }
        if (string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(nativeLanguage)
            || string.IsNullOrWhiteSpace(targetLanguage)
            || (displayLanguage is not null && string.IsNullOrWhiteSpace(displayLanguage))
            || (targetCefrLevel is not null && string.IsNullOrWhiteSpace(targetCefrLevel))
            || preferredSessionMinutes <= 0)
        {
            _logger.LogWarning("SaveEditableProfileForOwnerAsync refused incomplete fields.");
            return -1;
        }

        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.FirstOrDefaultAsync(
            item => item.Id == owner, cancellationToken);
        if (profile is null)
            return EditableProfileSaveMissing;
        profile.Name = name;
        profile.NativeLanguage = nativeLanguage;
        profile.TargetLanguage = targetLanguage;
        if (displayLanguage is not null)
            profile.DisplayLanguage = displayLanguage;
        if (preferredSessionMinutes is { } minutes)
            profile.PreferredSessionMinutes = minutes;
        if (targetCefrLevel is not null)
            profile.TargetCEFRLevel = targetCefrLevel;
        var affected = await db.SaveChangesAsync(cancellationToken);
        await AddFirstLevelAsync(db, owner, cancellationToken);
        return affected;
    }

    // The level a learner chose at onboarding, or held before levels were per language, is the
    // current level of the language they study. Every profile save passes here, and a learner
    // who already has a current-level row for any language is left alone.
    private async Task AddFirstLevelAsync(ApplicationDbContext db, string owner, CancellationToken cancellationToken)
    {
        if (await LearnerLevelBackfill.AddFirstLevelsAsync(db, owner, cancellationToken) > 0)
            await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Saves the preferred session length alone (a single-column update), so a concurrent change to
    /// another profile field is never overwritten. Sam's "45 minutes from now on" uses it.
    /// </summary>
    public async Task<bool> SavePreferredSessionMinutesAsync(string userId, int minutes, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("SavePreferredSessionMinutesAsync called with no userId — returning false");
            return false;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.Id == userId, ct);
            if (profile is null)
            {
                _logger.LogWarning("SavePreferredSessionMinutesAsync: no UserProfile found for the user");
                return false;
            }

            if (profile.PreferredSessionMinutes == minutes)
                return true;

            profile.PreferredSessionMinutes = minutes;
            var rows = await db.SaveChangesAsync(ct);

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return rows > 0;
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "SavePreferredSessionMinutesAsync: persistence failure");
            return false;
        }
        catch (System.Data.Common.DbException ex)
        {
            _logger.LogError(ex, "SavePreferredSessionMinutesAsync: database error");
            return false;
        }
    }

    /// <summary>
    /// Persists only the <see cref="UserProfile.VocabQuizShowTextWithPhoto"/> property for
    /// the given user. Unlike <see cref="SaveAsync"/>, this performs a tracked single-property
    /// update and cannot overwrite unrelated concurrent changes.
    /// </summary>
    /// <returns><c>true</c> when the requested value is persisted for a matching user
    /// (including the no-op case where the value was already correct); <c>false</c> otherwise.</returns>
    public async Task<bool> SaveVocabQuizShowTextWithPhotoAsync(string userId, bool showTextWithPhoto)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning("SaveVocabQuizShowTextWithPhotoAsync called with no userId — returning false");
            return false;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.Id == userId);
            if (profile is null)
            {
                _logger.LogWarning("SaveVocabQuizShowTextWithPhotoAsync: no UserProfile found for userId '{UserId}'", userId);
                return false;
            }

            if (profile.VocabQuizShowTextWithPhoto == showTextWithPhoto)
                return true;

            profile.VocabQuizShowTextWithPhoto = showTextWithPhoto;
            int rows = await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return rows > 0;
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "SaveVocabQuizShowTextWithPhotoAsync: persistence failure for userId '{UserId}'", userId);
            return false;
        }
        catch (System.Data.Common.DbException ex)
        {
            _logger.LogError(ex, "SaveVocabQuizShowTextWithPhotoAsync: database error for userId '{UserId}'", userId);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogError(ex, "SaveVocabQuizShowTextWithPhotoAsync: invalid operation for userId '{UserId}'", userId);
            return false;
        }
    }

    /// <summary>
    /// Saves only the learner's Learning mode (docs/known-words-plan.md). A single-property
    /// update, so it cannot overwrite an unrelated change; no progress row is written.
    /// </summary>
    /// <returns>True when the mode is stored for that learner (also when it already was).</returns>
    public async Task<bool> SaveLearningModeAsync(string userId, LearningMode mode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || !Enum.IsDefined(mode))
        {
            _logger.LogWarning("SaveLearningModeAsync called with no learner or an unknown mode; nothing saved.");
            return false;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var profile = await db.UserProfiles.FirstOrDefaultAsync(p => p.Id == userId, ct);
            if (profile is null)
            {
                _logger.LogWarning("SaveLearningModeAsync: no profile for the learner; nothing saved.");
                return false;
            }
            if (profile.LearningMode == mode)
                return true;
            profile.LearningMode = mode;
            await db.SaveChangesAsync(ct);
            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
            _logger.LogInformation("Learning mode set to {Mode}.", mode);
            return true;
        }
        catch (Exception ex) when (ex is DbUpdateException or System.Data.Common.DbException or InvalidOperationException)
        {
            _logger.LogError(ex, "SaveLearningModeAsync: the mode was not saved.");
            return false;
        }
    }

    public async Task<int> DeleteAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            var profiles = await db.UserProfiles.ToListAsync();
            db.UserProfiles.RemoveRange(profiles);
            int result = await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in DeleteAsync");
            return -1;
        }
    }

    public async Task<int> DeleteAsync(UserProfile item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        try
        {
            db.UserProfiles.Remove(item);
            int result = await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in DeleteAsync");
            return -1;
        }
    }
}
