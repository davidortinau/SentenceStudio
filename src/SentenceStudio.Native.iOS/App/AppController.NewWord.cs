using Microsoft.Extensions.Logging;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library's Quick add "Add Word": the form Vocabulary's plus opens, over whatever page is open in
/// the Library or over none. It has its own browser, so the page under it keeps its place, its
/// search and an unsaved draft, and is there again when the form closes.
/// </summary>
internal sealed partial class AppController
{
    private AppVocabularyBrowser? _newWord;
    private NativeMessage? _newWordToast;

    /// <summary>The browser whose new-word form is open over the Library; null when it is not.</summary>
    internal AppVocabularyBrowser? NewWord => _newWord is { IsFormOpen: true } word ? word : null;

    /// <summary>What Add Word saved, until its timer or a tap closes it.</summary>
    internal NativeMessage? NewWordToast => _newWordToast;

    internal void CloseNewWordToast(long id)
    {
        if (_newWordToast?.Id != id)
            return;
        _newWordToast = null;
        Publish();
    }

    internal void OpenNewWord()
    {
        // Vocabulary's own new-word form is this form: nothing to open over it.
        if (_disposed || IsBusy || _services is null || NewWord is not null || Vocabulary is { IsCreatingWord: true })
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Add Word refused an absent or untrusted owner.");
            return;
        }
        ReleaseNewWord();
        var word = CreateVocabularyBrowser();
        _newWord = word;
        RunVocabulary(async () =>
        {
            if (!await word.OpenForNewWordAsync(owner) && ReferenceEquals(_newWord, word) && !word.IsFormOpen)
                ReleaseNewWord();
        });
    }

    /// <summary>Saves the new word; when it is saved the form closes and the pages under it read again.</summary>
    internal void SaveNewWord()
    {
        if (NewWord is not { } word)
            return;
        RunVocabulary(async () =>
        {
            await word.SaveAsync();
            if (word.IsFormOpen || !ReferenceEquals(_newWord, word))
                return;
            var feedback = word.ListState;
            _newWordToast = new NativeMessage(feedback.FeedbackWarning ? NativeMessageKind.Info : NativeMessageKind.Success,
                null, feedback.Feedback);
            ReleaseNewWord();
            if (Vocabulary is { } vocabulary)
                await vocabulary.ReloadAsync();
            // A word saved without a resource can have made My Words.
            if (Resources is { } resources)
                RunResources(resources.LoadListAsync);
            else
                RefreshResourceCount();
        });
    }

    /// <summary>Back or Cancel leaves without saving; not while it saves.</summary>
    internal void CloseNewWord()
    {
        if (_newWord is { IsNavigationBlocked: false })
            ReleaseNewWord();
        Publish();
    }

    private void ReleaseNewWord()
    {
        if (_newWord is not { } word)
            return;
        _newWord = null;
        word.Changed -= Publish;
        word.CloseWord();
        word.Close();
        word.Dispose();
    }
}
