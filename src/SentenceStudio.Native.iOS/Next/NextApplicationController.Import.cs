using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Library's Import Content page (source ApplicationController.Import) on the shared
/// ImportContentCoordinator, pushed on the Library stack from the Quick Add tile.
/// </summary>
internal sealed partial class NextApplicationController
{
    private ImportContentCoordinator? _import;
    private long _importToastClosedId;

    internal ImportContentCoordinator? ImportContent => _import is { IsOpen: true } import ? import : null;

    // Open from the tap until the coordinator refuses or Back closes it, so a second tile waits.
    private bool IsImportOpen => _import is not null;

    /// <summary>The newest success or info message, until its timer or a tap closes it.</summary>
    internal NativeMessage? ImportToast =>
        _import is { } import && NativeMessages.LatestToast(import.Messages) is { } toast
            && toast.Id > _importToastClosedId ? toast : null;

    internal void CloseImportToast(long id)
    {
        if (id <= _importToastClosedId)
            return;
        _importToastClosedId = id;
        Publish();
    }

    /// <summary>
    /// Bound inputs update the coordinator without a redraw (source bindings); the page calls
    /// this when such an input changes something else on the page (Preview, the count).
    /// </summary>
    internal void RefreshImport()
    {
        if (!_disposed && _import is not null)
            Publish();
    }

    /// <summary>The Library's Quick Add "Import content" tile (source OpenImportContent).</summary>
    internal void OpenImportContent()
    {
        if (_disposed || IsBusy || _services is null || IsLibraryPageOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Import Content navigation refused an absent or untrusted owner.");
            return;
        }
        var provider = _services.Provider;
        var coordinator = new ImportContentCoordinator(
            provider.GetRequiredService<INativeContentImport>(),
            provider.GetRequiredService<DeviceUserScopeProvider>(),
            provider.GetRequiredService<ILogger<ImportContentCoordinator>>(), Text);
        coordinator.Changed += Publish;
        coordinator.ResourcesWritten += OnImportResourcesWritten;
        _import = coordinator;
        _importToastClosedId = 0;
        Publish();
        OpenImportAsync(coordinator, owner).Observe(error =>
        {
            _logger?.LogError(error, "Import Content open failed.");
            if (ReferenceEquals(_import, coordinator))
                ReleaseImport();
            Publish();
        });
    }

    private async Task OpenImportAsync(ImportContentCoordinator coordinator, string owner)
    {
        if (await coordinator.OpenAsync(owner) || !ReferenceEquals(_import, coordinator))
        {
            Publish();
            return;
        }
        _logger?.LogWarning("Import Content open was refused for the owner.");
        ReleaseImport();
        Publish();
    }

    private void OnImportResourcesWritten()
    {
        _resources?.NoteResourcesWritten();
        RefreshLibraryCounts();
        RefreshResourceCount();
    }

    /// <summary>A wizard action; the coordinator shows its own failures on the page.</summary>
    internal void RunImport(Func<ImportContentCoordinator, Task> action)
    {
        if (_disposed || ImportContent is not { } import)
            return;
        RunImportAsync(import, action).Observe(error =>
        {
            _logger?.LogError(error, "Import Content action failed.");
            Publish();
        });
    }

    private async Task RunImportAsync(ImportContentCoordinator import, Func<ImportContentCoordinator, Task> action)
    {
        await action(import);
        RefreshLibraryCounts();
        Publish();
    }

    /// <summary>
    /// Source ViewImportedResource: the result's View Resource. The import page closes and the
    /// Resources page opens on the imported resource (the source pushes the form over the import).
    /// </summary>
    internal void ViewImportedResource(string resourceId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(resourceId) || ImportContent is null
            || LibraryOwner() is not { } owner || EnsureResources(owner) is not { } resources)
            return;
        ReleaseImport();
        RunResources(async () =>
        {
            var open = resources.OpenListAsync();
            await resources.OpenAsync(resourceId);
            await open;
        });
        Publish();
    }

    /// <summary>The stack popped the Import Content page (Back). A commit in flight blocks Back.</summary>
    internal void CloseImportContent()
    {
        if (_import is null)
            return;
        // The path still holds the page, so the next render shows it again.
        // An imported word's save or delete also blocks it: ReleaseImport disposes that browser.
        if (_import.IsNavigationBlocked || _vocabulary is { IsNavigationBlocked: true })
        {
            Publish();
            return;
        }
        ReleaseImport();
        RefreshLibraryCounts();
        RefreshResourceCount();
        Publish();
    }

    /// <summary>
    /// Source OpenImportedWord: the imported word's editor above the results (Back returns to
    /// them). The owner's vocabulary is read first, as on the Vocabulary page, and read again
    /// each time, as the import may have added words since the last read.
    /// </summary>
    internal void OpenImportedWord(string wordId)
    {
        if (_disposed || _services is null || ImportContent is not { IsNavigationBlocked: false }
            || string.IsNullOrWhiteSpace(wordId) || Vocabulary is { IsFormOpen: true })
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("An imported word's editor refused an absent or untrusted owner.");
            return;
        }
        var vocabulary = _vocabulary ??= CreateVocabularyBrowser();
        RunVocabulary(async () =>
        {
            if (vocabulary.IsOpen)
                await vocabulary.ReloadAsync();
            else if (!await vocabulary.OpenAsync(owner))
            {
                _logger?.LogWarning("An imported word's editor was refused for the owner.");
                return;
            }
            if (ReferenceEquals(_vocabulary, vocabulary) && ImportContent is not null)
                vocabulary.OpenListWord(wordId);
        });
    }

    private void ReleaseImport()
    {
        if (_import is not { } import)
            return;
        // The imported word's editor shares the Vocabulary browser; it closes with the page.
        CloseVocabularyBrowser();
        _import = null;
        import.Changed -= Publish;
        import.ResourcesWritten -= OnImportResourcesWritten;
        import.Dispose();
    }
}
