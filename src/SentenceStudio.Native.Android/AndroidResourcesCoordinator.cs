using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Android;

internal sealed record AndroidResourceWord(
    string Id, string TargetTerm, string? NativeTerm, string? Tags,
    LexicalUnitType LexicalUnitType);

/// <summary>Projection of the shared detail state the Compose form renders.</summary>
internal sealed record AndroidResourceFormState
{
    /// <summary>A My Words list: its language cannot be changed.</summary>
    public bool LanguageFixed { get; init; }
    /// <summary>The title as it is stored, for a message that names the list.</summary>
    public string? StoredTitle { get; init; }
    internal NativeResourceDetailPhase Phase { get; init; } = NativeResourceDetailPhase.Loading;
    internal string Title { get; init; } = string.Empty;
    internal string? Description { get; init; }
    internal string? MediaType { get; init; }
    /// <summary>Where the resource is from, as chosen; <see cref="HasSource"/> is false for one that does not say (a smart list, My Words).</summary>
    internal string? SourceKind { get; init; }
    internal bool HasSource { get; init; }
    internal string? Language { get; init; }
    internal string? MediaUrl { get; init; }
    internal string? Tags { get; init; }
    internal string? Transcript { get; init; }
    internal string? Translation { get; init; }
    internal DateTime CreatedAt { get; init; }
    internal DateTime UpdatedAt { get; init; }
    internal bool IsSmartResource { get; init; }
    internal bool IsSaving { get; init; }
    internal bool IsReloading { get; init; }
    internal bool IsGenerating { get; init; }
    internal bool IsImporting { get; init; }
    internal bool IsQuickAddSearching { get; init; }
    internal bool IsQuickAddAttaching { get; init; }
    internal bool QuickAddResultsAvailable { get; init; }
    internal bool CanQuickAdd { get; init; }
    internal bool HasDraft { get; init; }
    internal bool CanSave { get; init; } = true;
    internal IReadOnlyList<AndroidResourceWord> Vocabulary { get; init; } = [];
    internal IReadOnlyList<AndroidResourceWord> QuickAddResults { get; init; } = [];
    internal string? ErrorKey { get; init; }
    internal string? Status { get; init; }
    internal string? FileStatus { get; init; }
    internal NativeResourceSyncPhase Sync { get; init; }
    internal string? SyncErrorKey { get; init; }
    internal bool ShowDeleteConfirmation { get; init; }
    /// <summary>The resource's study history (issue #219); Idle while creating.</summary>
    internal NativeResourceStudyState Study { get; init; } =
        new(NativeResourceStudyPhase.Idle);

    internal bool IsBusy => IsSaving || IsReloading || IsGenerating || IsImporting
        || IsQuickAddAttaching
        || Phase is NativeResourceDetailPhase.Saving or NativeResourceDetailPhase.Deleting;

    internal bool IsUnavailable => Phase is NativeResourceDetailPhase.Idle
        or NativeResourceDetailPhase.Loading or NativeResourceDetailPhase.NotFound
        or NativeResourceDetailPhase.LoadError or NativeResourceDetailPhase.Blocked;

    internal bool IsEditable => !IsSmartResource
        && Phase is NativeResourceDetailPhase.Ready
            or NativeResourceDetailPhase.Creating
            or NativeResourceDetailPhase.SaveError;
}

/// <summary>
/// Android orchestration of the shared <see cref="NativeResourcePresenter"/>.
/// It mirrors the iOS Resources coordinator's user-visible outcomes (feedback,
/// close-after-create, stay-after-edit, delete confirmation, quick add, bulk
/// import and generation) but holds no Android UI types so Compose rendering
/// stays a pure projection and the workflow is testable on the host.
/// </summary>
internal sealed partial class AndroidResourcesCoordinator : IDisposable
{
    internal const string Comma = "comma";
    internal const string Tab = "tab";

    private readonly NativeResourcePresenter _presenter;

