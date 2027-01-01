using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.Library;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary>
/// The start on the learner's device database: everything in one write with its queued changes, so Study has
/// the words at once and the server gets them with the next sync.
/// </summary>
public sealed class DeviceStartStore(DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceStartStore> logger)
    : IStartStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<StartAccount?> LookAsync(
        string owner, IReadOnlyCollection<string> draftResourceIds, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(LookAsync), cancellationToken).ConfigureAwait(false);
        if (connection is null)
            return null;
        var profile = await connection.FirstOrDefaultAsync("SELECT * FROM \"UserProfile\" WHERE \"Id\" = @owner",
            DeviceRows.ReadUserProfile, cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var words = await connection.CountAsync("SELECT COUNT(*) FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner",
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var settings = await connection.QueryAsync(
            """SELECT "Value" FROM "LearnerSetting" WHERE "UserProfileId" = @owner AND "Id" = @finished""", r => r.StrOrNull("Value"), cancellationToken,
            ("@owner", owner), ("@finished", SyncIds.LearnerSetting(owner, LearnerSettings.AllLanguages, LearnerSettings.StartFinished))).ConfigureAwait(false);
        var traces = (StartTrace)await connection.CountAsync(StartTraces.Sql(no: "0"), cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        var (ids, args) = Sql.InList("id", draftResourceIds.ToArray());
        var saved = draftResourceIds.Count > 0 && await connection.ExistsAsync(
            $"SELECT 1 FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"Id\" IN ({ids})", cancellationToken,
            [("@owner", owner), .. args]).ConfigureAwait(false);
        return new StartAccount(profile?.Name, profile?.NativeLanguage, profile?.TargetLanguage, profile?.CreatedAt, (int)words,
            traces != StartTrace.None || profile is not null && StartTraces.Edited(profile), settings.Contains(LearnerSettings.Yes), saved, traces);
    }

    public async Task SaveAsync(StartSave save, CancellationToken cancellationToken = default)
    {
        var database = await _access.DatabaseAsync(save.Owner, nameof(SaveAsync), cancellationToken).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("The start is saved only for the signed-in learner.");
        await database.WriteAsync(async (connection, transaction) =>
        {
            var at = TimeProvider.System.GetUtcNow().UtcDateTime;
            if (save.Profile is { } profile)
                await SaveProfileAsync(connection, transaction, save, profile, at, cancellationToken).ConfigureAwait(false);
            else if (save.Languages is { } languages)
                await SaveLanguagesAsync(connection, transaction, save, languages, at, cancellationToken).ConfigureAwait(false);
            if (save.Skill is { } skill)
                await SaveSkillAsync(connection, transaction, save, skill, at, cancellationToken).ConfigureAwait(false);
            foreach (var resource in save.Resources)
                await SaveResourceAsync(connection, transaction, save, resource, cancellationToken).ConfigureAwait(false);
            if (save.Finished)
                await AddSettingAsync(connection, transaction, save.Owner, LearnerSettings.AllLanguages,
                    LearnerSettings.StartFinished, LearnerSettings.Yes, at, at, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(AddedLevelsAsync), cancellationToken).ConfigureAwait(false);
        return connection is null ? new HashSet<int>() : LevelWords.Added(language, await connection.QueryAsync(
            """SELECT "Tags" FROM "LearningResource" WHERE "UserProfileId" = @owner AND "Tags" LIKE '%-level-%'""", r => r.StrOrNull("Tags"), cancellationToken,
            ("@owner", owner)).ConfigureAwait(false));
    }

    private static async Task SaveProfileAsync(SqliteConnection connection, SqliteTransaction transaction, StartSave save,
        StartProfile profile, DateTime at, CancellationToken cancellationToken)
    {
        var stored = await ProfileAsync(connection, transaction, save, at, cancellationToken).ConfigureAwait(false);
        await DeviceUserProfileStore.UpdateProfileFieldsAsync(connection, transaction, stored, at,
            [("Name", profile.Name), ("NativeLanguage", profile.NativeLanguage), ("TargetLanguage", profile.TargetLanguage),
             ("DisplayLanguage", profile.DisplayLanguage), ("PreferredSessionMinutes", profile.SessionMinutes),
             ("TargetCEFRLevel", profile.Level)], cancellationToken).ConfigureAwait(false);
        // At the start of time, so a level chosen anywhere wins a sync.
        await AddSettingAsync(connection, transaction, save.Owner, save.Language, LearnerSettings.CurrentLevel,
            new LanguageLevel(LanguageLevelScales.Cefr, profile.Level).Stored, LearnerLevelRules.ChangedAt, at, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SaveLanguagesAsync(SqliteConnection connection, SqliteTransaction transaction, StartSave save,
        StartLanguages languages, DateTime at, CancellationToken cancellationToken)
    {
        var stored = await ProfileAsync(connection, transaction, save, at, cancellationToken).ConfigureAwait(false);
        var edits = new List<(string Column, object? Value)>();
        if (string.IsNullOrWhiteSpace(stored.NativeLanguage))
            edits.Add(("NativeLanguage", languages.NativeLanguage));
        if (string.IsNullOrWhiteSpace(stored.TargetLanguage))
            edits.Add(("TargetLanguage", languages.TargetLanguage));
        await DeviceUserProfileStore.UpdateProfileFieldsAsync(connection, transaction, stored, at, edits, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<UserProfile> ProfileAsync(SqliteConnection connection, SqliteTransaction transaction, StartSave save,
        DateTime at, CancellationToken cancellationToken)
    {
        var stored = await DeviceUserProfileStore.ReadProfileAsync(connection, transaction, save.Owner, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            stored = new UserProfile { Id = save.Owner, Email = save.Email, CreatedAt = at, NativeLanguage = "", TargetLanguage = "" };
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "UserProfile" ("Id", "Email", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "CreatedAt")
                VALUES (@id, @email, '', '', @minutes, @at)
                """, cancellationToken, ("@id", save.Owner), ("@email", save.Email), ("@minutes", stored.PreferredSessionMinutes), ("@at", at)).ConfigureAwait(false);
        }
        return stored;
    }

    /// <summary>A setting's row where the learner has none; one that is there stands.</summary>
    private static async Task AddSettingAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string language, string name, string value, DateTime changedAt, DateTime queuedAt, CancellationToken cancellationToken)
    {
        var id = SyncIds.LearnerSetting(owner, language, name);
        if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"LearnerSetting\" WHERE \"Id\" = @id", cancellationToken, ("@id", id)).ConfigureAwait(false))
            return;
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "LearnerSetting" ("Id", "UserProfileId", "Language", "Name", "Value", "UpdatedAt")
            VALUES (@id, @owner, @language, @name, @value, @at)
            """, cancellationToken, ("@id", id), ("@owner", owner), ("@language", language), ("@name", name), ("@value", value),
            ("@at", changedAt)).ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "LearnerSetting", id,
            [("Id", id), ("UserProfileId", owner), ("Language", language), ("Name", name), ("Value", value), ("UpdatedAt", changedAt)],
            queuedAt, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SaveSkillAsync(SqliteConnection connection, SqliteTransaction transaction, StartSave save,
        SkillProfile skill, DateTime at, CancellationToken cancellationToken)
    {
        if (await connection.ExistsAsync(transaction,
                "SELECT 1 FROM \"SkillProfile\" WHERE \"UserProfileId\" = @owner AND lower(trim(\"Language\")) = @key", cancellationToken,
                ("@owner", save.Owner), ("@key", DeviceStoreAccess.LanguageKey(save.Language))).ConfigureAwait(false))
            return;
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "SkillProfile" ("Id", "Title", "Description", "Language", "UserProfileId", "IsArchived", "CreatedAt", "UpdatedAt")
            VALUES (@id, @title, @description, @language, @owner, 0, @at, @at)
            """, cancellationToken, ("@id", skill.Id), ("@title", skill.Title), ("@description", skill.Description),
            ("@language", skill.Language), ("@owner", save.Owner), ("@at", at)).ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, save.Owner, "SkillProfile", skill.Id,
            [("Id", skill.Id), ("Title", skill.Title), ("Description", skill.Description), ("Language", skill.Language),
             ("UserProfileId", save.Owner), ("IsArchived", false), ("CreatedAt", at), ("UpdatedAt", at)], at, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SaveResourceAsync(SqliteConnection connection, SqliteTransaction transaction, StartSave save,
        StartResource made, CancellationToken cancellationToken)
    {
        if (await connection.ExistsAsync(transaction, "SELECT 1 FROM \"LearningResource\" WHERE \"Id\" = @id", cancellationToken,
                ("@id", made.Resource.Id)).ConfigureAwait(false))
            return;
        var own = await connection.QueryAsync(transaction,
            $"SELECT w.\"Id\", w.\"TargetLanguageTerm\", w.\"NativeLanguageTerm\" FROM \"VocabularyWord\" w WHERE {DeviceStoreAccess.MetWord("w")}",
            r => (r.Str("Id"), r.StrOrNull("TargetLanguageTerm"), r.StrOrNull("NativeLanguageTerm")), cancellationToken,
            ("@owner", save.Owner), ("@key", DeviceStoreAccess.LanguageKey(save.Language))).ConfigureAwait(false);
        var (owned, words, links) = (new OwnWords(own), new List<VocabularyWord>(), new List<string>());
        foreach (var word in made.Words)
        {
            if (owned.Find(word) is { } there)
                links.Add(there);
            else
                words.Add(word);
        }
        if (await DeviceLibraryWrites.InsertResourceAsync(connection, transaction, save.Owner, made.Resource, words, links.Distinct().ToArray(), cancellationToken,
                besideAnotherStarter: true).ConfigureAwait(false) is var status and not ResourceCreationStatus.Success)
            throw new InvalidOperationException($"The start's resource was not saved ({status}).");
    }
}
