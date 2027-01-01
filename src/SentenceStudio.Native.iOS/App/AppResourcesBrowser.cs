using SentenceStudio.Data;
using System.Collections.Immutable;
using System.Globalization;
using CoreFoundation;
using Foundation;
using Microsoft.Extensions.Logging;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library's Resources page and resource form on the shared
/// <see cref="NativeResourcePresenter"/>: the logic of the old LearningResourcesCoordinator
/// without its UIKit row edits and button registry.
/// </summary>
/// <remarks>
/// The presenter resolves the owner from the device scope on every read and write; an absent
/// or changed owner gets no data and no write (NativeResourcePresenter.cs:1010).
/// </remarks>
internal sealed class AppResourcesBrowser : IDisposable
{
    internal const int WordPage = 50;

    private readonly NativeResourcePresenter _presenter;
    private readonly NativeResourceStudyHistory? _studyHistory;
    private readonly ILogger _logger;
    private readonly Func<string, string> _text;
    private readonly CancellationTokenSource _lifetime = new();
    private long _formGeneration;
    private long _quickSearchVersion;
    private CancellationTokenSource? _quickSearch;
    private string? _selectedId;
    private string? _pendingListDelete;
    private bool _open;
    private bool _formOpen;
    private bool _creating;
    private bool _loadingList;
    private bool _generating;
    private bool _importing;
    private bool _quickAdding;
    private bool _disposed;
    private string? _formStatus;
    private string? _formErrorKey;
    private string? _fileStatus;

    internal AppResourcesBrowser(NativeResourcePresenter presenter,
        NativeResourceStudyHistory? studyHistory, ILogger logger, Func<string, string> text)
    {
        _presenter = presenter;
        _studyHistory = studyHistory;
        _logger = logger;
        _text = text;
    }

    internal event Action? Changed;

    /// <summary>A new resource was saved (not an edit).</summary>
    internal event Action? Created;

    internal bool IsOpen => _open && !_disposed;
    internal bool IsFormOpen => _formOpen;
    internal bool IsCreating => _creating;
    internal string? SelectedId => _selectedId;
    internal NativeResourceListState ListState => _presenter.List;
    internal LearningResourceViewState FormState => ProjectFormState();
    internal string? ListFeedback { get; private set; }

    // The quick-add sheet (source LearningResourceQuickAddView) and the bulk import sheet.
    internal bool IsQuickAddOpen { get; private set; }
    internal string QuickQuery { get; private set; } = string.Empty;
    internal string QuickNativeTerm { get; private set; } = string.Empty;
    internal bool CreateWordExpanded { get; private set; }
    internal string? LastAddedTerm { get; private set; }
    internal bool IsBulkOpen { get; private set; }
    internal string PasteText { get; private set; } = string.Empty;
    internal string Delimiter { get; private set; } = "comma";
    internal int WordWindow { get; private set; } = WordPage;

    /// <summary>
    /// Source FileImporter (ApplicationScene.cs:700-703): plain text or CSV, one file, at most
    /// 1 MiB (LearningResourcesCoordinator.cs:285-302, 615-637).
    /// </summary>
    internal bool IsFileImporterPresented { get; private set; }

    // Source _chooseFileAfterImportSheet: Choose File closed the bulk sheet, and the chooser
    // opens from the sheet's Dismissed.
    private bool _chooseFileAfterSheet;
    internal const string FileContentTypes = "public.plain-text;public.comma-separated-values-text";
    internal const double FileMaxBytes = 1_048_576;

    internal bool IsNavigationBlocked
    {
        get
        {
            var detail = _presenter.Detail;
            return (detail.Phase is NativeResourceDetailPhase.Saving
                    or NativeResourceDetailPhase.Deleting)
                || detail.Reloading || detail.VocabularyBusy
                || _presenter.List.StarterBusy
                || _generating || _importing || _quickAdding;
        }
    }

    /// <summary>The list row awaiting the system delete dialog, with its title in the message.</summary>
    internal string? ListDeleteMessage
    {
        get
        {
            if (_pendingListDelete is not { } id)
                return null;
            var item = _presenter.List.Items.IsDefault ? null
                : _presenter.List.Items.FirstOrDefault(row => row.Id == id);
            var title = string.IsNullOrWhiteSpace(item?.Title)
                ? _text("NativeResources_Untitled") : item!.Title;
            return string.Format(CultureInfo.CurrentCulture, _text("Library_DeleteResourceConfirm"), title);
        }
    }

