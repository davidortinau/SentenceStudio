using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.WebUI.Services;

/// <summary>
/// What <see cref="MaterialAdding"/> needs on the web and in the MAUI apps: the stores the shared pages use (the
/// server's, or the device's), and a video's title and captions as the import page reads them. Every call is for the
/// learner who is signed in, and is refused for anybody else.
/// </summary>
public sealed class ActivityMaterialSource(
    ILearningResourceAppStore resources,
    IUserProfileAppStore profiles,
    IYouTubeImportService youTube,
    TranscriptFormattingService formatting,
    IPreferencesService preferences,
    ILogger<ActivityMaterialSource> logger) : IActivityMaterialSource
{
    public Task<string?> TargetLanguageAsync(string owner, CancellationToken cancellationToken) =>
        ForOwnerAsync(owner, async () => (await profiles.GetByIdAsync(owner))?.TargetLanguage, cancellationToken);

    public Task<bool> HasWordsAsync(string owner, CancellationToken cancellationToken) =>
        ForOwnerAsync(owner, async () => (await resources.GetVocabularyWordsInTargetLanguageAsync(owner, cancellationToken)).Count > 0, cancellationToken);

    public Task<string?> VideoTitleAsync(string owner, string link, CancellationToken cancellationToken) =>
        ForOwnerAsync(owner, async () => (string?)(await youTube.GetVideoMetadataAsync(link, cancellationToken)).Title, cancellationToken);

    public Task<IReadOnlyList<TranscriptTrack>> CaptionsAsync(string owner, string link, CancellationToken cancellationToken) =>
        ForOwnerAsync<IReadOnlyList<TranscriptTrack>>(owner, async () => await youTube.GetAvailableTranscriptsAsync(link, cancellationToken), cancellationToken);

    public Task<string> ReadCaptionsAsync(string owner, TranscriptTrack track, CancellationToken cancellationToken) =>
        ForOwnerAsync(owner, async () => formatting.SmartCleanup(await youTube.DownloadTranscriptTextAsync(track, cancellationToken), track.LanguageCode), cancellationToken);

    public async Task<string?> SaveAsync(string owner, LearningResource resource, IReadOnlyList<VocabularyWord> words, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        // One write: leaving the page does not stop it halfway.
        var saved = await resources.CreateOwnedResourceWithVocabularyAsync(resource, words, owner, CancellationToken.None);
        if (saved.Status == ResourceCreationStatus.AlreadyExists && words.Count > 0 && !await HasWordsAsync(owner, CancellationToken.None))
        {
            // The start's list is there but its words are not: the store keeps one list with that tag for each language.
            resource.Tags = null;
            saved = await resources.CreateOwnedResourceWithVocabularyAsync(resource, words, owner, CancellationToken.None);
        }
        if (saved.Status == ResourceCreationStatus.Success)
            return saved.ResourceId;
        logger.LogWarning("A resource for an activity was not saved: {Status}.", saved.Status);
        return null;
    }

    private async Task<T> ForOwnerAsync<T>(string owner, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        T found;
        try
        {
            found = await read();
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            // A request that ran out of time was not canceled by anybody: it failed.
            throw new TimeoutException("There was no answer in time.", error);
        }
        RequireOwner(owner);
        return found;
    }

    private void RequireOwner(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner) || preferences.Get(ActiveProfile.PreferenceKey, string.Empty) != owner)
            throw new UnauthorizedAccessException("What an activity needs is added only for the learner who is signed in.");
    }
}
