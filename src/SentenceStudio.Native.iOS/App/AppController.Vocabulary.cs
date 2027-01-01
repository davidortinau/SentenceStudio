using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library's Vocabulary page (source ApplicationController.Vocabulary): the word list, the
/// word editor and Clean Up Duplicates, on the shared VocabularyBrowser.
/// </summary>
internal sealed partial class AppController
{
    private AppVocabularyBrowser? _vocabulary;

    internal AppVocabularyBrowser? Vocabulary =>
        _vocabulary is { IsOpen: true } vocabulary ? vocabulary : null;

    /// <summary>The Library's Vocabulary row (source ApplicationController.OpenVocabulary).</summary>
    internal void OpenVocabulary()
    {
        if (_disposed || IsBusy || _services is null || IsLibraryPageOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Vocabulary navigation refused an absent or untrusted owner.");
            return;
        }
        var vocabulary = _vocabulary ??= CreateVocabularyBrowser();
        RunVocabulary(async () =>
        {
            if (!await vocabulary.OpenAsync(owner))
                _logger?.LogWarning("Vocabulary navigation refused a changed owner.");
        });
    }

    /// <summary>
    /// The list toolbar's Clean Up Duplicates. Not while a word is open or an action holds the
    /// page (source OpenVocabularyDuplicates).
    /// </summary>
    internal void OpenVocabularyDuplicates()
    {
        if (Vocabulary is not { IsFormOpen: false, IsNavigationBlocked: false } vocabulary)
            return;
        if (!LeaveNewWord())
            return;
        vocabulary.OpenAllDuplicates();
    }

    /// <summary>A list row: the duplicate page closes first, as the old app pushed the word beside the list.</summary>
    internal void OpenVocabularyWord(string wordId)
    {
        if (Vocabulary is not { IsNavigationBlocked: false } vocabulary)
            return;
        if (!LeaveNewWord())
            return;
        if (vocabulary.DuplicatePanel is not null && !vocabulary.IsFormOpen)
            vocabulary.CloseDuplicates();
        vocabulary.OpenListWord(wordId);
    }

    internal void AddVocabularyWord()
    {
        if (Vocabulary is not { IsNavigationBlocked: false } vocabulary)
            return;
        if (!LeaveNewWord())
            return;
        if (vocabulary.DuplicatePanel is not null && !vocabulary.IsFormOpen)
            vocabulary.CloseDuplicates();
        vocabulary.AddWord();
    }

    /// <summary>The stack popped the Vocabulary list (Back): the open word and duplicate page close with it.</summary>
    internal void CloseVocabulary()
    {
        if (_vocabulary is not { IsOpen: true } vocabulary)
            return;
        vocabulary.Close();
        // A save holds it open: its page comes back, and closes when the save has ended.
        if (vocabulary.IsOpen)
        {
            Publish();
            return;
        }
        ReleaseRecentLookups();
        _wordFromMountain = false;
        RefreshLibraryCounts();
        // A word saved without a resource can have made My Words.
        RefreshResourceCount();
        Publish();
    }

    /// <summary>The stack popped the word editor (Back leaves without saving).</summary>
    internal void CloseVocabularyWord()
    {
        _vocabulary?.CloseWord();
        CloseMountainWordWhenLeft();
        Publish();
    }

    /// <summary>The stack popped the duplicate page.</summary>
    internal void CloseVocabularyDuplicates()
    {
        _vocabulary?.CloseDuplicates();
        Publish();
    }

    /// <summary>A Vocabulary action. The browser reports its own failures on the page.</summary>
    internal void RunVocabulary(Func<Task> action)
    {
        if (_disposed)
            return;
        RunVocabularyAsync(action).Observe(error =>
        {
            _logger?.LogError(error, "Vocabulary action failed.");
            Publish();
        });
    }

    private async Task RunVocabularyAsync(Func<Task> action)
    {
        await action();
        CloseMountainWordWhenLeft();
        RefreshLibraryCounts();
        Publish();
    }

    // A word opened from the mountain has no list under it: saved, deleted or left, the mountain is back.
    private void CloseMountainWordWhenLeft()
    {
        if (_wordFromMountain && _vocabulary is { IsOpen: true, IsFormOpen: false, DuplicatePanel: null, IsNavigationBlocked: false })
            CloseVocabulary();
    }

    private AppVocabularyBrowser CreateVocabularyBrowser()
    {
        var provider = _services!.Provider;
        var vocabulary = new AppVocabularyBrowser(
            provider.GetRequiredService<INativeResourceStore>(),
            provider.GetRequiredService<DeviceUserScopeProvider>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<INativeQuizMedia>(),
            provider.GetRequiredService<ILogger<VocabularyBrowser>>(),
            Text);
        vocabulary.Changed += Publish;
        return vocabulary;
    }

    private void CloseVocabularyBrowser()
    {
        if (_vocabulary is not { } vocabulary)
            return;
        ReleaseRecentLookups();
        _vocabulary = null;
        vocabulary.Changed -= Publish;
        vocabulary.Close();
        vocabulary.Dispose();
    }
}
