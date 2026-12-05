using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Library's Resources page and resource form (source ApplicationController.EnsureResources
/// and the LearningResources partials) on the shared NativeResourcePresenter.
/// </summary>
internal sealed partial class NextApplicationController
{
    private NextResourcesBrowser? _resources;
    private (string Owner, int Count)? _resourceCount;

    internal NextResourcesBrowser? Resources => _resources is { IsOpen: true } resources ? resources : null;

    /// <summary>The Library's Resources count: the owner's last unfiltered list read.</summary>
    internal int? LibraryResourceCount =>
        _resourceCount is { } counted && LibraryOwner() == counted.Owner ? counted.Count : null;

    private bool IsLibraryPageOpen =>
        Skills is not null || Vocabulary is not null || IsLibraryPairsOpen || Resources is not null || IsImportOpen || IsYouTubeOpen;

    private NextResourcesBrowser? EnsureResources(string owner)
    {
        if (_services is null)
            return null;
        if (_resources is null)
        {
            var provider = _services.Provider;
            _resources = new NextResourcesBrowser(
                provider.GetRequiredService<NativeResourcePresenter>(),
                provider.GetService<NativeResourceStudyHistory>(),
                provider.GetRequiredService<ILogger<NextResourcesBrowser>>(),
                Text);
            _resources.Changed += OnResourcesChanged;
        }
        _resourceOwner = owner;
        return _resources;
    }

    private string? _resourceOwner;

    private void OnResourcesChanged()
    {
        if (_resources?.LoadedCount is { } count && _resourceOwner is { } owner && LibraryOwner() == owner)
            _resourceCount = (owner, count);
        Publish();
    }

    /// <summary>The Library's Resources row (source ApplicationController.OpenResources).</summary>
    internal void OpenResources()
    {
        if (_disposed || IsBusy || IsLibraryPageOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Resources navigation refused an absent or untrusted owner.");
            return;
        }
        if (EnsureResources(owner) is not { } resources)
            return;
        RunResources(resources.OpenListAsync);
    }

    /// <summary>The Library's Quick Add "Resource" tile: the list opens with the add form above it.</summary>
    internal void OpenResourceCreate()
    {
        if (_disposed || IsBusy || IsLibraryPageOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Resource add refused an absent or untrusted owner.");
            return;
        }
        if (EnsureResources(owner) is not { } resources)
            return;
        RunResources(async () =>
        {
            var open = resources.OpenListAsync();
            resources.OpenCreate();
            await open;
        });
    }

    internal void OpenResource(string id)
    {
        if (Resources is not { } resources || LibraryOwner() is null)
            return;
        RunResources(() => resources.OpenAsync(id));
    }

    internal void AddResource()
    {
        if (Resources is not { IsFormOpen: false } resources)
            return;
        resources.OpenCreate();
    }

    /// <summary>The stack popped the Resources list (Back): an open form closes with it.</summary>
    internal void CloseResources()
    {
        if (_resources is not { IsOpen: true } resources)
            return;
        resources.Close();
        RefreshLibraryCounts();
        Publish();
    }

    /// <summary>The stack popped the form only (Back leaves without saving).</summary>
    internal void CloseResourceForm()
    {
        _resources?.OnFormPopped();
        Publish();
    }

    /// <summary>A Resources action; the browser shows its own failures on the page.</summary>
    internal void RunResources(Func<Task> action)
    {
        if (_disposed || _resources is not { } resources)
            return;
        resources.RunSafelyAsync(action).Observe(error =>
        {
            _logger?.LogError(error, "Resources action failed.");
            Publish();
        });
    }

    /// <summary>The Library list reads the resource count with the other counts.</summary>
    private void RefreshResourceCount()
    {
        if (_disposed || LibraryOwner() is not { } owner || Resources is not null)
            return;
        if (EnsureResources(owner) is not { } resources)
            return;
        resources.RunSafelyAsync(resources.LoadListAsync).Observe(error =>
            _logger?.LogWarning(error, "Resources count could not be read."));
    }

    private void ReleaseResources()
    {
        _resourceCount = null;
        _resourceOwner = null;
        if (_resources is not { } resources)
            return;
        _resources = null;
        resources.Changed -= OnResourcesChanged;
        resources.Close();
        resources.Dispose();
    }
}
