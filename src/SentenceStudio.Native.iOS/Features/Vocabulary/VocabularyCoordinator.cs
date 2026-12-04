using CoreFoundation;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Foundation;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Abstractions;
using SentenceStudio.Native;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.Features.Vocabulary;

/// <summary>
/// The Vocabulary list and word editor in SwiftUI. The shared <see cref="VocabularyBrowser"/>
/// holds the screen's state and rules (the same as Android's); this adds the SwiftUI views,
/// the Save buttons and resource count it updates in place, and the main-thread hops.
/// </summary>
internal sealed class VocabularyCoordinator : VocabularyBrowser
{
    private readonly List<SwiftView> _saveButtons = [];
    /// <summary>Check Translation as last drawn (the terms card draws it again with each result).</summary>
    private SwiftView? _checkTranslationButton;
    /// <summary>Use Suggested Translation as last drawn; null when the card shows none.</summary>
    private SwiftView? _useSuggestedTranslationButton;
    /// <summary>The drawn editor's cards and label that change in place (VocabularyWordEditView.Section).</summary>
    private readonly Dictionary<VocabularyEditSection, SwiftView> _sections = [];
    /// <summary>The drawn Reference Sentences buttons whose availability follows typing.</summary>
    private readonly Dictionary<string, SwiftView> _exampleButtons = new(StringComparer.Ordinal);
    private SourceUiStyle? _formStyle;
    private VocabularyEditActions? _formActions;
    /// <summary>Cards waiting to be drawn again on the next main-queue turn (see <see cref="ScheduleRefill"/>).</summary>
    private readonly HashSet<VocabularyEditSection> _pendingRefills = [];

    internal VocabularyCoordinator(
        INativeResourceStore store,
        DeviceUserScopeProvider userScope,
        IPreferencesService preferences,
        INativeQuizMedia media,
        ILogger<VocabularyBrowser> logger,
        Func<string, string> text)
        : base(store, userScope, preferences, media, logger, text)
    {
    }

    /// <summary>Opens Recent lookups from the list toolbar (decision 4 B); none hides the button.</summary>
    internal Action? OpenLookups { get; init; }

    /// <summary>Opens Clean Up Duplicates from the list toolbar; none hides the button.</summary>
    internal Action? OpenDuplicates { get; init; }

    /// <summary>The list toolbar's Clean Up Duplicates: the duplicate page over all of the owner's words.</summary>
    internal void OpenAllDuplicates() => Run(OpenAllDuplicatesAsync);

    /// <summary>The duplicate page's title: Clean Up Duplicates, or Find Duplicates for its word.</summary>
    internal string DuplicatesTitle => DuplicatePanel?.Title ?? Text("Vocabulary_DuplicatesCleanUp");

    /// <summary>The duplicate page (VocabularyDuplicatesView), pushed beside the list.</summary>
    internal SwiftView RenderDuplicates(SourceUiStyle style) =>
        DuplicatePanel is { } panel
            ? VocabularyDuplicatesView.Page(panel, style, Text,
                new VocabularyDuplicateActions(
                    MergeAll: () => Run(MergeAllDuplicatesAsync),
                    ShowMore: () => Run(ShowMoreDuplicatesAsync),
                    Merge: term => Run(() => MergeDuplicatesAsync(term)),
                    Skip: SkipDuplicates,
                    ToggleCopy: ToggleDuplicateCopy,
                    EditCopy: EditDuplicateCopy,
                    ChooseKeeper: ChooseDuplicateKeeper,
                    ResolveWithAi: () => Run(ResolveDuplicatesWithAiAsync),
                    UndoDecision: id => Run(() => UndoDuplicateDecisionAsync(id)),
                    KeepApart: term => Run(() => KeepDuplicatesApartAsync(term))))
            : Microsoft.SwiftUI.SwiftUI.Text(Text("Common_Loading"));

    /// <summary>The person's Back left the duplicate page.</summary>
    internal void OnDuplicatesPopped() => CloseDuplicates();

    /// <summary>
    /// The open word came from the duplicate page's Edit ("go directly to a
    /// vocabulary word so that I can modify the entry"): it opens above that page, and Save or
    /// Back returns to it (the page scans again after a save or delete).
    /// </summary>
    internal bool WordFromDuplicates => _wordFromDuplicates && IsFormOpen;

