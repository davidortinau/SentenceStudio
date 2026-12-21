using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Study;

/// <summary>
/// <see cref="INativeStudyQueries"/> in plain SQL on the owner's device database. The lease is
/// not used: the device plan code owns its own atomicity, and every query here filters by owner.
/// </summary>
internal sealed class DeviceNativeStudyQueries(DeviceDatabases databases, ILogger<DeviceNativeStudyQueries> logger)
    : INativeStudyQueries
{
    private readonly DeviceStudyAccess _access = new(databases, logger);
    private readonly DeviceStudyDayQueries _day = new(databases, logger);

    public void RequireRegenerationSupport(NativeStudyScope scope)
    {
    }

    public Task<INativeStudyTransaction> BeginRegenerationAsync(
        NativeStudyScope scope, CancellationToken cancellationToken) =>
        Task.FromResult<INativeStudyTransaction>(NoTransaction.Instance);

    public async Task<NativeResourcePresence> GetResourcePresenceAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(GetResourcePresenceAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return default;
        var any = await connection.ExistsAsync(
            "SELECT 1 FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner", cancellationToken,
            ("@owner", owner)).ConfigureAwait(false);
        var own = any && await connection.ExistsAsync(
            "SELECT 1 FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"IsSmartResource\" = 0",
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return new(any, own);
    }

    public async Task<bool> HasVocabularyWordsAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(HasVocabularyWordsAsync), cancellationToken)
            .ConfigureAwait(false);
        return connection is not null && await connection.ExistsAsync(
            "SELECT 1 FROM \"VocabularyWord\" WHERE \"UserProfileId\" = @owner", cancellationToken,
            ("@owner", owner)).ConfigureAwait(false);
    }

    public Task<string?> GetTargetLanguageAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        _day.GetTargetLanguageAsync(owner, cancellationToken);

    public Task<bool> HasStudyContentAsync(
        NativeStudyScope scope, string owner, string language, CancellationToken cancellationToken) =>
        _day.HasStudyContentAsync(owner, language, cancellationToken);

    public Task<NativeStudyProfile?> GetStudyProfileAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        _day.GetStudyProfileAsync(owner, cancellationToken);

    public Task<IReadOnlyList<string>> ContentLanguagesAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken) =>
        _day.ContentLanguagesAsync(owner, cancellationToken);

    public async Task<IReadOnlyList<NativeNumberMasteryRow>> GetKoreanNumberMasteryAsync(
        NativeStudyScope scope, string owner, CancellationToken cancellationToken)
    {
        await using var connection = await _access.OpenAsync(owner, nameof(GetKoreanNumberMasteryAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return [];
        return await connection.QueryAsync(
            """
            SELECT "ContextCode", "CorrectCount", "TotalCount", "DueDate" FROM "NumberMasteryProgress"
            WHERE "UserProfileId" = @owner AND "LanguageCode" = 'ko'
            """,
            reader => new NativeNumberMasteryRow(reader.Str("ContextCode"), reader.Int("CorrectCount"),
                reader.Int("TotalCount"), reader.Time("DueDate")),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetOwnedResourceTitlesAsync(
        NativeStudyScope scope, string owner, IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken)
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var connection = await _access.OpenAsync(owner, nameof(GetOwnedResourceTitlesAsync), cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
            return titles;
        // Chunked: a plan names a handful of resources, but the IN list is bounded all the same.
        foreach (var chunk in resourceIds.Chunk(500))
        {
            var (placeholders, args) = Sql.InList("id", chunk);
            var rows = await connection.QueryAsync(
                $"""
                SELECT "Id", "Title" FROM "LearningResource"
                WHERE "UserProfileId" = @owner AND "Id" IN ({placeholders})
                """,
                reader => (Id: reader.Str("Id"), Title: reader.StrOrNull("Title")), cancellationToken,
                [("@owner", owner), .. args]).ConfigureAwait(false);
            foreach (var (id, title) in rows)
                titles[id] = title!;
        }
        return titles;
    }

    public Task<IReadOnlyList<NativeStageChange>> GetStageChangesSinceAsync(
        NativeStudyScope scope, string owner, DateTime sinceUtc, CancellationToken cancellationToken) =>
        _day.GetStageChangesSinceAsync(owner, sinceUtc, cancellationToken);

    public Task<IReadOnlyList<SelfStudyRecent>> GetRecentSelfStudyAsync(
        NativeStudyScope scope, string owner, string language, int take, CancellationToken cancellationToken) =>
        _day.GetRecentSelfStudyAsync(owner, language, take, cancellationToken);

    public Task RecordSelfStudyAsync(
        NativeStudyScope scope, string owner, string id, string language, string resourceIds, string? skillId,
        DateTime now, CancellationToken cancellationToken) =>
        _day.RecordSelfStudyAsync(owner, id, language, resourceIds, skillId, now, cancellationToken);

    /// <summary>
    /// The Quick Start's skill, as the EF path's <c>SkillProfileRepository.SaveAsync</c> saves a
    /// new one: the owner's row, queued as a <c>row.upsert</c>. Empty when there is no owner.
    /// </summary>
    public async Task<string> SaveStarterSkillAsync(SkillProfile skill, string owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var database = await _access.DatabaseAsync(owner, nameof(SaveStarterSkillAsync), cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
            return string.Empty;
        var id = string.IsNullOrWhiteSpace(skill.Id) ? Guid.NewGuid().ToString() : skill.Id;
        var now = DateTime.UtcNow;
        await database.WriteAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(transaction,
                """
                INSERT INTO "SkillProfile" ("Id", "Title", "Description", "Language", "UserProfileId", "CreatedAt", "UpdatedAt", "IsArchived")
                VALUES (@id, @title, @description, @language, @owner, @now, @now, 0)
                """, cancellationToken,
                ("@id", id), ("@title", skill.Title), ("@description", skill.Description),
                ("@language", skill.Language), ("@owner", owner), ("@now", now)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "SkillProfile", id,
                [("UserProfileId", owner), ("Title", skill.Title), ("Description", skill.Description),
                 ("Language", skill.Language), ("IsArchived", false), ("CreatedAt", now), ("UpdatedAt", now)],
                now, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return id;
    }

    private sealed class NoTransaction : INativeStudyTransaction
    {
        public static readonly NoTransaction Instance = new();

        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
