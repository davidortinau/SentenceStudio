using SentenceStudio.Services;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// <see cref="IContentImportCommitter"/> on the device: <see cref="DeviceContentImport"/> for the
/// signed-in learner. A commit whose owner changed during the write is reported as refused.
/// </summary>
public sealed class DeviceContentImportCommitter(DeviceContentImport import, IUserScopeProvider scope)
    : IContentImportCommitter
{
    public Task EnrichPreviewWithDuplicateInfoAsync(ContentImportPreview preview, CancellationToken ct = default) =>
        import.EnrichAsync(Owner(), preview, ct);

    public async Task<ContentImportResult> CommitImportAsync(ContentImportCommit commit, CancellationToken ct = default) =>
        (await import.CommitAsync(Owner(), commit, ct).ConfigureAwait(false)).Result
        ?? throw new UnauthorizedAccessException("The signed-in learner changed while the import was saved.");

    private string Owner() => scope.TryGetUserProfileId(out var owner)
        ? owner
        : throw new UnauthorizedAccessException("Content import requires a signed-in learner.");
}
