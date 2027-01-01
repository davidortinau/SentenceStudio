using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>A resource that does not say where its words are from, and how many words wait for it.</summary>
internal sealed record AndroidUnsortedResource(NativeResourceItem Resource, int Words);

/// <summary>
/// "Not sorted" on the mountain: the resources behind those words, each to be given one of the six kinds,
/// and the words of no resource, to be put in one. Which words are not sorted is the mountain's answer.
/// Used on the UI thread; the store works off it.
/// </summary>
internal sealed class AndroidMountainSort(
    INativeResourceStore store, IUserScopeProvider scope, NativePendingWrites pendingWrites, string owner, ILogger logger)
{
    private readonly HashSet<string> _chosen = [];

    internal event Action? Changed;

    /// <summary>Something was saved: the mountain and the lists are older than the store.</summary>
    internal event Action? Saved;

    internal bool IsLoading { get; private set; } = true;
    internal string? ErrorKey { get; private set; }

    /// <summary>The resource or, with words, the list of them that is being saved.</summary>
    internal bool IsSaving { get; private set; }

    internal IReadOnlyList<AndroidUnsortedResource> Resources { get; private set; } = [];
    internal IReadOnlyList<NativeVocabularyEntry> Words { get; private set; } = [];

    /// <summary>Where a word can be put: the resources that say where they are from.</summary>
    internal IReadOnlyList<NativeResourceItem> Targets { get; private set; } = [];

    internal bool IsChosen(string wordId) => _chosen.Contains(wordId);
    internal int ChosenCount => _chosen.Count;
    internal bool AllChosen => Words.Count > 0 && _chosen.Count == Words.Count;

    private bool IsOwner => scope.TryGetUserProfileId(out var current) && current == owner;

    /// <param name="mountain">The words as they are now.</param>
    internal async Task LoadAsync(IReadOnlyList<MountainWord> mountain, CancellationToken cancellationToken)
    {
        try
        {
            if (!IsOwner)
            {
                logger.LogWarning("Sorting refused: not the signed-in learner.");
                ErrorKey = "Mountain_ReadFailed";
                return;
            }
            var unsorted = mountain.Where(word => word.Source is null).Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
            var (items, catalog) = await Task.Run(async () => (await store.ListAsync(owner, cancellationToken),
                await store.ListOwnedVocabularyAsync(owner, cancellationToken)), cancellationToken);
            if (!IsOwner)
                return;
            var words = catalog.Words.Where(word => unsorted.Contains(word.Id)).ToList();
            var waiting = words.SelectMany(word => word.AssociatedResources).GroupBy(resource => resource.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
            Resources = items.Where(item => item is { HasSource: true, Source: null } && waiting.ContainsKey(item.Id))
                .Select(item => new AndroidUnsortedResource(item, waiting[item.Id]))
                .OrderByDescending(item => item.Words).ThenBy(item => item.Resource.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            Words = words.Where(word => !word.AssociatedResources.Any(resource => WordSources.Counts(resource.Id, resource.IsSmartResource)))
                .OrderBy(word => word.TargetTerm, StringComparer.CurrentCultureIgnoreCase).ToList();
            Targets = items.Where(item => item.Source is not null)
                .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            _chosen.IntersectWith(Words.Select(word => word.Id));
            ErrorKey = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "What is not sorted could not be read.");
            ErrorKey = "Mountain_ReadFailed";
        }
        finally
        {
            IsLoading = false;
            Changed?.Invoke();
        }
    }

    internal void Choose(string wordId, bool chosen)
    {
        if (!IsSaving && (chosen ? _chosen.Add(wordId) : _chosen.Remove(wordId)))
            Changed?.Invoke();
    }

    internal void ChooseAll(bool chosen)
    {
        if (IsSaving)
            return;
        _chosen.Clear();
        if (chosen)
            _chosen.UnionWith(Words.Select(word => word.Id));
        Changed?.Invoke();
    }

    /// <summary>Says where a resource is from, as its own form does.</summary>
    internal Task<bool> SetSourceAsync(string resourceId, string source, CancellationToken cancellationToken) => SaveAsync(async () =>
    {
        if (WordSources.Known(source) is not { } kind
            || await store.GetAsync(owner, resourceId, cancellationToken) is not { IsSmartResource: false } resource)
            return false;
        var original = resource.OriginalContent ?? new ResourceContentSnapshot(resource.OriginalMetadata, resource.MediaType,
            resource.Language, resource.MediaUrl, resource.Transcript, resource.Translation, resource.SourceKind);
        return await store.SaveContentAsync(owner, resourceId, original, new ResourceContentUpdate(
            original.Metadata.Title ?? string.Empty, original.Metadata.Description, original.Metadata.Tags, original.MediaType,
            original.Language, original.MediaUrl, original.Transcript, original.Translation, kind), cancellationToken)
            == ResourceMetadataUpdateResult.Success;
    }, "NativeResources_SaveError");

    /// <summary>Puts the chosen words in a resource. The ones that could not be stay chosen.</summary>
    /// <returns>How many were put there.</returns>
    internal async Task<int> PutInAsync(string resourceId, CancellationToken cancellationToken)
    {
        if (Targets.FirstOrDefault(item => item.Id == resourceId) is not { } target)
            return 0;
        var put = 0;
        var chosen = Words.Where(word => _chosen.Contains(word.Id)).ToList();
        await SaveAsync(async () =>
        {
            foreach (var word in chosen)
            {
                if (!IsOwner)
                    return false;
                if (!await PutInAsync(word, target, cancellationToken))
                    continue;
                _chosen.Remove(word.Id);
                put++;
            }
            return put == chosen.Count;
        }, "NativeVocabulary_BulkFailed", () => put > 0);
        return put;
    }

    private async Task<bool> PutInAsync(NativeVocabularyEntry word, NativeResourceItem target, CancellationToken cancellationToken)
    {
        if (word.Language is { Length: > 0 } language && language == target.Language)
            return await store.AttachVocabularyAsync(owner, target.Id, word.Id, language, cancellationToken)
                is NativeResourceMutationResult.Success or NativeResourceMutationResult.AlreadyPresent;
        // A word without a language of its own goes the way its own page saves it.
        if (await store.GetOwnedVocabularyAsync(owner, word.Id, cancellationToken) is not { } detail)
            return false;
        return await store.SaveOwnedVocabularyAsync(owner,
                detail.Draft with { ResourceIds = [.. detail.Draft.ResourceIds, target.Id] }, cancellationToken)
            is NativeVocabularySaveStatus.Saved or NativeVocabularySaveStatus.SavedSyncUnconfirmed;
    }

    private async Task<bool> SaveAsync(Func<Task<bool>> save, string failedKey, Func<bool>? wrote = null)
    {
        if (IsSaving || !IsOwner)
            return false;
        IsSaving = true;
        ErrorKey = null;
        Changed?.Invoke();
        var saved = false;
        try
        {
            saved = await Task.Run(save);
            if (!saved)
                ErrorKey = failedKey;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "A change from sorting was not saved.");
            ErrorKey = failedKey;
        }
        finally
        {
            IsSaving = false;
            if (saved || wrote?.Invoke() == true)
            {
                pendingWrites.MarkPending(owner);
                Saved?.Invoke();
            }
            Changed?.Invoke();
        }
        return saved;
    }
}
