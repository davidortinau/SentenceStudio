using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Features.WordMountain;

internal enum MountainView { BySource, ByPractice }

/// <summary>What is lit: nothing chosen, one source's words, the ones not known yet, or given words (today's).</summary>
internal enum MountainChoice { All, Source, NotKnown, Words }

/// <summary>
/// The Library's "Your mountain" without a screen, the same on the native heads: the words, the view, what is
/// lit, the picked word, and sorting the words that have no source. The words are read off the UI thread; the
/// last picture stays while they are read again, and is only replaced when a word changed. Changes are raised on
/// the thread that made them; a head marshals them.
/// </summary>
internal class MountainBrowser(IServiceScopeFactory scopes, INativeResourceStore store, DeviceUserScopeProvider userScope,
    NativePendingWrites pendingWrites, ILogger<MountainBrowser> logger) : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<MountainWord>? _words;
    private string? _owner;
    private long _reading;
    private bool _disposed;

    internal event Action? Changed;

    /// <summary>The words in the order of the view; null until they were read once.</summary>
    internal Mountain? Mountain { get; private set; }

    internal bool IsLoading { get; private set; }

    /// <summary>The words could not be read and there is no earlier picture.</summary>
    internal bool HasFailed { get; private set; }

    internal MountainView View { get; private set; }
    internal MountainChoice Choice { get; private set; }
    internal string? Source { get; private set; }
    internal MountainLight Light { get; private set; } = MountainLight.All;

    /// <summary>The picked word's place in <see cref="Mountain"/>, or -1.</summary>
    internal int Picked { get; private set; } = -1;

    internal MountainWord? PickedWord => Mountain is { } mountain && Picked >= 0 && Picked < mountain.Words.Count ? mountain.Words[Picked] : null;

    /// <summary>The words "Bring 10 old ones back up" takes.</summary>
    internal IReadOnlyList<string> OldOnes { get; private set; } = [];

    /// <summary>What is behind the words not sorted; null while the sorting page is closed or reads.</summary>
    internal MountainUnsorted? Unsorted { get; private set; }

    /// <summary>The resources words can be put in: the learner's own, in the language studied.</summary>
    internal IReadOnlyList<NativeResourceItem> Targets { get; private set; } = [];

    internal bool IsSorting { get; private set; }
    internal bool IsSaving { get; private set; }

    /// <summary>A text key for what went wrong, or null.</summary>
    internal string? NoticeKey { get; private set; }

    /// <summary>What was done: how many words went into which resource.</summary>
    internal (int Words, string Resource)? Put { get; private set; }

    /// <summary>Reads the words the first time; later the picture is there at once.</summary>
    internal Task OpenAsync(string owner) => _words is not null && _owner == owner ? Task.CompletedTask : ReadAsync(owner);

    /// <summary>After a sync, a session or a change in the Library: the same words leave everything as it is.</summary>
    internal Task RefreshAsync(string owner) => ReadAsync(owner);

    /// <summary>Another language or learner: nothing of the last one may show.</summary>
    internal void Reset()
    {
        Interlocked.Increment(ref _reading);
        (_words, _owner, Mountain, Unsorted, OldOnes, Targets) = (null, null, null, null, [], []);
        (IsLoading, HasFailed, IsSorting, IsSaving, NoticeKey, Put) = (false, false, false, false, null, null);
        Choose(MountainChoice.All, null);
        Picked = -1;
        Raise();
    }

    private async Task ReadAsync(string owner)
    {
        if (_disposed || !Trusted(owner))
            return;
        // What was lit before the first read stays (LightWords).
        if (_owner is not null && _owner != owner)
            Reset();
        _owner = owner;
        var reading = Interlocked.Increment(ref _reading);
        if (_words is null)
        {
            (IsLoading, HasFailed) = (true, false);
            Raise();
        }
        try
        {
            var words = await OffUiAsync(async () =>
            {
                using var scope = scopes.CreateScope();
                return await scope.ServiceProvider.GetRequiredService<IMountainWordStore>().GetMountainWordsAsync(owner, _lifetime.Token);
            });
            if (reading != Volatile.Read(ref _reading) || _disposed || !Trusted(owner))
                return;
            (IsLoading, HasFailed) = (false, false);
            if (_words is null || !Same(_words, words))
            {
                _words = words;
                OldOnes = MountainPractice.OldOnes(words);
                Order();
            }
            Raise();
            if (IsSorting)
                await ReadUnsortedAsync(owner);
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The mountain's words could not be read.");
            if (reading != Volatile.Read(ref _reading) || _disposed)
                return;
            // An earlier picture is older, not wrong.
            (IsLoading, HasFailed) = (false, _words is null);
            Raise();
        }
    }

    // The store gives no order, so the words are compared by ID.
    private static bool Same(IReadOnlyList<MountainWord> before, IReadOnlyList<MountainWord> now)
    {
        if (before.Count != now.Count)
            return false;
        var known = before.ToDictionary(word => word.Id, StringComparer.Ordinal);
        return now.All(word => known.TryGetValue(word.Id, out var other) && other == word);
    }

    private void Order()
    {
        if (_words is not { } words)
            return;
        var picked = PickedWord?.Id;
        var mountain = View == MountainView.BySource
            ? Mountain.BySource(words) : Mountain.ByPractice(words);
        Mountain = mountain;
        Picked = picked is null ? -1 : mountain.IndexOf(picked);
        // A source whose last word moved elsewhere has no button to put it out with.
        if (Choice == MountainChoice.Source && mountain.Sources.All(source => source.Source != Source)
            || Choice == MountainChoice.Words && mountain.Count(Light).Met == 0)
            Choose(MountainChoice.All, null);
    }

    // ------------------------------------------------------------------ looking

    internal void Show(MountainView view)
    {
        if (View == view)
            return;
        View = view;
        Choose(MountainChoice.All, null);
        Order();
        Raise();
    }

    /// <summary>A source's button lights its words; the lit one's puts it out.</summary>
    internal void LightSource(string? source)
    {
        if (Choice == MountainChoice.Source && Source == source)
            Choose(MountainChoice.All, null);
        else
            Choose(MountainChoice.Source, source);
        LeaveUnlit();
        Raise();
    }

    internal void LightNotKnown()
    {
        Choose(Choice == MountainChoice.NotKnown ? MountainChoice.All : MountainChoice.NotKnown, null);
        LeaveUnlit();
        Raise();
    }

    /// <summary>
    /// Lights these words by source and nothing else, as Study's mountain of today does; also before the words were
    /// read. They stay lit until something else is chosen or <see cref="ShowAll"/>.
    /// </summary>
    internal void LightWords(IEnumerable<string> wordIds)
    {
        View = MountainView.BySource;
        (Choice, Source, Light, Picked) = (MountainChoice.Words, null, MountainLight.These(wordIds), -1);
        Order();
        Raise();
    }

    /// <summary>Nothing is chosen any more: every word is lit.</summary>
    internal void ShowAll()
    {
        Choose(MountainChoice.All, null);
        Raise();
    }

    private void Choose(MountainChoice choice, string? source)
    {
        (Choice, Source) = (choice, source);
        Light = choice switch
        {
            MountainChoice.Source => MountainLight.Of(source),
            MountainChoice.NotKnown => MountainLight.NotKnown,
            _ => MountainLight.All,
        };
    }

    private void LeaveUnlit()
    {
        if (PickedWord is { } word && !Light.On(word))
            Picked = -1;
    }

    internal void Pick(int word)
    {
        if (word < 0 || word == Picked || Mountain is not { } mountain || word >= mountain.Words.Count)
            return;
        Picked = word;
        NoticeKey = null;
        Raise();
    }

    internal void Step(int by)
    {
        if (Mountain is { } mountain)
            Pick(mountain.Step(Picked, by, Light));
    }

    internal void ClosePicked()
    {
        if (Picked < 0)
            return;
        Picked = -1;
        NoticeKey = null;
        Raise();
    }

    internal void Notice(string? key)
    {
        NoticeKey = key;
        Raise();
    }

    // ------------------------------------------------------------------ sorting

    internal async Task OpenSortingAsync(string owner)
    {
        if (_disposed || !Trusted(owner))
            return;
        (IsSorting, Unsorted, NoticeKey, Put) = (true, null, null, null);
        Raise();
        await ReadUnsortedAsync(owner);
    }

    internal void CloseSorting()
    {
        (IsSorting, Unsorted, Targets, NoticeKey, Put) = (false, null, [], null, null);
        Raise();
    }

    private async Task ReadUnsortedAsync(string owner)
    {
        try
        {
            var unsorted = (_words ?? []).Where(word => word.Source is null).Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
            var (found, targets) = await OffUiAsync(async () =>
            {
                var catalog = await store.ListOwnedVocabularyAsync(owner, _lifetime.Token);
                var language = TargetLanguageScope.Normalize(await store.GetOwnerTargetLanguageAsync(owner, _lifetime.Token));
                var resources = await store.ListAsync(owner, _lifetime.Token);
                return (MountainUnsorted.From(catalog.Words.Where(word => unsorted.Contains(word.Id)).Select(word => (word.Id,
                        word.AssociatedResources.Select(resource => new MountainUnsorted.Resource(resource.Id, resource.Title, resource.MediaType, resource.IsSmartResource))))),
                    resources.Where(resource => resource.HasSource && TargetLanguageScope.Matches(resource.Language, language))
                        .OrderBy(resource => resource.Title, StringComparer.CurrentCulture).ToArray());
            });
            if (!IsSorting || _disposed || !Trusted(owner))
                return;
            (Unsorted, Targets) = (found, targets);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The resources behind the words not sorted could not be read.");
            NoticeKey = "NativeVocabulary_LoadFailed";
        }
        Raise();
    }

    /// <summary>Says where a resource is from, as its own form does; its other fields stay as they are stored.</summary>
    /// <returns>Whether it was saved; false also when another save was still running and nothing was done.</returns>
    internal Task<bool> SetSourceAsync(string owner, string resourceId, string kind) => SaveAsync(owner, async () =>
    {
        // A change made elsewhere between the read and the save is read again once.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (await store.GetAsync(owner, resourceId, _lifetime.Token) is not { OriginalContent: { } stored } resource)
                return false;
            var result = await store.SaveContentAsync(owner, resourceId, stored, new ResourceContentUpdate(resource.Title, resource.Description,
                resource.Tags, stored.MediaType, stored.Language, stored.MediaUrl, stored.Transcript, stored.Translation,
                WordSources.Known(kind)), _lifetime.Token);
            if (result != ResourceMetadataUpdateResult.Conflict)
                return result == ResourceMetadataUpdateResult.Success;
        }
        return false;
    });

    /// <summary>Puts the words of no resource in one, which then says where they are from.</summary>
    /// <returns>Whether any was put in and saved, as <see cref="SetSourceAsync"/>.</returns>
    internal Task<bool> PutInAsync(string owner, string resourceId)
    {
        if (Unsorted is not { WithoutResource: { Count: > 0 } words } || Targets.FirstOrDefault(target => target.Id == resourceId) is not { } target)
            return Task.FromResult(false);
        var added = 0;
        return SaveAsync(owner, async () =>
        {
            var result = await store.AttachVocabularyAsync(owner, resourceId, words, _lifetime.Token);
            added = result.Added;
            return result is { Result: NativeResourceMutationResult.Success, Added: > 0 };
        }, () => Put = (added, target.Title));
    }

    /// <param name="saved">What the page then shows; run where the state is changed, not where the store works.</param>
    private async Task<bool> SaveAsync(string owner, Func<Task<bool>> save, Action? saved = null)
    {
        if (_disposed || IsSaving || !Trusted(owner))
            return false;
        var isSaved = false;
        (IsSaving, NoticeKey, Put) = (true, null, null);
        Raise();
        try
        {
            isSaved = await OffUiAsync(save);
            if (isSaved)
            {
                pendingWrites.MarkPending(owner);
                saved?.Invoke();
            }
            else
                NoticeKey = "Mountain_ChangeFailed";
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A word's source could not be changed.");
            NoticeKey = "Mountain_ChangeFailed";
        }
        finally
        {
            IsSaving = false;
        }
        await ReadAsync(owner);
        return isSaved;
    }

    /// <summary>
    /// Why the word a head asked <paramref name="vocabulary"/> to open is not there, for the mountain to say once the
    /// head went back to it. Null is to leave Vocabulary as it is: the word is open (or its page says why not and offers
    /// to try again), another word took its place, or the list was closed meanwhile.
    /// </summary>
    internal static string? WhyNotOpened(VocabularyBrowser vocabulary, string wordId)
    {
        if (vocabulary.IsFormOpen)
            return vocabulary.OpenWordId == wordId && vocabulary.EditState.ErrorKey == "VocabWordEdit_NotFound" ? "VocabWordEdit_NotFound" : null;
        var list = vocabulary.ListState;
        // Closed while it opened, or another learner's by now.
        if (list.Blocked)
            return null;
        var isRead = list is { Loading: false, ErrorKey: null };
        return !isRead ? "NativeVocabulary_LoadFailed"
            : list.Catalog.Words.All(word => word.Id != wordId) ? "VocabWordEdit_NotFound" : null;
    }

    // ------------------------------------------------------------------

    private bool Trusted(string owner) => userScope.TryGetUserProfileId(out var active) && active == owner;

    private void Raise()
    {
        if (!_disposed)
            Changed?.Invoke();
    }

    /// <summary>Store work on a pool thread; a head comes back to its UI thread before the state changes.</summary>
    protected virtual Task<T> OffUiAsync<T>(Func<Task<T>> work) => Task.Run(work, _lifetime.Token);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Changed = null;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