    private bool _wordFromDuplicates;

    private void EditDuplicateCopy(string wordId)
    {
        if (DuplicatePanel is null || IsFormOpen)
            return;
        _wordFromDuplicates = true;
        Run(() => OpenWordAsync(wordId));
    }

    /// <summary>
    /// A word opened from the list (or a new one) replaces the duplicate page beside the list; when
    /// an editor the page's Edit opened is showing, the word opens in that editor (as it would
    /// over the list), and Back still returns to the page.
    /// </summary>
    private void OpenListWord(string wordId)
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

    internal void OnListAppeared() => Run(ReloadAsync);

    internal void OnListPopped() => Close();

    internal void OnFormPopped() => CloseWord();

    internal void CancelEdit() => CloseWord();

    /// <summary>The SwiftUI confirmation's Delete.</summary>
    internal void ConfirmDelete() => Run(ConfirmDeleteAsync);

    /// <summary>The Vocabulary page's own width, once it has reported one (an iPad sidebar takes part of the window).</summary>
    internal double? PageWidth { get; private set; }

    /// <summary>The width the page was last drawn for (its own, or the window's before it reported).</summary>
    private double? _drawnPageWidth;

    /// <summary>
    /// The window changed size: the reported width no longer holds, so the page is drawn for the
    /// window until it reports again (scene ViewportChanged).
    /// </summary>
    internal void ForgetPageWidth() => PageWidth = null;

    internal SwiftView RenderList(SourceUiStyle style)
    {
        _drawnPageWidth = PageWidth ?? style.ViewportWidth;
        var state = _drawnList = ListState;
        return VocabularyListView.Page(state, style, Text,
            new VocabularyListActions(
                Search: Search,
                OpenFilters: OpenPhoneFilters,
                ToggleFilterPanel: ToggleFilterPanel,
                ClearFilters: ClearFilters,
                OpenWord: OpenListWord,
                Reload: () => Run(ReloadAsync),
                Sort: SetSort,
                // Read at tap time: the scene keeps a mounted toolbar button.
                ToggleListMode: () => SetListMode(!ListMode),
                ChangeWideFilter: ChangeWideFilter,
                OpenLookups: OpenLookups,
                OpenDuplicates: OpenDuplicates,
                PageWidthChanged: OnPageWidthChanged,
                AddWord: AddWord,
                SearchField: SearchField,
                KeepChips: KeepChips,
                RequestDelete: RequestListDelete,
                ConfirmDelete: () => Run(ConfirmListDeleteAsync),
                CancelDelete: CancelListDeleteLater,
                Study: StudyWord,
                ShowMoreRows: ShowMoreRows,
                ChooseFilterValue: OpenChooser,
                SetSelecting: SetSelecting,
                ToggleSelected: ToggleSelected,
                SelectAll: SelectAllFiltered,
                MarkSelected: action => Run(() => RequestMarkSelectedAsync(action)),
                ConfirmStartOver: () => Run(ConfirmStartOverSelectedAsync),
                CancelStartOver: CancelStartOverLater,
                SetSelectedLanguage: language => Run(() => SetSelectedLanguageAsync(language)),
                OpenTagEntry: OpenTagEntry,
                ChangeTagDraft: value =>
                {
                    SetTagDraft(value);
                    if (_tagAddButton is { } add && add.IsEnabled != CanAddTags)
                        add.IsEnabled = CanAddTags;
                },
                RegisterTagAdd: button => _tagAddButton = button,
                AddTags: () => Run(AddTagsToSelectedAsync),
                CancelTagEntry: CancelTagEntryLater,
                RequestBulkDelete: RequestBulkDelete,
                ConfirmBulkDelete: () => Run(ConfirmBulkDeleteAsync),
                CancelBulkDelete: CancelBulkDeleteLater),
            PageWidth, ListDeleteMessage, StartOverSelectedMessage, BulkDeleteMessage,
            IsTagEntryOpen ? TagDraft : null);
    }

    /// <summary>The tag sheet's Add, enabled once a tag is typed.</summary>
    private SwiftView? _tagAddButton;

