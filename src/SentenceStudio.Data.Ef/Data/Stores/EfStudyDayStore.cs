using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Data.Stores;

/// <summary><see cref="IStudyDayStore"/> on EF, one context per call (the page outlives a scope).</summary>
public sealed class EfStudyDayStore(IServiceScopeFactory scopes) : IStudyDayStore
{
    public Task<StudyLanguageMenu?> GetLanguageMenuAsync(string? owner, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyLanguageQueries.ForOwnerAsync(db, owner, cancellationToken));

    public Task<bool> HasStudyContentAsync(string owner, string language, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyLanguageQueries.HasStudyContentAsync(db, owner, language, cancellationToken));

    public Task<StudyDayCounts> ReadTodayAsync(string owner, DateTime dayStartUtc, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyDayQueries.ReadTodayAsync(db, owner, dayStartUtc, cancellationToken));

    public Task<ImmutableArray<SelfStudyRecentEntry>> ReadRecentInTargetLanguageAsync(
        string owner, int take, CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyDayQueries.ReadRecentInTargetLanguageAsync(db, owner, take, cancellationToken));

    public Task<(SelfStudyRecentEntry Entry, string Language)?> RecordSelfStudyAsync(
        string owner, IEnumerable<string>? resourceIds, string? skillId, DateTime nowUtc,
        CancellationToken cancellationToken = default) =>
        WithContextAsync(db => StudyDayQueries.RecordSelfStudyAsync(db, owner, resourceIds, skillId, nowUtc, cancellationToken));

    private async Task<T> WithContextAsync<T>(Func<ApplicationDbContext, Task<T>> read)
    {
        using var scope = scopes.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }
}
