using SentenceStudio.Data;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// The learner's lookup history: what Reading and Writing record and the Recent lookups screen
/// shows. An interface, not the shared repository, so the device build references no EF code
/// (NativeAOT compiles whatever a registered type can reach; docs/nativeaot-phase5.md).
/// </summary>
public interface INativeLookupStore
{
    Task<VocabularyLookupRecordStatus> RecordAsync(
        string expectedOwner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default);

    Task<VocabularyLookupPage> GetRecentAsync(
        string expectedOwner, int limit = VocabularyLookupRepository.DefaultLimit,
        CancellationToken cancellationToken = default);

    Task<ResourceVocabularyWriteStatus> AddToVocabularyAsync(
        string expectedOwner, string lookupId, string resourceId, CancellationToken cancellationToken = default);
}

/// <summary>A Learning Resource's study history (issue #219), for the same reason an interface.</summary>
public interface INativeResourceStudySummaries
{
    Task<ResourceStudySummary?> GetAsync(
        string? userProfileId, string? resourceId, CancellationToken cancellationToken = default);
}

/// <summary>The EF build's lookup history: the shared repository.</summary>
internal sealed class EfNativeLookupStore(VocabularyLookupRepository repository) : INativeLookupStore
{
    public Task<VocabularyLookupRecordStatus> RecordAsync(
        string expectedOwner, VocabularyLookupEntry entry, CancellationToken cancellationToken = default) =>
        repository.RecordAsync(expectedOwner, entry, cancellationToken);

    public Task<VocabularyLookupPage> GetRecentAsync(
        string expectedOwner, int limit = VocabularyLookupRepository.DefaultLimit,
        CancellationToken cancellationToken = default) =>
        repository.GetRecentAsync(expectedOwner, limit, cancellationToken);

    public Task<ResourceVocabularyWriteStatus> AddToVocabularyAsync(
        string expectedOwner, string lookupId, string resourceId, CancellationToken cancellationToken = default) =>
        repository.AddToVocabularyAsync(expectedOwner, lookupId, resourceId, cancellationToken);
}

/// <summary>The EF build's study history: the shared service.</summary>
internal sealed class EfNativeResourceStudySummaries(ResourceStudySummaryService service) : INativeResourceStudySummaries
{
    public Task<ResourceStudySummary?> GetAsync(
        string? userProfileId, string? resourceId, CancellationToken cancellationToken = default) =>
        service.GetAsync(userProfileId, resourceId, cancellationToken);
}
