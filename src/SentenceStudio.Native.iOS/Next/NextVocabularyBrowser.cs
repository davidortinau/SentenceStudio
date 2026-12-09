using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Next;

/// <summary>
/// The Vocabulary list, word editor and duplicate page on Next (source
/// Features/Vocabulary/VocabularyCoordinator). The shared <see cref="VocabularyBrowser"/> holds
/// the state and rules; this adds the main-thread hops and the page state the old views kept
/// (the filter chooser, the duplicate page's Edit). Components render from it.
/// </summary>
internal sealed class NextVocabularyBrowser : VocabularyBrowser
{
    internal NextVocabularyBrowser(
        INativeResourceStore store,
        DeviceUserScopeProvider userScope,
        IPreferencesService preferences,
        INativeQuizMedia media,
        ILogger<VocabularyBrowser> logger,
        Func<string, string> text)
        : base(store, userScope, preferences, media, logger, text)
    {
    }

    internal bool Disposed => IsDisposed;

    internal string Localized(string key) => Text(key);

    /// <summary>The list toolbar's Clean Up Duplicates: the duplicate page over all of the owner's words.</summary>
    internal void OpenAllDuplicates() => Run(OpenAllDuplicatesAsync);

    /// <summary>The duplicate page's title: Clean Up Duplicates, or Find Duplicates for its word.</summary>
    internal string DuplicatesTitle => DuplicatePanel?.Title ?? Text("Vocabulary_DuplicatesCleanUp");

    /// <summary>
    /// The open word came from the duplicate page's Edit: it opens above that page, and Save or
    /// Back returns to it (the page scans again after a save or delete).
    /// </summary>
    internal bool WordFromDuplicates => _wordFromDuplicates && IsFormOpen;

    private bool _wordFromDuplicates;

    internal void EditDuplicateCopy(string wordId)
    {
        if (DuplicatePanel is null || IsFormOpen)
            return;
        _wordFromDuplicates = true;
        Run(() => OpenWordAsync(wordId));
    }

    /// <summary>A word opened from the list replaces the duplicate page beside the list.</summary>
    internal void OpenListWord(string wordId)
    {
        _wordFromDuplicates = false;
        Run(() => OpenWordAsync(wordId));
    }

    /// <summary>Source: Add Word for a new word, Edit Word otherwise.</summary>
    internal string WordFormTitle =>
        Text(IsCreatingWord ? "VocabWordEdit_AddTitle" : "VocabWordEdit_EditTitle");

    /// <summary>The list toolbar's Add (+) and the empty page's Add your first word.</summary>
    internal void AddWord()
    {
        _wordFromDuplicates = false;
        Run(OpenNewWordAsync);
    }

    internal void Reload() => Run(ReloadAsync);

    /// <summary>The count under the Vocabulary title: the owner's words, or how many match.</summary>
    internal string ListSubtitle(VocabularyBrowserList state)
    {
        if (state.Loading || state.Blocked || state.ErrorKey is not null)
            return string.Empty;
        var total = state.Catalog.Words.Count;
        if (state.Selecting)
            return string.Format(CultureInfo.CurrentCulture, Text("Vocabulary_BulkSelected"),
                state.Selected.Count);
        return state.Filters.HasActiveFilters
            ? string.Format(CultureInfo.CurrentCulture, Text("Vocabulary_StatsTotal"),
                state.FilteredWords.Count, total)
            : string.Format(CultureInfo.CurrentCulture, Text("Vocabulary_WordCount"), total);
    }

    // ------------------------------------------------------------------ the filter chooser

    /// <summary>The long filter whose chooser sheet is open, its values read when it opened, and the choice then.</summary>
    internal VocabularyFilterChoice? Chooser => IsOpen ? _chooser : null;
    internal string ChooserCurrent { get; private set; } = string.Empty;
    internal string ChooserQuery { get; private set; } = string.Empty;
    private VocabularyFilterChoice? _chooser;