    internal string? FormDeleteMessage => _formOpen && !_creating
        && _presenter.Detail is { ShowDeleteConfirmation: true }
        && _presenter.Detail.Phase != NativeResourceDetailPhase.Deleting
            ? string.Format(CultureInfo.CurrentCulture, _text("Library_DeleteResourceConfirm"),
                string.IsNullOrWhiteSpace(ProjectFormState().Title)
                    ? _text("NativeResources_Untitled") : ProjectFormState().Title)
            : null;

    /// <summary>Source CountText: the listed count under the title.</summary>
    internal string CountText
    {
        get
        {
            var list = _presenter.List;
            return list.Phase != NativeResourceListPhase.Populated ? string.Empty
                : string.Format(CultureInfo.CurrentCulture, _text("Resources_ResourcesCount"),
                    list.Items.IsDefault ? 0 : list.Items.Length);
        }
    }

    internal int? LoadedCount =>
        _presenter.List is { Phase: NativeResourceListPhase.Populated or NativeResourceListPhase.Empty
            or NativeResourceListPhase.NoMatches, Items.IsDefault: false } list
        && !list.HasActiveFilters && string.IsNullOrEmpty(list.SearchText)
            ? list.Items.Length : null;

    // ------------------------------------------------------------------ list

    internal async Task OpenListAsync()
    {
        if (_disposed)
            return;
        _open = true;
        await LoadListAsync();
    }

    internal void Close()
    {
        if (_formOpen)
        {
            _presenter.CancelEdit();
            ForceCloseForm();
        }
        _pendingListDelete = null;
        ListFeedback = null;
        _open = false;
    }

    internal async Task LoadListAsync()
    {
        if (_disposed || _loadingList)
            return;
        _loadingList = true;
        try
        {
            var load = _presenter.LoadListAsync(_lifetime.Token, refreshInPlace: true);
            Publish();
            await load;
            Publish();
        }
        finally
        {
            _loadingList = false;
        }
    }

    internal void NoteResourcesWritten() => _presenter.NoteResourcesWritten();

    internal void Search(string text)
    {
        if (_disposed)
            return;
        _presenter.Search(text);
        Publish();
    }

    internal void FilterType(string? type) => FilterNow(type, _presenter.List.Language);

    internal void FilterLanguage(string? language) => FilterNow(_presenter.List.MediaType, language);

    private void FilterNow(string? mediaType, string? language)
    {
        if (_disposed || !Listed(mediaType, language))
            return;
        _presenter.Filter(mediaType, language);
        Publish();
    }