    /// <summary>The presenter behind the open resource, for Sam's description of the screen.</summary>
    internal NativeResourcePresenter Presenter => _presenter;
    private readonly ILogger _logger;
    private readonly Func<string, string> _text;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _quickSearch;
    private long _quickSearchVersion;
    private long _formGeneration;
    private string? _selectedId;
    private string? _formStatus;
    private string? _formErrorKey;
    private string? _fileStatus;
    private bool _loadingList;
    private bool _generating;
    private bool _importing;
    private bool _quickAdding;
    private bool _filePicking;
    private bool _disposed;

    internal AndroidResourcesCoordinator(
        NativeResourcePresenter presenter, ILogger logger, Func<string, string> text,
        NativeResourceStudyHistory? studyHistory = null)
    {
        _presenter = presenter;
        _logger = logger;
        _text = text;
        _studyHistory = studyHistory;
    }

    internal event Action? Changed;
    internal event Action<bool>? FormOpenChanged;

    internal bool IsFormOpen { get; private set; }
    internal bool IsCreating { get; private set; }
    internal string? ListFeedback { get; private set; }
    internal string QuickQuery { get; private set; } = string.Empty;
    internal string QuickNativeTerm { get; private set; } = string.Empty;
    internal string PasteText { get; private set; } = string.Empty;
    internal string Delimiter { get; private set; } = Comma;
    internal bool BulkExpanded { get; private set; }
    internal bool CreateWordExpanded { get; private set; }
    internal NativeResourceListState ListState => _presenter.List;
    internal bool IsStarterBusy => _presenter.List.StarterBusy;
    internal bool CanQuickAdd => _presenter.CanQuickAdd;

    /// <summary>Identity of the open form; a file pick result applies only to the form that launched it.</summary>
    internal long FormGeneration => Interlocked.Read(ref _formGeneration);

    /// <summary>
    /// Bumped after a quick-add attach or create succeeds, so the Compose field
    /// takes focus back for the next word (source FocusQuickAddInputAsync).
    /// </summary>
    internal int QuickFocusVersion { get; private set; }

    /// <summary>A system document pick is in flight for this form.</summary>
    internal bool IsFilePickPending => _filePicking;

    internal bool IsNavigationBlocked
    {
        get
        {
            var detail = _presenter.Detail;
            return detail.Phase is NativeResourceDetailPhase.Saving
                    or NativeResourceDetailPhase.Deleting
                || detail.Reloading || detail.VocabularyBusy
                || _presenter.List.StarterBusy
                || _generating || _importing || _quickAdding;
        }
    }

    /// <summary>Suggestions show only while a query is typed and the create row is closed.</summary>
    internal bool ShowQuickSuggestions => IsFormOpen && !IsCreating
        && !CreateWordExpanded && !string.IsNullOrWhiteSpace(QuickQuery)
        && _presenter.Detail.VocabularySearch?.Phase is
            NativeResourceVocabularySearchPhase.Searching
            or NativeResourceVocabularySearchPhase.Ready;

    internal AndroidResourceFormState FormState => ProjectFormState();

    internal void OnBrowserAppeared() => Run(LoadListAsync);

    /// <summary>A word was added elsewhere, perhaps to the open resource: its words are read again, the draft stays.</summary>
    internal void OnWordsAddedElsewhere() => Run(async () =>
    {
        await LoadListAsync();
        if (!IsFormOpen || IsCreating || IsNavigationBlocked)
            return;
        await _presenter.RefreshVocabularyAsync(_lifetime.Token);
        Publish();
    });

    internal void Search(string? query)
    {
        if (_disposed || string.Equals(_presenter.List.SearchText,
            query ?? string.Empty, StringComparison.Ordinal))
            return;
        _presenter.Search(query);
        Publish();
    }

    internal void FilterType(string? type)
    {
        if (_disposed)
            return;
        _presenter.Filter(type, _presenter.List.Language);
        Publish();
    }

    internal void FilterLanguage(string? language)
    {
        if (_disposed)
            return;
        _presenter.Filter(_presenter.List.MediaType, language);
        Publish();
    }

    internal void SetViewMode(NativeResourceViewMode mode)
    {
        if (_disposed)
            return;
        _presenter.SetViewMode(mode);
        Publish();
    }