    internal void OpenChooser(VocabularyFilterChoice choice)
    {
        if (IsDisposed || !IsOpen || IsNavigationBlocked)
            return;
        _chooser = choice;
        ChooserCurrent = ListState.Filters.FilterValue(choice.Type, false);
        ChooserQuery = string.Empty;
        Publish(list: false, form: false, sheet: true);
    }

    protected override void OnListReset() => DropChooser();

    private void DropChooser()
    {
        _chooser = null;
        ChooserQuery = string.Empty;
    }

    internal void CancelChooser()
    {
        if (_chooser is null)
            return;
        DropChooser();
        Publish(list: false, form: false, sheet: true);
    }

    internal void ChooseValue(string? value)
    {
        if (_chooser is not { } chooser)
            return;
        ChangeWideFilter(chooser.Type, value);
        CancelChooser();
    }

    internal void SearchChooser(string query)
    {
        ChooserQuery = query ?? string.Empty;
        if (!IsDisposed && _chooser is not null)
            Publish(list: false, form: false, sheet: true);
    }

    // ------------------------------------------------------------------ dialogs closed by a swipe

    /// <summary>
    /// A confirmation sheet closed (Cancel, a swipe down, or after the action). The close can be
    /// reported before the action runs, so the cancel waits for the next main-queue turn; a
    /// running action ignores it.
    /// </summary>
    internal void CancelListDeleteLater()
    {
        if (PendingListDeleteId is not { } id)
            return;
        Later(() =>
        {
            if (PendingListDeleteId == id)
                CancelListDelete();
        });
    }

    internal void CancelBulkDeleteLater()
    {
        if (BulkDeleteMessage is not null)
            Later(CancelBulkDelete);
    }

    internal void CancelStartOverLater()
    {
        if (StartOverSelectedMessage is not null)
            Later(CancelStartOverSelected);
    }

    internal void CancelTagEntryLater()
    {
        if (IsTagEntryOpen)
            Later(CancelTagEntry);
    }

    internal void CancelDeleteLater()
    {
        if (IsDeleteConfirmationPresented && !IsDeletePending)
            Later(CancelDelete);
    }

    private void Later(Action action) =>
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (!IsDisposed)
                action();
        });

    // ------------------------------------------------------------------ actions

    internal void Run(Func<Task> action)
    {
        if (!IsDisposed)
            _ = RunSafelyAsync(action);
    }

    private async Task RunSafelyAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (IsDisposed)
        {
        }
        catch (Exception ex)
        {
            ReportActionFailure(ex);
        }
    }

    /// <summary>Every change renders the mounted pages again; the components read the state.</summary>
    protected override void OnChanged(VocabularyChanges changes)
    {
        // An Edit-opened word is done once its editor closes: the next word opens as usual.
        if (!IsFormOpen && !IsNavigationBlocked)
            _wordFromDuplicates = false;
        Publish(list: true, form: true, sheet: true);
    }

    protected override void RaiseChanged()
    {
        if (NSThread.IsMain)
            base.RaiseChanged();
        else
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!IsDisposed)
                    base.RaiseChanged();
            });
    }

    /// <summary>Store work on a pool thread, then back on the main thread before the state changes.</summary>
    protected override async Task<T> OffUiAsync<T>(Func<Task<T>> work)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        try
        {
            result = await Task.Run(work).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ExceptionDispatchInfo.Capture(ex);
        }
        await new MainQueue();
        failure?.Throw();
        return result;
    }

    private readonly struct MainQueue : INotifyCompletion
    {
        public MainQueue GetAwaiter() => this;
        public bool IsCompleted => NSThread.IsMain;
        public void OnCompleted(Action continuation) =>
            DispatchQueue.MainQueue.DispatchAsync(continuation);
        public void GetResult()
        {
        }
    }
}

/// <summary>
/// One filter the page offers (source VocabularyListView.FilterChoice): its type, label, "All"
/// label, values (from the catalog) and how a value reads.
/// </summary>
internal sealed record VocabularyFilterChoice(string Type, string LabelKey, string AllKey,
    IReadOnlyList<string> Values, Func<string, string>? ValueLabel = null);
