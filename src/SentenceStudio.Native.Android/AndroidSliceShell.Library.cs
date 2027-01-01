using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Library's counts and its Add Word (<see cref="NewWordForm{TBrowser}"/>): the form Quick add and
/// Vocabulary's plus open over the page that is there, which keeps its search, its place and its draft.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private (string Owner, NativeLibraryCountSet Counts)? _libraryCounts;
    private int _libraryCountRequest;
    private NewWordForm<VocabularyBrowser>? _newWord;
    private string? _newWordStart;

    /// <summary>What the Library last did, for its snackbar: a word added, a resource sorted.</summary>
    private NativeMessage? _libraryToast;

    private NativeLibraryCountSet? LibraryCounts =>
        _libraryCounts is { } counted && counted.Owner == Auth.UserId && HasDashboardOwner(counted.Owner) ? counted.Counts : null;

    /// <summary>The browser whose new-word form is open; null when it is not.</summary>
    private VocabularyBrowser? NewWord => _newWord?.Open;

    private bool IsNewWordShown => _tab == ShellTab.Library && !IsRunOpen && NewWord is not null;

    /// <summary>The counts and the mountain are read again: words, resources or skills may have changed.</summary>
    private void RefreshLibrary()
    {
        RefreshLibraryCounts();
        RefreshMountain();
    }

    /// <summary>A failed read keeps the last counts on the rows.</summary>
    private void RefreshLibraryCounts()
    {
        if (_scope is null || MoreOwner() is not { } owner || _preview)
            return;
        var counter = new NativeLibraryCounts(_scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
        var request = ++_libraryCountRequest;
        ReadAsync().Observe(error => ShellLog.LogWarning("The Library's counts could not be read ({Error}).", error.GetType().Name));

        async Task ReadAsync()
        {
            var counts = await Task.Run(() => counter.CountAsync(owner, _lifetime.Token));
            Post(() =>
            {
                if (counts is null || request != _libraryCountRequest || Auth.UserId != owner || _libraryCounts == (owner, counts))
                    return;
                _libraryCounts = (owner, counts);
                ApplyPublishedState();
            });
        }
    }

    private VocabularyBrowser CreateVocabularyBrowser()
    {
        var provider = _scope!.ServiceProvider;
        var browser = new VocabularyBrowser(
            provider.GetRequiredService<INativeResourceStore>(),
            provider.GetRequiredService<DeviceUserScopeProvider>(),
            provider.GetRequiredService<IPreferencesService>(),
            provider.GetRequiredService<INativeQuizMedia>(),
            provider.GetRequiredService<ILogger<VocabularyBrowser>>(),
            Localize);
        browser.Changed += OnMoreChanged;
        return browser;
    }

    private void OpenNewWord() => OpenNewWord(string.Empty);

    /// <param name="term">A search of Vocabulary that found nothing: the new word starts with it.</param>
    private void OpenNewWord(string term) => Publish(() =>
    {
        if (_scope is null || Busy.Value || _tab != ShellTab.Library || NewWord is not null || !LeaveLevels())
            return;
        if (MoreOwner() is not { } owner)
        {
            ShellLog.LogWarning("Add Word refused an absent or untrusted owner.");
            return;
        }
        (_libraryErrorKey, _moreMenu, _newWordStart) = (null, null, null);
        var form = _newWord ??= new(CreateVocabularyBrowser);
        RunMoreOnUi(async () =>
        {
            if (!await form.OpenAsync(owner) || form.Open is not { } browser || term.Length == 0)
                return;
            browser.ChangeDraft(nameof(NativeVocabularyEditDraft.TargetTerm), term);
            _newWordStart = term;
        });
    });

    /// <summary>Vocabulary's plus, over the list and the word that may be open beside it.</summary>
    private void OpenNewWordFromVocabulary(VocabularyBrowser vocabulary)
    {
        var list = vocabulary.ListState;
        OpenNewWord(list.FilteredWords.Count == 0 ? string.Join(" ", list.Filters.FreeTextTerms).Trim() : string.Empty);
    }

    /// <summary>Saves the new word; then the form closes, and what is under it and the counts read again.</summary>
    private void SaveNewWord()
    {
        if (_newWord is not { } form)
            return;
        RunMoreOnUi(async () =>
        {
            if (await form.SaveAsync() is not { } saved || !ReferenceEquals(_newWord, form))
                return;
            Publish(() => _libraryToast = new NativeMessage(
                saved.Unconfirmed ? NativeMessageKind.Info : NativeMessageKind.Success, null, saved.Message));
            _studyReloadPending = true;
            RefreshLibrary();
            // A word saved without a resource can have made My Words.
            _resources?.OnWordsAddedElsewhere();
            if (_vocabulary is { } vocabulary)
                await vocabulary.ReloadAsync();
        });
    }

    /// <summary>Discard: the form closes without saving; not while it saves.</summary>
    private void CloseNewWord() => Publish(() => _newWord?.Close());

    /// <summary>
    /// Back, the tab, or another page from the list beside the form: an empty form closes, one with
    /// something in it stays and asks to add or discard it.
    /// </summary>
    /// <returns>Whether nothing is over the page now.</returns>
    private bool LeaveNewWord()
    {
        if (!LeaveLevels())
            return false;
        if (NewWord is not { } browser)
            return true;
        // What the search put there is not the learner's yet.
        if (_newWordStart is { } start && browser.EditState.Draft is { } draft && draft.TargetTerm == start)
        {
            browser.ChangeDraft(nameof(draft.TargetTerm), string.Empty);
            if (browser.HasUnsavedEdits)
                browser.ChangeDraft(nameof(draft.TargetTerm), start);
        }
        var left = _newWord!.TryLeave();
        Publish(() => { });
        return left;
    }

    /// <summary>A tap in the list beside the form: what it opens would be under the form, so the form goes first or asks.</summary>
    private void UnderNewWord(Action open)
    {
        if (LeaveNewWord())
            open();
    }

    private bool HandleNewWordBack()
    {
        if (IsLevelsShown)
        {
            LeaveLevels();
            return true;
        }
        if (!IsNewWordShown)
            return false;
        if (_moreMenu is not null)
            CloseMoreMenu();
        else
            LeaveNewWord();
        return true;
    }

    /// <summary>Another owner, sign-out or disposal.</summary>
    private void ResetLibrary()
    {
        _libraryCountRequest++;
        _libraryCounts = null;
        _libraryToast = null;
        _newWord?.Dispose();
        _newWord = null;
        ResetLevels();
        ResetMountain();
    }
}
