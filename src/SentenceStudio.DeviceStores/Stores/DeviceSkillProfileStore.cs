using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Stores;

/// <summary><see cref="ISkillProfileStore"/> in plain SQL on the owner's device database.</summary>
public sealed partial class DeviceSkillProfileStore(
    DeviceDatabases databases, IUserScopeProvider scope, ILogger<DeviceSkillProfileStore> logger)
    : ISkillProfileEditStore
{
    private readonly DeviceStoreAccess _access = new(databases, scope, logger);

    public async Task<List<SkillProfile>> ListInTargetLanguageAsync(
        string? userProfileId = null, CancellationToken cancellationToken = default)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, nameof(ListInTargetLanguageAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        var key = DeviceStoreAccess.LanguageKey(
            await DeviceStoreAccess.TargetLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false));
        return await connection.QueryAsync(
            """
            SELECT * FROM "SkillProfile"
            WHERE "UserProfileId" = @owner AND "IsArchived" = 0 AND (@key IS NULL OR lower(trim("Language")) = @key)
            """,
            DeviceRows.ReadSkillProfile, cancellationToken, ("@owner", owner), ("@key", key)).ConfigureAwait(false);
    }

    public Task<SkillProfile?> GetAsync(string skillId, string? userProfileId = null, bool includeArchived = false) =>
        GetCoreAsync(skillId, userProfileId, includeArchived, nameof(GetAsync));

    public Task<SkillProfile?> GetSkillProfileAsync(
        string skillID, string? userProfileId = null, bool includeArchived = false) =>
        GetCoreAsync(skillID, userProfileId, includeArchived, nameof(GetSkillProfileAsync));

    private async Task<SkillProfile?> GetCoreAsync(string skillId, string? userProfileId, bool includeArchived, string method)
    {
        var owner = _access.Resolve(userProfileId);
        await using var connection = await _access.OpenAsync(owner, method, default).ConfigureAwait(false);
        if (connection is null)
            return null;
        var skill = await connection.FirstOrDefaultAsync(
            """
            SELECT * FROM "SkillProfile"
            WHERE "Id" = @id AND "UserProfileId" = @owner AND (@archived = 1 OR "IsArchived" = 0)
            """,
            DeviceRows.ReadSkillProfile, default,
            ("@id", skillId), ("@owner", owner), ("@archived", includeArchived)).ConfigureAwait(false);
        if (skill is null)
            logger.LogWarning("{Method} refused a missing, unowned, or archived skill profile.", method);
        return skill;
    }
}