    internal void Open(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return;
        Run(() => OpenAsync(id));
    }

    internal void OpenCreate()
    {
        if (_disposed || IsFormOpen || IsNavigationBlocked)
            return;
        var state = _presenter.BeginCreate();
        if (state.Phase != NativeResourceDetailPhase.Creating)
        {
            ListFeedback = _text("NativeResources_LoadError");
            Publish();
            return;
        }
        ResetForm(creating: true);
        IsFormOpen = true;
        FormOpenChanged?.Invoke(true);
        Publish();
    }

    /// <summary>Back/Cancel: discards the draft and returns to the browser.</summary>
    internal bool CloseForm()
    {
        if (!IsFormOpen || IsNavigationBlocked)
            return false;
        _presenter.CancelEdit();
        CloseFormCore();
        return true;
    }

    internal void ChangeDraft(NativeResourceField field, string? value)
    {
        if (!IsFormOpen || IsNavigationBlocked)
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

    internal void Save() => Run(SaveAsync);
    internal void ReloadDraft() => Run(ReloadDraftAsync);
    internal void RetryForm() => Run(ReloadFormAsync);
    internal void RetryStudyHistory() => Run(RetryStudyHistoryAsync);
    internal void CreateStarter() => Run(CreateStarterAsync);
    internal void Generate() => Run(GenerateVocabularyAsync);
    internal void ReloadList() => Run(LoadListAsync);

    internal void RequestDelete()
    {
        if (!IsFormOpen || IsCreating || IsNavigationBlocked
            || ProjectFormState().IsSmartResource)
            return;
        if (_presenter.RequestDelete())
            Publish();
    }

    internal void CancelDelete()
    {
        _presenter.CancelDelete();
        Publish();
    }

    internal void ConfirmDelete() => Run(DeleteResourceAsync);

    internal void QuickQueryChanged(string query)
    {
        if (!IsFormOpen || IsCreating)
            return;
        QuickQuery = query ?? string.Empty;
        CreateWordExpanded = false;
        Publish();
        Run(() => SearchVocabularyAsync(QuickQuery));
    }

    internal void QuickNativeTermChanged(string value)
    {
        QuickNativeTerm = value ?? string.Empty;
        Publish();
    }

    internal void ExpandCreateWord()
    {
        if (!IsFormOpen || IsCreating || IsNavigationBlocked
            || string.IsNullOrWhiteSpace(QuickQuery))
            return;
        CreateWordExpanded = true;
        Publish();
    }

    /// <summary>IME action on the quick-add field: attach the first match, else open create.</summary>
    internal void SubmitQuickQuery()
    {
        if (!ShowQuickSuggestions || _presenter.Detail.VocabularySearch is not {
            Phase: NativeResourceVocabularySearchPhase.Ready } search)
            return;
        if (search.Results.IsDefaultOrEmpty)
            ExpandCreateWord();
        else
            AttachWord(search.Results[0].Id);
    }

    internal void AttachWord(string id) => Run(() => MutateVocabularyAsync(
        token => _presenter.AttachExistingVocabularyAsync(id, token),
        "VocabWordEdit_WordAdded", clearQuery: true));

    internal void CreateWord()
    {
        var target = QuickQuery.Trim();
        var native = QuickNativeTerm.Trim();
        Run(() => MutateVocabularyAsync(
            token => _presenter.CreateNewVocabularyAsync(target, native, token),
            "VocabWordEdit_WordAdded", clearQuery: true));
    }

    internal void RemoveWord(string id)
    {
        if (!IsFormOpen || IsNavigationBlocked)
            return;
        if (_presenter.RemoveStagedVocabulary(id))
            Publish();
        else if (!IsCreating)
            Run(() => MutateVocabularyAsync(
                token => _presenter.RemoveVocabularyAsync(id, token),
                "ResourceEdit_RemoveWord", clearQuery: false));
    }

    internal void SetWordType(string id, LexicalUnitType kind)
    {
        if (IsFormOpen && !IsNavigationBlocked
            && _presenter.SetStagedLexicalUnitType(id, kind))
            Publish();
    }

    internal void PasteTextChanged(string value)
    {
        PasteText = value ?? string.Empty;
        Publish();
    }

    internal void DelimiterChanged(string value)
    {
        Delimiter = value == Tab ? Tab : Comma;
        Publish();
    }

    internal void ToggleBulk()
    {
        BulkExpanded = !BulkExpanded;
        Publish();
    }

    internal void ImportText() => Run(() => ImportVocabularyTextAsync(PasteText, Delimiter));

    /// <summary>
    /// Choose File: marks a system document pick in flight and returns the form
    /// it belongs to, or null when the form cannot take a file now.
    /// </summary>
    internal long? BeginFilePick()
    {
        if (!IsFormOpen || IsNavigationBlocked || _filePicking
            || !IsCreating && (ProjectFormState().IsSmartResource || !BulkExpanded))
            return null;
        _fileStatus = null;
        _filePicking = true;
        Publish();
        return Interlocked.Read(ref _formGeneration);
    }

    /// <summary>The picker was cancelled: nothing is imported and no status is shown.</summary>
    internal void CancelFilePick(long formGeneration)
    {
        if (!IsPickForCurrentForm(formGeneration))
            return;
        _filePicking = false;
        Publish();
    }

    /// <summary>The picker could not open or the picked file could not be read.</summary>
    internal void FilePickFailed(long formGeneration, string errorKey)
    {
        if (!IsPickForCurrentForm(formGeneration))
            return;
        _filePicking = false;
        _fileStatus = _text(errorKey);
        Publish();
    }

    /// <summary>
    /// The picked .txt/.csv bytes (at most one byte over the 1 MB limit, so the
    /// shared reader can report an oversize file) for the form that launched the pick.
    /// </summary>
    internal void ImportFile(long formGeneration, byte[] content, string fileName)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!IsPickForCurrentForm(formGeneration))
            return;
        _filePicking = false;
        Publish();
        Run(() => ImportVocabularyFileAsync(content, fileName, Delimiter));
    }

    private bool IsPickForCurrentForm(long formGeneration) =>
        !_disposed && _filePicking && IsFormOpen
        && Interlocked.Read(ref _formGeneration) == formGeneration;

    private async Task LoadListAsync()
    {
        if (_loadingList || _disposed)
            return;
        _loadingList = true;
        try
        {
            var load = _presenter.LoadListAsync(_lifetime.Token);
            Publish();
            await load;
            Publish();
        }
        finally
        {
            _loadingList = false;
        }
    }

    private async Task OpenAsync(string id)
    {
        if (_disposed || IsNavigationBlocked)
            return;
        if (IsFormOpen)
        {
            // Beside the list (the Library split view) another resource can be chosen while one
            // is open, as on iOS: unsaved edits stay, and the form says to save them first.
            if (!IsCreating && _selectedId == id)
                return;
            if (FormHasUnsavedChanges)
            {
                _formErrorKey = "ResourceEdit_SaveBeforeOpeningAnother";
                Publish();
                return;
            }
            _presenter.CancelEdit();
            CloseFormCore(notify: false);
        }
        ResetForm(creating: false);
        var formGeneration = Interlocked.Read(ref _formGeneration);
        _selectedId = id;
        IsFormOpen = true;
        FormOpenChanged?.Invoke(true);
        var load = _presenter.OpenAsync(id, _lifetime.Token);
        // The study history reads beside the resource; the form shows both together.
        var study = LoadStudyHistoryAsync(id);
        Publish();
        await load;
        await study;
        if (IsCurrentForm(formGeneration, id))
        {
            if (_presenter.Detail is {
                Phase: NativeResourceDetailPhase.Ready,
                Resource: { IsSmartResource: false } })
                _presenter.BeginEdit();
            Publish();
        }
    }

    private void ResetForm(bool creating)
    {
        Interlocked.Increment(ref _formGeneration);
        _studyHistory?.Reset();
        IsCreating = creating;
        _selectedId = null;
        _formStatus = null;
        _formErrorKey = null;
        _fileStatus = null;
        _filePicking = false;
        QuickQuery = string.Empty;
        QuickNativeTerm = string.Empty;
        PasteText = string.Empty;
        Delimiter = Comma;
        BulkExpanded = false;
        CreateWordExpanded = false;
    }

    private bool IsCurrentForm(long generation, string? selectedId) =>
        !_disposed && IsFormOpen
        && Interlocked.Read(ref _formGeneration) == generation
        && _selectedId == selectedId
        && _presenter.Detail.Phase != NativeResourceDetailPhase.Blocked;

    private AndroidResourceFormState ProjectFormState()
    {
        var state = _presenter.Detail;
        var resource = state.Resource;
        var draft = state.Draft;
        var words = (IsCreating
            ? draft?.StagedVocabulary : resource?.Vocabulary).GetValueOrDefault();
        if (words.IsDefault)
            words = ImmutableArray<NativeResourceVocabularyRow>.Empty;
        if (!IsCreating && draft is not null
            && !draft.StagedVocabulary.IsDefaultOrEmpty)
            words = words.AddRange(draft.StagedVocabulary);
        var suggestions = state.VocabularySearch?.Results
            ?? ImmutableArray<NativeResourceVocabularyRow>.Empty;
        if (suggestions.IsDefault)
            suggestions = [];
        return new AndroidResourceFormState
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
            IsQuickAddSearching = state.VocabularySearch?.Phase
                == NativeResourceVocabularySearchPhase.Searching,
            QuickAddResultsAvailable = state.VocabularySearch?.Phase
                == NativeResourceVocabularySearchPhase.Ready,
            IsQuickAddAttaching = _quickAdding || state.VocabularyBusy,
            CanQuickAdd = _presenter.CanQuickAdd,
            HasDraft = draft is not null,
            CanSave = state.LastSaveResult != ResourceMetadataUpdateResult.ValidationFailed,
            Vocabulary = words.Select(AsWord).ToArray(),
            QuickAddResults = suggestions.Select(AsWord).ToArray(),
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

    private static AndroidResourceWord AsWord(NativeResourceVocabularyRow word) =>
        new(word.Id, word.TargetTerm, word.NativeTerm, word.Tags, word.LexicalUnitType);

    private async Task ReloadFormAsync()
    {
        if (!IsFormOpen || IsNavigationBlocked)
            return;
        if (IsCreating && _selectedId is null
            && _presenter.Detail is {
                Phase: NativeResourceDetailPhase.LoadError,
                ErrorKey: "NativeResources_SavedReloadError" })
        {
            var committedId = _presenter.Detail.CommittedResourceId;
            ListFeedback = _text("NativeResources_SavedReloadError");
            CloseFormCore();
            if (committedId is { Length: > 0 })
                await OpenAsync(committedId);
            return;
        }
        if (_presenter.Detail is {
            Phase: NativeResourceDetailPhase.LoadError,
            ErrorKey: "NativeResources_GenerationPartial"
                or "NativeResources_SavedReloadError",
            Resource: { },
            Draft: { } })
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
        if (_presenter.Detail is {
            Phase: NativeResourceDetailPhase.Ready,
            Resource: { IsSmartResource: false } })
            _presenter.BeginEdit();
        Publish();
    }

    private bool FormHasUnsavedChanges => _presenter.HasUnsavedEdits
        || !string.IsNullOrWhiteSpace(PasteText) || !string.IsNullOrWhiteSpace(QuickQuery);

    /// <param name="notify">False when another resource opens in its place: the shell's "form closed" return does not run.</param>
    private void CloseFormCore(bool notify = true)
    {
        if (!IsFormOpen)
            return;
        Interlocked.Increment(ref _formGeneration);
        IsFormOpen = false;
        _selectedId = null;
        IsCreating = false;
        CreateWordExpanded = false;
        _filePicking = false;
        _quickSearch?.Cancel();
        _quickSearch?.Dispose();
        _quickSearch = null;
        Interlocked.Increment(ref _quickSearchVersion);
        _studyHistory?.Reset();
        _presenter.InvalidateDetail();
        if (notify)
            FormOpenChanged?.Invoke(false);
        Publish();
    }

    private async Task SaveAsync()
    {
        if (!IsFormOpen || IsNavigationBlocked
            || _presenter.Detail is not {
                Draft: { },
                Phase: NativeResourceDetailPhase.Ready
                    or NativeResourceDetailPhase.Creating
                    or NativeResourceDetailPhase.SaveError })
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        // Source ResourceAdd appends leftover pasted vocabulary on Save.
        if (IsCreating && !string.IsNullOrWhiteSpace(PasteText)
            && !string.IsNullOrWhiteSpace(_presenter.Detail.Draft?.Title))
        {
            var import = _presenter.StageVocabularyFromText(PasteText, Delimiter);
            if (import.Result == NativeResourceMutationResult.Success && import.Added > 0)
                PasteText = string.Empty;
            else if (import.Result is not
                (NativeResourceMutationResult.Success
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
            if (IsCreating)
            {
                _presenter.Search(null);
                _presenter.Filter(null, null);
                ListFeedback = _text("ResourceAdd_SavedSuccess");
                CloseFormCore();
            }
            else
            {
                _presenter.BeginEdit();
                _formStatus = _text("ResourceEdit_SavedSuccess");
                Publish();
            }
        }
        else
            Publish();
    }

    private async Task ReloadDraftAsync()
    {
        if (!IsFormOpen || IsNavigationBlocked)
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

    private async Task CreateStarterAsync()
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
            var language = list.Items.IsDefault ? null : list.Items.FirstOrDefault(item =>
                item.Id == result.ResourceId)?.Language;
            ListFeedback = string.IsNullOrWhiteSpace(language)
                ? _text("NativeResources_SavedReloadError")
                : string.Format(CultureInfo.CurrentCulture,
                    _text("Resources_StarterSuccess"), language);
        }
        else if (result.Result == NativeResourceMutationResult.AlreadyPresent)
            ListFeedback = _text("Resources_StarterExists");
        else
        {
            var key = result.ErrorKey ?? "Resources_StarterFailed";
            ListFeedback = key == "Resources_StarterFailed"
                ? string.Format(CultureInfo.CurrentCulture,
                    _text(key), _text("NativeResources_SaveError"))
                : _text(key);
        }
        Publish();
    }

    private async Task DeleteResourceAsync()
    {
        if (!IsFormOpen || IsCreating || IsNavigationBlocked
            || !_presenter.Detail.ShowDeleteConfirmation)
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
            CloseFormCore();
        }
        else
            Publish();
    }

    private async Task GenerateVocabularyAsync()
    {
        if (!IsFormOpen || IsCreating || IsNavigationBlocked)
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
                    ? string.Format(CultureInfo.CurrentCulture,
                        _text("ResourceEdit_GenerateSuccess"),
                        result.GeneratedTotal, result.CreatedCount,
                        result.ExistingLinkedCount)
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

    private async Task SearchVocabularyAsync(string query)
    {
        if (!IsFormOpen || IsCreating || !_presenter.CanQuickAdd)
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
            if (IsCurrentForm(formGeneration, selectedId)
                && generation == Volatile.Read(ref _quickSearchVersion))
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

    private async Task MutateVocabularyAsync(
        Func<CancellationToken, Task<NativeResourceMutationResult>> mutate,
        string successKey, bool clearQuery)
    {
        if (!IsFormOpen || IsCreating || IsNavigationBlocked)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        var restoreFocus = false;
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
                _formStatus = _presenter.Detail.Draft is { } draft
                    && !draft.StagedVocabulary.IsDefaultOrEmpty
                    ? null : _text(successKey);
                _formErrorKey = null;
                if (clearQuery
                    && _presenter.Detail.Phase == NativeResourceDetailPhase.Ready)
                {
                    QuickQuery = string.Empty;
                    QuickNativeTerm = string.Empty;
                    CreateWordExpanded = false;
                    await _presenter.SearchVocabularyAsync(string.Empty, _lifetime.Token);
                    restoreFocus = true;
                }
            }
            else if (_presenter.Detail.ErrorKey is null)
                _formErrorKey = "NativeResources_SaveError";
        }
        finally
        {
            _quickAdding = false;
            if (IsCurrentForm(formGeneration, selectedId))
            {
                // The field was disabled while attaching, which cleared its focus;
                // the next composition (field enabled again) takes it back.
                if (restoreFocus)
                    QuickFocusVersion++;
                Publish();
            }
        }
    }

    private async Task ImportVocabularyTextAsync(string raw, string delimiter)
    {
        if (!IsFormOpen || IsNavigationBlocked || string.IsNullOrWhiteSpace(raw))
            return;
        if (IsCreating)
        {
            ShowImportResult(_presenter.StageVocabularyFromText(raw, delimiter));
            return;
        }
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        _importing = true;
        Publish();
        try
        {
            var result = await _presenter.ImportVocabularyFromTextAsync(
                raw, delimiter, _lifetime.Token);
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

    /// <summary>Same outcome as the iOS file importer path: the shared presenter validates type, size and owner.</summary>
    private async Task ImportVocabularyFileAsync(
        byte[] content, string fileName, string delimiter)
    {
        if (!IsFormOpen || IsNavigationBlocked)
            return;
        var formGeneration = Interlocked.Read(ref _formGeneration);
        var selectedId = _selectedId;
        _importing = true;
        _fileStatus = null;
        Publish();
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            var result = IsCreating
                ? await _presenter.StageVocabularyFromFileAsync(
                    stream, content.Length, fileName, delimiter, _lifetime.Token)
                : await _presenter.ImportVocabularyFromFileAsync(
                    stream, content.Length, fileName, delimiter, _lifetime.Token);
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

    private void ShowImportResult(
        NativeResourceImportResult result, string? fileName = null)
    {
        if (result.Result is NativeResourceMutationResult.Success
            or NativeResourceMutationResult.AlreadyPresent)
        {
            _formErrorKey = null;
            if (result.Added > 0)
            {
                _formStatus = string.Format(CultureInfo.CurrentCulture,
                    _text(IsCreating
                        ? "ResourceAdd_ImportedCount" : "ResourceEdit_ImportedCount"),
                    result.Added);
                // Only a paste import consumed the paste box; a file import leaves its text.
                if (fileName is null)
                    PasteText = string.Empty;
                if (fileName is not null)
                    _fileStatus = string.Format(CultureInfo.CurrentCulture,
                        _text(IsCreating
                            ? "ResourceAdd_FileImportStatus"
                            : "ResourceEdit_FileImportStatus"),
                        result.Added, fileName);
            }
            else
                _formStatus = _text(fileName is not null
                    ? IsCreating ? "ResourceAdd_NoDuplicatesInFile"
                        : "ResourceEdit_NoDuplicatesInFile"
                    : "ResourceAdd_NoDuplicates");
        }
        else
        {
            _formStatus = null;
            var key = result.ErrorKey ?? "NativeResources_SaveError";
            if (key is "ResourceAdd_FileImportFailed"
                or "ResourceEdit_FileImportFailed")
            {
                _formErrorKey = null;
                _fileStatus = string.Format(CultureInfo.CurrentCulture,
                    _text(key), _text("Common_Error"));
            }
            else
                _formErrorKey = key;
        }
        Publish();
    }

    private void Run(Func<Task> action)
    {
        if (_disposed)
            return;
        _ = RunSafelyAsync(action, Interlocked.Read(ref _formGeneration));
    }

    private async Task RunSafelyAsync(Func<Task> action, long formGeneration)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Native Android Resources action failed.");
            if (_disposed || formGeneration != Interlocked.Read(ref _formGeneration)
                || _presenter.Detail.Phase == NativeResourceDetailPhase.Blocked)
                return;
            if (IsFormOpen)
                _formErrorKey = "NativeResources_SaveError";
            else
                ListFeedback = _text("NativeResources_LoadError");
            Publish();
        }
    }

    private void Publish()
    {
        if (!_disposed)
            Changed?.Invoke();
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
