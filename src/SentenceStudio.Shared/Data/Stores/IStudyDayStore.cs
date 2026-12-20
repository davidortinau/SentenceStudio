using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Data.Stores;

/// <summary>
/// The Study page's own reads and its one write (the Recent list), for the shared Razor page. The
/// web keeps the EF version (<see cref="EfStudyDayStore"/>, over <see cref="StudyDayData"/> and
/// <see cref="StudyLanguageChoices"/>); a device answers in plain SQL on the owner's database and
/// queues the Recent write for sync. An absent owner reads nothing and writes nothing.
/// </summary>
public interface IStudyDayStore
{
    /// <summary>The owner's language switch; null for an absent owner or one with no profile here.</summary>
    Task<StudyLanguageMenu?> GetLanguageMenuAsync(string? owner, CancellationToken cancellationToken = default);

    /// <summary>A resource of the owner's own (not a smart list), a skill, or a word in <paramref name="language"/>.</summary>
    Task<bool> HasStudyContentAsync(string owner, string language, CancellationToken cancellationToken = default);

    /// <summary>Today's counts from the owner's stage changes since <paramref name="dayStartUtc"/>, target language only.</summary>
    Task<StudyDayCounts> ReadTodayAsync(string owner, DateTime dayStartUtc, CancellationToken cancellationToken = default);

    /// <summary>The owner's Recent combinations in their target language, last used first.</summary>
    Task<ImmutableArray<SelfStudyRecentEntry>> ReadRecentInTargetLanguageAsync(
        string owner, int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a Self study start in the owner's target language (<see cref="StudyDayData.RecordSelfStudyAsync"/>):
    /// null when there is nothing to record, else the row as stored and its language.
    /// </summary>
    Task<(SelfStudyRecentEntry Entry, string Language)?> RecordSelfStudyAsync(
        string owner, IEnumerable<string>? resourceIds, string? skillId, DateTime nowUtc,
        CancellationToken cancellationToken = default);
}

/// <summary><see cref="IStudyDayStore"/> on EF, one context per call (the page outlives a scope).</summary>
public sealed class EfStudyDayStore(IServiceScopeFactory scopes) : IStudyDayStore
{
    public Task<StudyLanguageMenu?> GetLanguageMenuAsync(string? owner, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyLanguageChoices.ForOwnerAsync(db, owner, cancellationToken));

    public Task<bool> HasStudyContentAsync(string owner, string language, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyLanguageChoices.HasStudyContentAsync(db, owner, language, cancellationToken));

    public Task<StudyDayCounts> ReadTodayAsync(string owner, DateTime dayStartUtc, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyDayData.ReadTodayAsync(db, owner, dayStartUtc, cancellationToken));

    public Task<ImmutableArray<SelfStudyRecentEntry>> ReadRecentInTargetLanguageAsync(
        string owner, int take, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyDayData.ReadRecentInTargetLanguageAsync(db, owner, take, cancellationToken));

    public Task<(SelfStudyRecentEntry Entry, string Language)?> RecordSelfStudyAsync(
        string owner, IEnumerable<string>? resourceIds, string? skillId, DateTime nowUtc,
        CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyDayData.RecordSelfStudyAsync(db, owner, resourceIds, skillId, nowUtc, cancellationToken));

    private async Task<T> WithContextAsync<T>(Func<ApplicationDbContext, Task<T>> read)
    {
        using var scope = scopes.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }
}