    private bool Listed(string? mediaType, string? language)
    {
        var list = _presenter.List;
        return (mediaType is null || Contains(list.Types, mediaType))
            && (language is null || Contains(list.Languages, language));

        static bool Contains(ImmutableArray<string> values, string value) =>
            !values.IsDefault && values.Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The search field removed a token: that filter clears.</summary>
    internal void KeepFilterTokens(IReadOnlyList<string> remaining)
    {
        if (_disposed)
            return;
        var list = _presenter.List;
        _presenter.Filter(remaining.Contains("type") ? list.MediaType : null,
            remaining.Contains("language") ? list.Language : null);
        Publish();
    }

    internal void SetSort(string field)
    {
        _presenter.SetSort(field);
        Publish();
    }

    internal void ToggleViewMode()
    {
        _presenter.SetViewMode(_presenter.List.ViewMode == NativeResourceViewMode.Grid
            ? NativeResourceViewMode.List : NativeResourceViewMode.Grid);
        Publish();
    }

    internal void ClearFilters()
    {
        _presenter.ClearFilters();
        Publish();
    }

    internal void ClearSearchAndFilters()
    {
        _presenter.ClearSearchAndFilters();
        Publish();
    }

    internal void DismissFeedback()
    {
        if (ListFeedback is null)
            return;
        ListFeedback = null;
        Publish();
    }

    internal async Task CreateStarterAsync()
    {
        if (_disposed || _presenter.List.StarterBusy)
            return;
        var create = _presenter.CreateStarterAsync(_lifetime.Token);
        Publish();
        var result = await create;
        if (_disposed || _presenter.List.Phase == NativeResourceListPhase.Blocked)
            return;
        if (result.Result == NativeResourceMutationResult.Success)
        {
            _presenter.Search(null);
            var list = _presenter.Filter(null, null);
            var language = list.Items.IsDefault ? null
                : list.Items.FirstOrDefault(item => item.Id == result.ResourceId)?.Language;
            ListFeedback = string.IsNullOrWhiteSpace(language)
                ? _text("NativeResources_SavedReloadError")
                : string.Format(CultureInfo.CurrentCulture, _text("Resources_StarterSuccess"), language);
        }
        else if (result.Result == NativeResourceMutationResult.AlreadyPresent)
            ListFeedback = _text("Resources_StarterExists");
        else
        {
            var key = result.ErrorKey ?? "Resources_StarterFailed";
            ListFeedback = key == "Resources_StarterFailed"
                ? string.Format(CultureInfo.CurrentCulture, _text(key), _text("NativeResources_SaveError"))
                : _text(key);
        }
        Publish();
    }

    internal void RequestListDelete(string id)
    {
        if (_disposed || IsNavigationBlocked || _pendingListDelete is not null)
            return;
        var item = _presenter.List.Items.IsDefault ? null
            : _presenter.List.Items.FirstOrDefault(row => row.Id == id);
        if (item is null || item.IsSmartResource)
            return;
        _pendingListDelete = id;
        Publish();
    }

    /// <summary>The dialog's Cancel or dismissal, one main-queue turn later (its Selected runs first).</summary>
    internal void CancelListDelete()
    {
        if (_pendingListDelete is not { } id)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (_disposed || _pendingListDelete != id)
                return;
            _pendingListDelete = null;
            Publish();
        });
    }

    internal async Task ConfirmListDeleteAsync()
    {
        if (_pendingListDelete is not { } id)
            return;
        _pendingListDelete = null;
        var result = await _presenter.DeleteListedAsync(id, _lifetime.Token);
        if (result == NativeResourceMutationResult.Success)
        {
            ListFeedback = _text("ResourceEdit_DeletedSuccess");
            if (_formOpen && _selectedId == id)
                ForceCloseForm();
            if (!_presenter.List.Items.IsDefault && _presenter.List.Items.Any(item => item.Id == id))
                await LoadListAsync();
        }
        else
            ListFeedback = NativeMyWordsText.Of(_text, NativeResourcePresenter.ListDeleteErrorKey(result),
                _presenter.List.Items.IsDefault ? null : _presenter.List.Items.FirstOrDefault(item => item.Id == id)?.Title);
        Publish();
    }

    // ------------------------------------------------------------------ form

    private bool FormHasUnsavedChanges => _presenter.HasUnsavedEdits
        || !string.IsNullOrWhiteSpace(PasteText) || !string.IsNullOrWhiteSpace(QuickQuery);

    internal void OpenCreate()
    {
        if (_disposed || _formOpen || IsNavigationBlocked)
            return;
        var state = _presenter.BeginCreate();
        if (state.Phase != NativeResourceDetailPhase.Creating)
        {
            ListFeedback = _text("NativeResources_LoadError");
            Publish();
            return;
        }
        ResetForm(creating: true);
        _formOpen = true;
        Publish();
    }

    internal async Task OpenAsync(string id)
    {
        if (_disposed || IsNavigationBlocked || string.IsNullOrWhiteSpace(id))
            return;
        if (_formOpen)
        {
            if (!_creating && _selectedId == id)
                return;
            if (FormHasUnsavedChanges)
            {
                _formErrorKey = "ResourceEdit_SaveBeforeOpeningAnother";
                Publish();
                return;
            }
            ForceCloseForm();
        }
        ResetForm(creating: false);
        var formGeneration = Interlocked.Read(ref _formGeneration);
        _selectedId = id;
        _formOpen = true;
        var load = _presenter.OpenAsync(id, _lifetime.Token);
        var study = LoadStudyHistoryAsync(id);
        Publish();
        await load;
        await study;
        if (IsCurrentForm(formGeneration, id))
        {
            if (_presenter.Detail is { Phase: NativeResourceDetailPhase.Ready, Resource.IsSmartResource: false })
                _presenter.BeginEdit();
            Publish();
        }
    }

    private void ResetForm(bool creating)
    {
        Interlocked.Increment(ref _formGeneration);
        _studyHistory?.Reset();
        _creating = creating;
        _selectedId = null;
        _formStatus = null;
        _formErrorKey = null;
        _fileStatus = null;
        QuickQuery = string.Empty;
        QuickNativeTerm = string.Empty;
        CreateWordExpanded = false;
        LastAddedTerm = null;
        IsQuickAddOpen = false;
        IsBulkOpen = false;
        _chooseFileAfterSheet = false;
        PasteText = string.Empty;
        Delimiter = "comma";
        WordWindow = WordPage;
    }

    private bool IsCurrentForm(long generation, string? selectedId) =>
        !_disposed && _formOpen
        && Interlocked.Read(ref _formGeneration) == generation
        && _selectedId == selectedId
        && _presenter.Detail.Phase != NativeResourceDetailPhase.Blocked;

    private NativeResourceStudyState StudyState =>
        _studyHistory is { } history && _formOpen && !_creating && history.State.ResourceId == _selectedId
            ? history.State
            : new NativeResourceStudyState(NativeResourceStudyPhase.Idle);

    private Task LoadStudyHistoryAsync(string id) =>
        _studyHistory?.LoadAsync(id, _lifetime.Token) ?? Task.CompletedTask;

    internal async Task RetryStudyHistoryAsync()
    {
        if (!_formOpen || _creating || _selectedId is not { } id || _studyHistory is null)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var load = _studyHistory.LoadAsync(id, _lifetime.Token);
        Publish();
        await load;
        if (IsCurrentForm(formGeneration, id))
            Publish();
    }

    private LearningResourceViewState ProjectFormState()
    {
        var state = _presenter.Detail;
        var resource = state.Resource;
        var draft = state.Draft;
        var words = (_creating ? draft?.StagedVocabulary : resource?.Vocabulary).GetValueOrDefault();
        if (words.IsDefault)
            words = ImmutableArray<NativeResourceVocabularyRow>.Empty;
        if (!_creating && draft is not null && !draft.StagedVocabulary.IsDefaultOrEmpty)
            words = words.AddRange(draft.StagedVocabulary);
        var suggestions = state.VocabularySearch?.Results ?? ImmutableArray<NativeResourceVocabularyRow>.Empty;
        if (suggestions.IsDefault)
            suggestions = [];
        return new LearningResourceViewState
        {
            Phase = state.Phase,
            Title = draft?.Title ?? resource?.Title ?? string.Empty,
            Description = draft?.Description ?? resource?.Description,
            MediaType = draft?.MediaType ?? resource?.MediaType,
            SourceKind = draft is null ? resource?.SourceKind : draft.SourceKind,
            HasSource = state.Phase != NativeResourceDetailPhase.ReadOnly
                && SentenceStudio.Services.WordSources.Counts(resource?.Id, resource?.IsSmartResource == true),
            Language = draft?.Language ?? resource?.Language,
            MediaUrl = draft?.MediaUrl ?? resource?.MediaUrl,
            Tags = draft?.Tags ?? resource?.Tags,
            Transcript = draft?.Transcript ?? resource?.Transcript,
            Translation = draft?.Translation ?? resource?.Translation,
            CreatedAt = resource?.CreatedAt ?? default,
            UpdatedAt = resource?.UpdatedAt ?? default,
            IsSmartResource = resource?.IsSmartResource == true
                || state.Phase == NativeResourceDetailPhase.ReadOnly,
            IsSaving = state.Phase == NativeResourceDetailPhase.Saving,
            IsReloading = state.Reloading,
            IsGenerating = _generating,
            IsImporting = _importing,
            IsQuickAddSearching = state.VocabularySearch?.Phase == NativeResourceVocabularySearchPhase.Searching,
            QuickAddResultsAvailable = state.VocabularySearch?.Phase == NativeResourceVocabularySearchPhase.Ready,
            IsQuickAddAttaching = _quickAdding || state.VocabularyBusy,
            CanQuickAdd = _presenter.CanQuickAdd,
            HasDraft = draft is not null,
            CanSave = state.LastSaveResult != ResourceMetadataUpdateResult.ValidationFailed,
            Vocabulary = words.Select(AsFormWord).ToArray(),
            QuickAddResults = suggestions.Select(AsFormWord).ToArray(),
            LanguageFixed = SentenceStudio.Services.MyWords.Is(resource?.Id),
            StoredTitle = resource?.Title,
            ErrorKey = _formErrorKey ?? state.ErrorKey ?? state.VocabularySearch?.ErrorKey,
            Status = _formStatus,
            FileStatus = _fileStatus,
            Sync = state.Sync,
            SyncErrorKey = state.SyncErrorKey,
            ShowDeleteConfirmation = state.ShowDeleteConfirmation,
            Study = StudyState,
        };
    }

    private static LearningResourceWord AsFormWord(NativeResourceVocabularyRow word) =>
        new(word.Id, word.TargetTerm, word.NativeTerm, word.Tags, word.LexicalUnitType);

    /// <summary>Source CanSave: a draft in an editable phase that did not fail validation.</summary>
    internal bool CanSave
    {
        get
        {
            var state = _presenter.Detail;
            return _formOpen && !IsNavigationBlocked && state.Draft is not null
                && state.LastSaveResult != ResourceMetadataUpdateResult.ValidationFailed
                && state.Phase is NativeResourceDetailPhase.Ready or NativeResourceDetailPhase.Creating
                    or NativeResourceDetailPhase.SaveError;
        }
    }

    internal void ChangeDraft(NativeResourceField field, string? value)
    {
        if (!_formOpen || IsNavigationBlocked)
            return;
        _presenter.ChangeDraft(field, value);
        _formStatus = null;
        _formErrorKey = null;
        _fileStatus = null;
        if (field == NativeResourceField.Language)
        {
            _quickSearch?.Cancel();
            QuickQuery = string.Empty;
            CreateWordExpanded = false;
        }
        Publish();
    }

    internal async Task ReloadFormAsync()
    {
        if (!_formOpen || IsNavigationBlocked)
            return;
        if (_creating && _selectedId is null
            && _presenter.Detail is { Phase: NativeResourceDetailPhase.LoadError,
                ErrorKey: "NativeResources_SavedReloadError" })
        {
            var committedId = _presenter.Detail.CommittedResourceId;
            ListFeedback = _text("NativeResources_SavedReloadError");
            ForceCloseForm();
            if (committedId is { Length: > 0 })
                await OpenAsync(committedId);
            return;
        }
        if (_presenter.Detail is { Phase: NativeResourceDetailPhase.LoadError,
                ErrorKey: "NativeResources_GenerationPartial" or "NativeResources_SavedReloadError",
                Resource: { }, Draft: { } })
        {
            await ReloadDraftAsync();
            return;
        }
        if (_selectedId is not { } id)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var load = _presenter.OpenAsync(id, _lifetime.Token);
        var study = LoadStudyHistoryAsync(id);
        Publish();
        await load;
        await study;
        if (!IsCurrentForm(formGeneration, id))
            return;
        if (_presenter.Detail is { Phase: NativeResourceDetailPhase.Ready, Resource.IsSmartResource: false })
            _presenter.BeginEdit();
        Publish();
    }

    /// <summary>The stack popped the form (Back leaves without saving, as the source does).</summary>
    internal void OnFormPopped()
    {
        if (!_formOpen)
            return;
        if (IsNavigationBlocked)
        {
            Publish();
            return;
        }
        _presenter.CancelEdit();
        ForceCloseForm();
        Publish();
    }

    private void ForceCloseForm()
    {
        Interlocked.Increment(ref _formGeneration);
        _formOpen = false;
        _selectedId = null;
        _creating = false;
        IsQuickAddOpen = false;
        IsBulkOpen = false;
        _chooseFileAfterSheet = false;
        IsFileImporterPresented = false;
        _quickSearch?.Cancel();
        _quickSearch?.Dispose();
        _quickSearch = null;
        Interlocked.Increment(ref _quickSearchVersion);
        _studyHistory?.Reset();
        _presenter.InvalidateDetail();
    }

    internal async Task SaveAsync()
    {
        if (!_formOpen || IsNavigationBlocked
            || _presenter.Detail is not { Draft: { }, Phase: NativeResourceDetailPhase.Ready
                or NativeResourceDetailPhase.Creating or NativeResourceDetailPhase.SaveError })
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        if (_creating && !string.IsNullOrWhiteSpace(PasteText)
            && !string.IsNullOrWhiteSpace(_presenter.Detail.Draft?.Title))
        {
            var import = _presenter.StageVocabularyFromText(PasteText, Delimiter);
            if (import.Result == NativeResourceMutationResult.Success && import.Added > 0)
                PasteText = string.Empty;
            else if (import.Result is not (NativeResourceMutationResult.Success
                or NativeResourceMutationResult.AlreadyPresent))
            {
                _formErrorKey = import.ErrorKey ?? "NativeResources_SaveError";
                Publish();
                return;
            }
        }
        _formStatus = null;
        _formErrorKey = null;
        _fileStatus = null;
        var save = _presenter.SaveAsync(_lifetime.Token);
        Publish();
        var saved = await save;
        if (!IsCurrentForm(formGeneration, selectedId))
            return;
        if (saved)
        {
            if (_creating)
            {
                _presenter.Search(null);
                _presenter.Filter(null, null);
                ListFeedback = _text("ResourceAdd_SavedSuccess");
                ForceCloseForm();
                Created?.Invoke();
            }
            else
            {
                _presenter.BeginEdit();
                _formStatus = _text("ResourceEdit_SavedSuccess");
            }
        }
        Publish();
    }

    internal async Task ReloadDraftAsync()
    {
        if (!_formOpen || IsNavigationBlocked)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        var reload = _presenter.ReloadDraftAsync(_lifetime.Token);
        Publish();
        var reloaded = await reload;
        if (!IsCurrentForm(formGeneration, selectedId))
            return;
        if (reloaded)
        {
            _formStatus = null;
            _formErrorKey = null;
        }
        Publish();
    }

    internal void RequestDelete()
    {
        if (!_formOpen || _creating || IsNavigationBlocked || ProjectFormState().IsSmartResource)
            return;
        if (_presenter.RequestDelete())
            Publish();
    }

    /// <summary>The form dialog's Cancel or dismissal, one main-queue turn later.</summary>
    internal void CancelDelete()
    {
        if (!_presenter.Detail.ShowDeleteConfirmation)
            return;
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (_disposed || !_presenter.Detail.ShowDeleteConfirmation
                || _presenter.Detail.Phase == NativeResourceDetailPhase.Deleting)
                return;
            _presenter.CancelDelete();
            Publish();
        });
    }

    internal async Task ConfirmDeleteAsync()
    {
        if (!_formOpen || _creating || IsNavigationBlocked || !_presenter.Detail.ShowDeleteConfirmation)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        var deletion = _presenter.ConfirmDeleteAsync(_lifetime.Token);
        Publish();
        var result = await deletion;
        if (!IsCurrentForm(formGeneration, selectedId))
            return;
        if (result == NativeResourceMutationResult.Success)
        {
            _presenter.Search(null);
            _presenter.Filter(null, null);
            ListFeedback = _text("ResourceEdit_DeletedSuccess");
            ForceCloseForm();
        }
        Publish();
    }

    internal async Task GenerateVocabularyAsync()
    {
        if (!_formOpen || _creating || IsNavigationBlocked)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        _generating = true;
        _formStatus = null;
        _formErrorKey = null;
        Publish();
        try
        {
            var result = await _presenter.GenerateVocabularyAsync(_lifetime.Token);
            if (!IsCurrentForm(formGeneration, selectedId))
                return;
            if (result.Result == NativeResourceMutationResult.Success)
                _formStatus = result.Added > 0
                    ? string.Format(CultureInfo.CurrentCulture, _text("ResourceEdit_GenerateSuccess"),
                        result.GeneratedTotal, result.CreatedCount, result.ExistingLinkedCount)
                    : _text("ResourceAdd_NoDuplicates");
            else
                _formErrorKey = result.ErrorKey ?? "ResourceEdit_GenerateFailed";
        }
        finally
        {
            _generating = false;
            if (IsCurrentForm(formGeneration, selectedId))
                Publish();
        }
    }

    internal void ShowMoreWords()
    {
        WordWindow += WordPage;
        Publish();
    }

    // ------------------------------------------------------------------ quick add

    internal void OpenQuickAdd()
    {
        if (!_formOpen || _creating || IsNavigationBlocked || !_presenter.CanQuickAdd)
            return;
        IsQuickAddOpen = true;
        LastAddedTerm = null;
        Publish();
    }

    internal void CloseQuickAdd()
    {
        if (!IsQuickAddOpen)
            return;
        IsQuickAddOpen = false;
        _quickSearch?.Cancel();
        QuickQuery = string.Empty;
        QuickNativeTerm = string.Empty;
        CreateWordExpanded = false;
        LastAddedTerm = null;
        Publish();
    }

    internal Task QuickQueryChangedAsync(string query)
    {
        if (query == QuickQuery)
            return Task.CompletedTask;
        QuickQuery = query;
        QuickNativeTerm = string.Empty;
        CreateWordExpanded = false;
        LastAddedTerm = null;
        return SearchVocabularyAsync(query);
    }

    internal void SetQuickNativeTerm(string value)
    {
        QuickNativeTerm = value;
        Publish();
    }

    internal void ExpandCreateWord()
    {
        CreateWordExpanded = !CreateWordExpanded;
        Publish();
    }

    private async Task SearchVocabularyAsync(string query)
    {
        if (!_formOpen || _creating || !_presenter.CanQuickAdd)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        _quickSearch?.Cancel();
        _quickSearch?.Dispose();
        var generation = Interlocked.Increment(ref _quickSearchVersion);
        using var search = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _quickSearch = search;
        try
        {
            var result = _presenter.SearchVocabularyAsync(query, search.Token);
            Publish();
            await result;
            if (IsCurrentForm(formGeneration, selectedId) && generation == Volatile.Read(ref _quickSearchVersion))
                Publish();
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_quickSearch, search))
                _quickSearch = null;
        }
    }

    internal Task AttachVocabularyAsync(string id) =>
        MutateVocabularyAsync(token => _presenter.AttachExistingVocabularyAsync(id, token),
            "VocabWordEdit_WordAdded", clearQuery: true,
            addedTerm: ProjectFormState().QuickAddResults.FirstOrDefault(word => word.Id == id)?.TargetTerm);

    /// <summary>A word was added elsewhere, perhaps to the open resource: its words are read again, the draft stays.</summary>
    internal async Task RefreshWordsAsync()
    {
        if (!_formOpen || _creating || IsNavigationBlocked)
            return;
        await _presenter.RefreshVocabularyAsync(_lifetime.Token);
        Publish();
    }

    internal Task CreateVocabularyAsync()
    {
        var target = QuickQuery.Trim();
        var native = QuickNativeTerm.Trim();
        return MutateVocabularyAsync(token => _presenter.CreateNewVocabularyAsync(target, native, token),
            "VocabWordEdit_WordAdded", clearQuery: true, addedTerm: target);
    }

    internal Task RemoveVocabularyAsync(string id)
    {
        if (!_formOpen || IsNavigationBlocked)
            return Task.CompletedTask;
        if (_presenter.RemoveStagedVocabulary(id))
        {
            Publish();
            return Task.CompletedTask;
        }
        return _creating ? Task.CompletedTask
            : MutateVocabularyAsync(token => _presenter.RemoveVocabularyAsync(id, token),
                "ResourceEdit_RemoveWord", clearQuery: false);
    }

    internal void SetStagedType(string id, LexicalUnitType kind)
    {
        if (_formOpen && !IsNavigationBlocked && _presenter.SetStagedLexicalUnitType(id, kind))
            Publish();
    }

    private async Task MutateVocabularyAsync(Func<CancellationToken, Task<NativeResourceMutationResult>> mutate,
        string successKey, bool clearQuery, string? addedTerm = null)
    {
        if (!_formOpen || _creating || IsNavigationBlocked)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        var fromSheet = clearQuery && IsQuickAddOpen;
        _quickAdding = true;
        _formErrorKey = null;
        Publish();
        try
        {
            var result = await mutate(_lifetime.Token);
            if (!IsCurrentForm(formGeneration, selectedId))
                return;
            if (result == NativeResourceMutationResult.Success)
            {
                if (clearQuery && _presenter.Detail.Phase == NativeResourceDetailPhase.Ready)
                {
                    QuickQuery = string.Empty;
                    QuickNativeTerm = string.Empty;
                    CreateWordExpanded = false;
                    LastAddedTerm = addedTerm;
                    await _presenter.SearchVocabularyAsync(string.Empty, _lifetime.Token);
                }
                if (!fromSheet)
                {
                    _formStatus = _presenter.Detail.Draft is { } draft && !draft.StagedVocabulary.IsDefaultOrEmpty
                        ? null : _text(successKey);
                    _formErrorKey = null;
                }
            }
            else if (_presenter.Detail.ErrorKey is null)
                _formErrorKey = "NativeResources_SaveError";
        }
        finally
        {
            _quickAdding = false;
            if (IsCurrentForm(formGeneration, selectedId))
                Publish();
        }
    }

    // ------------------------------------------------------------------ paste import

    internal void SetPasteText(string value)
    {
        PasteText = value;
        Publish();
    }

    internal void SetDelimiter(string value)
    {
        Delimiter = value == "tab" ? "tab" : "comma";
        Publish();
    }

    internal void OpenBulk()
    {
        if (!_formOpen || _creating || IsNavigationBlocked)
            return;
        IsBulkOpen = true;
        _chooseFileAfterSheet = false;
        Publish();
    }

    internal void CloseBulk()
    {
        if (!IsBulkOpen)
            return;
        IsBulkOpen = false;
        Publish();
    }

    /// <summary>
    /// Source ChooseFile (LearningResourcesCoordinator.cs:285-302): from the bulk sheet, Choose
    /// File closes the sheet, and the chooser opens in <see cref="OnSheetDismissed"/> once the
    /// sheet has gone (a view cannot present while its sheet is up).
    /// </summary>
    internal void ChooseFile()
    {
        if (!_formOpen || IsNavigationBlocked || IsFileImporterPresented)
            return;
        if (IsBulkOpen && !_creating)
        {
            _chooseFileAfterSheet = true;
            IsBulkOpen = false;
            Publish();
            return;
        }
        OpenFileImporter();
    }

    /// <summary>
    /// Source OnSheetDismissed: the bulk or quick-add sheet has gone. A swipe closes the open
    /// sheet; after Choose File the chooser opens now that nothing covers the form.
    /// </summary>
    internal void OnSheetDismissed(string reason)
    {
        if (!DismissReason.ByApp(reason))
        {
            _chooseFileAfterSheet = false;
            if (IsQuickAddOpen)
                CloseQuickAdd();
            else
                CloseBulk();
            return;
        }
        if (!_chooseFileAfterSheet)
            return;
        _chooseFileAfterSheet = false;
        if (!_formOpen || IsNavigationBlocked || IsBulkOpen || IsQuickAddOpen)
            return;
        OpenFileImporter();
    }

    private void OpenFileImporter()
    {
        if (IsFileImporterPresented)
            return;
        _fileStatus = null;
        IsFileImporterPresented = true;
        Publish();
    }

    /// <summary>The chooser closed (Dismissed, Cancelled or Failed); C# owns IsPresented.</summary>
    internal void OnFileImporterClosed()
    {
        if (!IsFileImporterPresented)
            return;
        IsFileImporterPresented = false;
        Publish();
    }

    internal async Task ImportFileAsync(byte[] content, string fileName)
    {
        IsFileImporterPresented = false;
        if (_disposed || !_formOpen || IsNavigationBlocked)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        _importing = true;
        _fileStatus = null;
        Publish();
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            var result = _creating
                ? await _presenter.StageVocabularyFromFileAsync(stream, content.Length, fileName, Delimiter,
                    _lifetime.Token)
                : await _presenter.ImportVocabularyFromFileAsync(stream, content.Length, fileName, Delimiter,
                    _lifetime.Token);
            if (IsCurrentForm(formGeneration, selectedId))
                ShowImportResult(result, fileName);
        }
        finally
        {
            _importing = false;
            if (IsCurrentForm(formGeneration, selectedId))
                Publish();
        }
    }

    /// <summary>Source OnFileImportError: tooLarge has its own message; any other code is a read error.</summary>
    internal void OnFileImportFailed(string code)
    {
        IsFileImporterPresented = false;
        if (_disposed || !_formOpen || _presenter.Detail.Phase == NativeResourceDetailPhase.Blocked)
        {
            Publish();
            return;
        }
        _fileStatus = _text(code == "tooLarge" ? "NativeResources_FileTooLarge" : "NativeResources_FileReadError");
        Publish();
    }

    internal async Task ImportVocabularyTextAsync()
    {
        var raw = PasteText;
        if (!_formOpen || IsNavigationBlocked || string.IsNullOrWhiteSpace(raw))
            return;
        IsBulkOpen = false;
        if (_creating)
        {
            ShowImportResult(_presenter.StageVocabularyFromText(raw, Delimiter));
            return;
        }
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        _importing = true;
        Publish();
        try
        {
            var result = await _presenter.ImportVocabularyFromTextAsync(raw, Delimiter, _lifetime.Token);
            if (IsCurrentForm(formGeneration, selectedId))
                ShowImportResult(result);
        }
        finally
        {
            _importing = false;
            if (IsCurrentForm(formGeneration, selectedId))
                Publish();
        }
    }

    private void ShowImportResult(NativeResourceImportResult result, string? fileName = null)
    {
        if (result.Result is NativeResourceMutationResult.Success or NativeResourceMutationResult.AlreadyPresent)
        {
            _formErrorKey = null;
            if (result.Added > 0)
            {
                _formStatus = string.Format(CultureInfo.CurrentCulture,
                    _text(_creating ? "ResourceAdd_ImportedCount" : "ResourceEdit_ImportedCount"), result.Added);
                PasteText = string.Empty;
                if (fileName is not null)
                    _fileStatus = string.Format(CultureInfo.CurrentCulture,
                        _text(_creating ? "ResourceAdd_FileImportStatus" : "ResourceEdit_FileImportStatus"),
                        result.Added, fileName);
            }
            else
                _formStatus = _text(fileName is null ? "ResourceAdd_NoDuplicates"
                    : _creating ? "ResourceAdd_NoDuplicatesInFile" : "ResourceEdit_NoDuplicatesInFile");
        }
        else
        {
            _formStatus = null;
            var key = result.ErrorKey ?? "NativeResources_SaveError";
            if (key is "ResourceAdd_FileImportFailed" or "ResourceEdit_FileImportFailed")
            {
                _formErrorKey = null;
                _fileStatus = string.Format(CultureInfo.CurrentCulture, _text(key), _text("Common_Error"));
            }
            else
                _formErrorKey = key;
        }
        Publish();
    }

    // ------------------------------------------------------------------ plumbing

    /// <summary>Source RunSafelyAsync: a failed action shows on the form or the list, never silently.</summary>
    internal async Task RunSafelyAsync(Func<Task> action)
    {
        var formGeneration = Interlocked.Read(ref _formGeneration);
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Native iOS Resources action failed.");
            if (_disposed || formGeneration != Interlocked.Read(ref _formGeneration)
                || _presenter.Detail.Phase == NativeResourceDetailPhase.Blocked)
                return;
            if (_formOpen)
                _formErrorKey = "NativeResources_SaveError";
            else
                ListFeedback = _text("NativeResources_LoadError");
            Publish();
        }
    }

    private void Publish()
    {
        if (_disposed)
            return;
        if (NSThread.IsMain)
            Changed?.Invoke();
        else
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (!_disposed)
                    Changed?.Invoke();
            });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _presenter.InvalidateSync();
        _presenter.InvalidateDetail();
        _lifetime.Cancel();
        _quickSearch?.Cancel();
        _quickSearch?.Dispose();
        Interlocked.Increment(ref _quickSearchVersion);
        _lifetime.Dispose();
    }
}