    /// <summary>As <see cref="CancelListDeleteLater"/>: the dialog can report its close before Delete runs.</summary>
    private void CancelBulkDeleteLater()
    {
        if (BulkDeleteMessage is null)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (!IsDisposed)
                CancelBulkDelete();
        });
    }

    /// <summary>The tag sheet closed (Cancel, a swipe down, or after Add, which has already closed the entry).</summary>
    private void CancelTagEntryLater()
    {
        if (!IsTagEntryOpen)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (!IsDisposed)
                CancelTagEntry();
        });
    }

    /// <summary>As <see cref="CancelListDeleteLater"/>: SwiftUI can report the close before the action runs.</summary>
    private void CancelStartOverLater()
    {
        if (StartOverSelectedMessage is null)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (!IsDisposed)
                CancelStartOverSelected();
        });
    }

    /// <summary>A row's swipe Study: Study opens on Choose My Own with the word's resources (none hides it).</summary>
    internal event Action<IReadOnlyList<string>>? StudyRequested;

    private void StudyWord(string wordId)
    {
        if (IsDisposed || IsNavigationBlocked)
            return;
        var resources = StudyResourceIds(wordId);
        if (resources.Count > 0)
            StudyRequested?.Invoke(resources);
    }

    /// <summary>
    /// The delete dialog closed (Cancel, a tap outside it, or after Delete). SwiftUI can report
    /// the close before the Delete action runs, so the cancel waits for the next turn of the
    /// main loop: Delete has started by then, and a running delete ignores it.
    /// </summary>
    private void CancelListDeleteLater()
    {
        if (PendingListDeleteId is not { } id)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (!IsDisposed && PendingListDeleteId == id)
                CancelListDelete();
        });
    }

    /// <summary>
    /// The page reported its width (when it appears and as it changes). The phone or wide layout,
    /// the filter column and the card columns follow it, so the list redraws when the layout
    /// flips or the width moved 8 points or more from the one drawn (not on every frame of a
    /// window drag). Becoming wide closes the phone filter sheet, as crossing the window
    /// breakpoint does.
    /// </summary>
    private void OnPageWidthChanged(double width)
    {
        if (IsDisposed || !double.IsFinite(width) || width <= 0)
            return;
        PageWidth = width;
        var wide = VocabularyListView.IsWide(width);
        if (_drawnPageWidth is { } drawn && Math.Abs(drawn - width) < 8
            && VocabularyListView.IsWide(drawn) == wide)
            return;
        if (wide && IsPhoneFilterPresented)
            CancelPhoneFilters();
        Publish(list: true, form: false, sheet: false);
    }

    /// <summary>
    /// The count under the Vocabulary title ("We are missing the count", as
    /// Resources has): the owner's words, or how many of them match while a search or filter
    /// is on. Empty while the list loads or cannot show. Read from the state the list was last
    /// drawn with, so a redraw filters the words once.
    /// </summary>
    internal string ListSubtitle
    {
        get
        {
            if (_drawnList is not { } state || state.Loading || state.Blocked
                || state.ErrorKey is not null)
                return string.Empty;
            var total = state.Catalog.Words.Count;
            if (state.Selecting)
                return string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    Text("Vocabulary_BulkSelected"), state.Selected.Count);
            return state.Filters.HasActiveFilters
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    Text("Vocabulary_StatsTotal"), state.FilteredWords.Count, total)
                : string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    Text("Vocabulary_WordCount"), total);
        }
    }

    /// <summary>The list state the page was last drawn with.</summary>
    private VocabularyBrowserList? _drawnList;

    /// <summary>The long filter whose chooser sheet is open (lemma, tag, resource...), its values read when it opened, and the choice then.</summary>
    private VocabularyListView.FilterChoice? _chooser;
    private string _chooserCurrent = string.Empty;
    private string _chooserQuery = string.Empty;
    /// <summary>The open chooser's list, refilled in place as its search changes.</summary>
    private SwiftView? _chooserRows;
    private SourceUiStyle? _chooserStyle;

    /// <summary>The filter sheet shows: the phone filters, or a long filter's chooser.</summary>
    internal bool IsFilterSheetPresented => IsOpen && (IsPhoneFilterPresented || _chooser is not null);

    private void OpenChooser(string type)
    {
        if (IsDisposed || !IsOpen || IsNavigationBlocked)
            return;
        var state = ListState;
        if (VocabularyListView.Choice(state, Text, type) is not { } choice)
            return;
        _chooser = choice;
        _chooserCurrent = state.Filters.FilterValue(type, false);
        _chooserQuery = string.Empty;
        Publish(list: false, form: false, sheet: true);
    }

    /// <summary>The list closed or its owner was refused: a chooser left open goes with it.</summary>
    protected override void OnListReset() => DropChooser();

    private void DropChooser()
    {
        _chooser = null;
        _chooserRows = null;
        _chooserStyle = null;
        _chooserQuery = string.Empty;
    }

    /// <summary>The chooser's Cancel, its choice, or the sheet dismissed; the phone filters cancel as before.</summary>
    internal void CancelFilterSheet()
    {
        if (_chooser is not null)
        {
            DropChooser();
            Publish(list: false, form: false, sheet: true);
            return;
        }
        CancelPhoneFilters();
    }

    private void ChooseValue(string? value)
    {
        if (_chooser is not { } chooser)
            return;
        ChangeWideFilter(chooser.Type, value);
        CancelFilterSheet();
    }

    /// <summary>
    /// The chooser's search: its list refills in place (the field keeps focus), from the values
    /// read when it opened (no pass over the words per keystroke).
    /// </summary>
    private void SearchChooser(string query)
    {
        _chooserQuery = query ?? string.Empty;
        if (IsDisposed || _chooser is not { } chooser || _chooserRows is not { } rows
            || _chooserStyle is not { } style)
            return;
        var fresh = VocabularyListView.ChooserRows(chooser, _chooserCurrent, _chooserQuery,
            style, Text, ChooseValue);
        while (rows.Children.Count > 0)
        {
            var old = rows.Children[0];
            rows.RemoveAt(0);
            old.Dispose();
        }
        foreach (var row in fresh)
            rows.Add(row);
    }

    internal SwiftView RenderFilterSheet(SourceUiStyle style)
    {
        if (_chooser is { } chooser && IsOpen)
        {
            _chooserStyle = style;
            var sheet = VocabularyListView.Chooser(chooser, _chooserCurrent, _chooserQuery, style,
                Text, SearchChooser, ChooseValue, CancelFilterSheet, out var rows);
            _chooserRows = rows;
            return sheet;
        }
        _chooserRows = null;
        // Nothing while no sheet shows: the sheet's content is built even while hidden, and the
        // phone filters list every lemma, tag and resource as picker options (thousands of
        // views; 2026-11-12 they grew the app by hundreds of MB on each sheet change). The
        // phone filters open only from the Filters button, which a phone does not show.
        return IsPhoneFilterPresented ? RenderPhoneFilterSheet(style)
            : Microsoft.SwiftUI.SwiftUI.VStack().WithAccessibilityIdentifier("native.vocabulary.filters.empty");
    }

    private SwiftView RenderPhoneFilterSheet(SourceUiStyle style) =>
        VocabularyListView.PhoneFilterSheet(ListState, style, Text,
            new VocabularyFilterActions(
                Change: (type, value) => ChangeFilter(type, value, live: false),
                Sort: SetSheetSort,
                Apply: ApplyPhoneFilters, Cancel: CancelPhoneFilters,
                Clear: ClearFilters));

    internal SwiftView RenderForm(SourceUiStyle style)
    {
        _saveButtons.Clear();
        _checkTranslationButton = null;
        _useSuggestedTranslationButton = null;
        _sections.Clear();
        _exampleButtons.Clear();
        _formStyle = style;
        _formActions = new VocabularyEditActions(
            Change: ChangeDraft,
            ToggleResource: ToggleResource,
            Save: () => Run(SaveAsync),
            Cancel: CancelEdit,
            Retry: () => Run(RetryWordAsync),
            PlayAudio: () => Run(PlayAudioAsync),
            FindDuplicates: () => Run(FindDuplicatesAsync),
            RequestDelete: RequestDelete,
            RegisterSave: view => _saveButtons.Add(view),
            Examples: new VocabularyExampleActions(
                ChangeNew: ChangeNewExample,
                SetNewRegister: SetNewExampleRegister,
                Add: () => Run(AddExampleAsync),
                Generate: () => Run(GenerateExamplesAsync),
                ChangeSuggestion: ChangeSuggestion,
                Keep: key => Run(() => KeepSuggestionAsync(key)),
                Discard: DiscardSuggestion,
                StartEdit: StartEditExample,
                ChangeEdit: ChangeEditedExample,
                SetEditRegister: SetEditedExampleRegister,
                SaveEdit: () => Run(SaveEditedExampleAsync),
                CancelEdit: CancelEditExample,
                ToggleCore: id => Run(() => ToggleExampleCoreAsync(id)),
                ToggleFlag: id => Run(() => ToggleExampleFlagAsync(id)),
                Delete: id => Run(() => DeleteExampleAsync(id)),
                RegisterButton: (key, view) => _exampleButtons[key] = view),
            RegisterSection: (section, view) => _sections[section] = view,
            Mark: action => Run(() => MarkOpenWordAsync(action)),
            Discard: DiscardEdits,
            CheckTranslation: () => Run(CheckTranslationAsync),
            UseSuggestedTranslation: UseSuggestedTranslation,
            RegisterCheckTranslation: view => _checkTranslationButton = view,
            RegisterUseSuggestedTranslation: view => _useSuggestedTranslationButton = view);
        var form = VocabularyWordEditView.Page(EditState, style, Text, _formActions);
        UpdateSaveButtons();
        return form;
    }

    /// <summary>
    /// SwiftUI redraws a whole page from its version (and the page starts again at the top), so
    /// the editor is not rebuilt for what it already shows: typed text updates the Save and
    /// sentence buttons in place, a resource change or a sentence change refills only its card,
    /// and the scene updates the delete confirmation in place (rebuilding the editor under it
    /// would replay its presentation); a delete in progress refills both cards, so their
    /// controls show they wait. A sheet draft redraws nothing.
    /// </summary>
    protected override void OnChanged(VocabularyChanges changes)
    {
        // An Edit-opened word is done once its editor closes: the next word opens as usual.
        if (!IsFormOpen && !IsNavigationBlocked)
            _wordFromDuplicates = false;
        if ((changes & (VocabularyChanges.DraftText | VocabularyChanges.DeleteDialog)) != 0)
            UpdateSaveButtons();
        var form = (changes & VocabularyChanges.Form) != 0;
        if (!form)
        {
            if ((changes & (VocabularyChanges.ResourceToggle | VocabularyChanges.DeleteDialog)) != 0)
                ScheduleRefill(VocabularyEditSection.Resources);
            if ((changes & (VocabularyChanges.Examples | VocabularyChanges.DeleteDialog)) != 0)
                ScheduleRefill(VocabularyEditSection.Examples);
            if ((changes & VocabularyChanges.ExampleText) != 0)
                UpdateExampleButtons();
            if ((changes & VocabularyChanges.Progress) != 0)
                ScheduleRefill(VocabularyEditSection.Progress);
            if ((changes & VocabularyChanges.TranslationCheck) != 0)
                ScheduleRefill(VocabularyEditSection.Terms);
        }
        var list = (changes & VocabularyChanges.List) != 0;
        var sheet = (changes & VocabularyChanges.Sheet) != 0;
        // The confirmation reads its state when the scene handles Changed.
        if (list || form || sheet || (changes & VocabularyChanges.DeleteDialog) != 0)
            Publish(list, form, sheet);
    }

    /// <summary>
    /// Refills a card on the next main-queue turn, not inside the tap that changed it: the
    /// card's own Button or Menu (Remove, a menu item, Discard) is still handling that tap, and
    /// disposing it then would pull its handler and close its menu mid-dispatch. Several
    /// changes in one turn draw the card once. A card the editor no longer shows redraws the
    /// whole page instead.
    /// </summary>
    private void ScheduleRefill(VocabularyEditSection section)
    {
        if (IsDisposed || !_pendingRefills.Add(section) || _pendingRefills.Count > 1)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (IsDisposed)
                return;
            var sections = _pendingRefills.ToArray();
            _pendingRefills.Clear();
            if (!IsFormOpen)
                return;
            var whole = false;
            foreach (var pending in sections)
                whole |= !RefillSection(pending);
            if (whole)
                Publish(list: false, form: true, sheet: false);
        });
    }

    /// <summary>
    /// Draws one card again in its slot, keeping the page and its scroll position. False when
    /// the editor is not drawn with that card (the page then redraws whole).
    /// </summary>
    private bool RefillSection(VocabularyEditSection section)
    {
        var state = EditState;
        if (IsDisposed || _formStyle is not { } style || _formActions is not { } actions
            || state.Detail is not { } detail || state.Draft is null
            || !_sections.TryGetValue(section, out var slot) || slot.Kind != "section")
            return false;
        SwiftView card;
        if (section == VocabularyEditSection.Examples)
        {
            _exampleButtons.Clear();
            card = VocabularyWordEditView.ExamplesCard(state, style, Text, actions.Examples);
            // The strength label counts the owner's sentences.
            if (_sections.TryGetValue(VocabularyEditSection.EncodingLabel, out var encoding))
                encoding.Text = VocabularyWordEditView.EncodingText(detail.Word.EncodingLabel, Text);
        }
        else if (section == VocabularyEditSection.Progress)
            card = VocabularyWordEditView.ProgressCard(detail, state, style, Text, actions);
        else if (section == VocabularyEditSection.Terms)
        {
            // The term fields stay mounted: replacing one takes the keyboard from the learner.
            VocabularyWordEditView.RefillTermsActions(slot, state, style, Text, actions);
            return true;
        }
        else
            card = VocabularyWordEditView.ResourceCard(detail, state, style, Text, actions);
        // The card is a Section: its rows and header move into the mounted Section, which
        // keeps its place (and the Form its scroll position).
        while (slot.Children.Count > 0)
        {
            var previous = slot.Children[0];
            slot.RemoveAt(0);
            previous.Dispose();
        }
        while (card.Children.Count > 0)
        {
            var row = card.Children[0];
            card.RemoveAt(0);
            slot.Add(row);
        }
        if (slot.Text != card.Text)
            slot.Text = card.Text;
        card.Dispose();
        return true;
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

    /// <summary>
    /// Store work on a pool thread, then back on the main thread before the browser touches
    /// its state or a SwiftView.
    /// </summary>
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

    /// <summary>Resumes the awaiting method on the main queue (inline when already there).</summary>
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

    private void Run(Func<Task> action)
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

    /// <summary>
    /// The toolbar's plain Save follows the one Save rule as the learner types, Check
    /// Translation its own (both terms), and Use Suggested Translation its own (the target term
    /// and language that were checked).
    /// </summary>
    private void UpdateSaveButtons()
    {
        if (IsDisposed)
            return;
        var enabled = CanSaveOpenWord;
        foreach (var button in _saveButtons)
            button.IsEnabled = enabled;
        if (_checkTranslationButton is { } check)
            check.IsEnabled = EditState.CanCheckTranslation;
        if (_useSuggestedTranslationButton is { } use)
            use.IsEnabled = EditState.CanUseSuggestedTranslation;
    }

    /// <summary>Add, an edit's Save and each Keep need a sentence (source), checked as the learner types.</summary>
    private void UpdateExampleButtons()
    {
        if (IsDisposed || EditState is not { Examples: { } examples } state)
            return;
        var locked = state.Saving || state.Deleting || state.HandingOff;
        void Set(string key, bool enabled)
        {
            if (_exampleButtons.TryGetValue(key, out var button))
                button.IsEnabled = enabled;
        }
        Set(VocabularyWordEditView.AddExampleButton, !locked && examples.CanAdd);
        Set(VocabularyWordEditView.SaveEditedExampleButton, !locked && examples.CanSaveEdit);
        foreach (var suggestion in examples.Suggestions)
            Set(VocabularyWordEditView.KeepSuggestionButton(suggestion.Key),
                !locked && VocabularyExamplesState.CanKeep(examples.Writing, suggestion));
    }
}
