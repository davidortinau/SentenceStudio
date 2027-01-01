using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library's Quick add "Add Word" (<see cref="NewWordForm{TBrowser}"/>): the form Vocabulary's plus opens, over
/// whatever page is open in the Library or over none.
/// </summary>
internal sealed partial class AppController
{
    private NewWordForm<AppVocabularyBrowser>? _newWord;
    private NativeMessage? _newWordToast;

    /// <summary>The browser whose new-word form is open over the Library; null when it is not.</summary>
    internal AppVocabularyBrowser? NewWord => _newWord?.Open;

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
        var form = _newWord ??= new(CreateVocabularyBrowser);
        RunVocabulary(() => form.OpenAsync(owner));
    }

    /// <summary>Saves the new word; when it is saved the form closes and the pages under it read again.</summary>
    internal void SaveNewWord()
    {
        if (_newWord is not { } form)
            return;
        RunVocabulary(async () =>
        {
            if (await form.SaveAsync() is not { } saved || _disposed || !ReferenceEquals(_newWord, form))
                return;
            _newWordToast = new NativeMessage(saved.Unconfirmed ? NativeMessageKind.Info : NativeMessageKind.Success, null, saved.Message);
            ReloadStudyOfNewLearner();
            if (Vocabulary is { } vocabulary)
                await vocabulary.ReloadAsync();
            // A word saved without a resource can have made My Words.
            if (Resources is { } resources)
                RunResources(async () =>
                {
                    await resources.LoadListAsync();
                    await resources.RefreshWordsAsync();
                });
            else
                RefreshResourceCount();
        });
    }

    /// <summary>Back, Cancel or Discard leaves without saving; not while it saves.</summary>
    internal void CloseNewWord()
    {
        _newWord?.Close();
        Publish();
    }

    /// <summary>
    /// Another page in the Library is wanted: an empty form closes, one with something in it asks first.
    /// </summary>
    /// <returns>Whether nothing is over the page now.</returns>
    internal bool LeaveNewWord()
    {
        var left = _newWord?.TryLeave() ?? true;
        Publish();
        return left;
    }

    private void ReleaseNewWord()
    {
        _newWordToast = null;
        _newWord?.Dispose();
        _newWord = null;
    }
}
