using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Device.Study;

/// <summary>
/// <see cref="IStudyDayStore"/> on the owner's device database, for the shared Study page on a
/// device host (the MAUI apps): the same SQL the native Study screen reads
/// (<see cref="DeviceStudyDayQueries"/>), and the same rules as the web's
/// (<see cref="StudyDayData"/>, <see cref="StudyLanguageChoices"/>). The Recent write queues its row
/// for sync (SelfStudyRecent is device-writable, docs/sync-contract.md).
/// </summary>
internal sealed class DeviceStudyDayStore(DeviceDatabases databases, ILogger<DeviceStudyDayStore> logger) : IStudyDayStore
{
    private readonly DeviceStudyDayQueries queries = new(databases, logger);
    public async Task<StudyLanguageMenu?> GetLanguageMenuAsync(string? owner, CancellationToken cancellationToken = default)
    {
        if (!DeviceStudyAccess.IsUsable(owner))
            return null;
        var profile = await queries.GetStudyProfileAsync(owner!, cancellationToken).ConfigureAwait(false);
        if (profile is null)
            return null;
        var content = await queries.ContentLanguagesAsync(owner!, cancellationToken).ConfigureAwait(false);
        return StudyLanguageChoices.Menu(profile.TargetLanguage, profile.TargetLanguages, profile.NativeLanguage, content);
    }

    public Task<bool> HasStudyContentAsync(string owner, string language, CancellationToken cancellationToken = default) =>
        queries.HasStudyContentAsync(owner, language, cancellationToken);

    public async Task<StudyDayCounts> ReadTodayAsync(string owner, DateTime dayStartUtc, CancellationToken cancellationToken = default)
    {
        var changes = await queries.GetStageChangesSinceAsync(owner, dayStartUtc, cancellationToken)
            .ConfigureAwait(false);
        return StudyDayData.Today(changes.Select(change => (change.WordId, change.From, change.To, change.At)));
    }

    public async Task<ImmutableArray<SelfStudyRecentEntry>> ReadRecentInTargetLanguageAsync(
        string owner, int take, CancellationToken cancellationToken = default)
    {
        var language = await queries.GetTargetLanguageAsync(owner, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(language))
            return [];
        var rows = await queries.GetRecentSelfStudyAsync(owner, language, take, cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => new SelfStudyRecentEntry(row.Id, [.. row.ResourceIdList], row.SkillId, row.LastStudiedAt))];
    }

    public async Task<(SelfStudyRecentEntry Entry, string Language)?> RecordSelfStudyAsync(
        string owner, IEnumerable<string>? resourceIds, string? skillId, DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var resources = resourceIds?.ToArray() ?? [];
        var stored = SyncIds.SelfStudyResourceIds(resources);
        var skill = string.IsNullOrWhiteSpace(skillId) ? null : skillId.Trim();
        if (stored.Length == 0 && skill is null)
            return null;
        var language = await queries.GetTargetLanguageAsync(owner, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(language))
            return null;
        var id = SyncIds.SelfStudyRecent(owner, language, resources, skill);
        await queries.RecordSelfStudyAsync(owner, id, language, stored, skill, nowUtc, cancellationToken)
            .ConfigureAwait(false);
        return (new SelfStudyRecentEntry(
            id, [.. stored.Split(',', StringSplitOptions.RemoveEmptyEntries)], skill, nowUtc), language);
    }
}
