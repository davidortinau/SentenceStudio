namespace SentenceStudio.Services;

/// <summary>
/// The writing half of a content import: duplicate marking against the learner's words and the
/// commit. The server and web answer it on the EF database; a device with its own database answers it
/// there.
/// </summary>
public interface IContentImportCommitter
{
    Task EnrichPreviewWithDuplicateInfoAsync(ContentImportPreview preview, CancellationToken ct = default);

    Task<ContentImportResult> CommitImportAsync(ContentImportCommit commit, CancellationToken ct = default);
}
