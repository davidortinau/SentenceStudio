using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>
/// What <see cref="MaterialAdding"/> needs on a device: the owner's resources and words from the device's data, and
/// a video's title and captions as YouTube import reads them. Nothing of it runs on the thread that draws.
/// </summary>
public sealed class NativeActivityMaterialSource(
    INativeResourceStore resources,
    ILearningResourceStore learning,
    INativeYouTubeImport youTube,
    NativePendingWrites pendingWrites,
    ILogger<NativeActivityMaterialSource> logger) : IActivityMaterialSource
{
    public Task<string?> TargetLanguageAsync(string owner, CancellationToken cancellationToken) =>
        Task.Run(() => resources.GetOwnerTargetLanguageAsync(owner, cancellationToken), cancellationToken);

    public Task<bool> HasWordsAsync(string owner, CancellationToken cancellationToken) =>
        Task.Run(async () => (await learning.GetVocabularyWordsInTargetLanguageAsync(owner, cancellationToken)).Count > 0, cancellationToken);

    public Task<string?> VideoTitleAsync(string owner, string link, CancellationToken cancellationToken) =>
        Task.Run(() => youTube.GetVideoTitleAsync(owner, link, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<TranscriptTrack>> CaptionsAsync(string owner, string link, CancellationToken cancellationToken) =>
        Task.Run(() => youTube.GetTracksAsync(owner, link, cancellationToken), cancellationToken);

    public Task<string> ReadCaptionsAsync(string owner, TranscriptTrack track, CancellationToken cancellationToken) =>
        Task.Run(() => youTube.DownloadTranscriptAsync(owner, track, cancellationToken), cancellationToken);

    public Task<string?> SaveAsync(string owner, LearningResource resource, IReadOnlyList<VocabularyWord> words, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        // One write: leaving the page does not stop it halfway.
        var saved = await resources.CreateAsync(owner, new NativeResourceDraft(resource.Title ?? string.Empty, resource.Description, resource.Tags,
            MediaType: resource.MediaType, Language: resource.Language, MediaUrl: resource.MediaUrl, Transcript: resource.Transcript,
            StagedVocabulary: [.. words.Select(word => new NativeResourceVocabularyRow(word.Id, word.TargetLanguageTerm ?? string.Empty,
                word.NativeLanguageTerm ?? string.Empty, word.LexicalUnitType, Language: word.Language))]), CancellationToken.None);
        if (saved is not { Result: NativeResourceMutationResult.Success, ResourceId: { } id })
        {
            logger.LogWarning("A resource for an activity was not saved: {Result}.", saved.Result);
            return null;
        }
        pendingWrites.MarkPending(owner);
        return id;
    }, CancellationToken.None);
}
