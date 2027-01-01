using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library's Resources page and resource form (source ApplicationController.EnsureResources
/// and the LearningResources partials) on the shared NativeResourcePresenter.
/// </summary>
internal sealed partial class AppController
{
    private AppResourcesBrowser? _resources;
    private (string Owner, int Count)? _resourceCount;

    internal AppResourcesBrowser? Resources => _resources is { IsOpen: true } resources ? resources : null;

    /// <summary>The Library's Resources count: the owner's last unfiltered list read.</summary>
    internal int? LibraryResourceCount =>
        _resourceCount is { } counted && LibraryOwner() == counted.Owner ? counted.Count : null;

    // A form Study opened also counts: the source refuses Library rows and Quick Add while any
    // resource form is open (ApplicationController.Library.cs OpenLibraryQuickAdd/OpenLibraryPage).
    private bool IsLibraryPageOpen =>
        Skills is not null || Vocabulary is not null || IsLibraryPairsOpen || Resources is not null || IsImportOpen || IsYouTubeOpen
        || IsResourceFormFromStudy || NewWord is not null;

    // Source ApplicationController._resourceFormFromDashboard: Study opened the resource form, so
    // its close goes back to the Study tab.
    private bool _resourceFormFromStudy;

    /// <summary>Source IsResourceFormFromStudy (App/ApplicationController.cs:137).</summary>
    internal bool IsResourceFormFromStudy => _resourceFormFromStudy && _resources?.IsFormOpen == true;

    /// <summary>
    /// The browser whose form the Library draws: the Resources list's, or the form Study opened
    /// with no Resources list under it.
    /// </summary>
    internal AppResourcesBrowser? ResourceForm => Resources ?? (IsResourceFormFromStudy ? _resources : null);

    /// <summary>
    /// Source HasLibraryEditor (App/ApplicationController.Library.cs:127): Save or Cancel decides
    /// how the open editor closes, so nothing from another tab replaces it. A smart resource
    /// being read is not an editor.
    /// </summary>
    internal bool HasLibraryEditor =>
        _resources is { IsFormOpen: true } resources && (resources.IsCreating || !resources.FormState.IsSmartResource)
        || _vocabulary?.IsFormOpen == true || NewWord is not null || Skills?.IsFormOpen == true || HasPairsChild
        || YouTubeChannel is not null;

    // Source NavigationBlocked (App/ApplicationController.cs:190).
    private bool IsLibraryNavigationBlocked => IsBusy
        || _resources?.IsNavigationBlocked == true || _skills?.IsPending == true
        || _vocabulary?.IsNavigationBlocked == true || _newWord?.IsSaving == true || _import?.IsNavigationBlocked == true
        || _youTube?.IsNavigationBlocked == true || _youTubeChannel?.IsNavigationBlocked == true
        || _samSlotPhase == SamSlotPhase.CheckingShown;

    /// <summary>
    /// Source OpenResourceFromDashboard (App/ApplicationController.cs:1044-1073): a resource title
    /// in the plan's Insight opens that resource in the Library tab. An open Library editor is
    /// shown instead; a form that does not open leaves Study selected.
    /// </summary>
    internal void OpenResourceFromStudy(string? id)
    {
        if (_disposed || !HasAuthenticatedShell || SelectedTab != StudyTab || IsLibraryNavigationBlocked
            || string.IsNullOrWhiteSpace(id) || IsQuizOpen || IsActivityOpen || IsStudyPairsOpen
            || Dashboard.Phase != NativePhase.Ready
            || Dashboard.Narrative?.Resources.Any(resource => resource.Id == id) != true)
            return;
        if (HasLibraryEditor)
        {
            SelectTab(LibraryTab);
            return;
        }
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Study resource navigation refused an absent or untrusted owner.");
            return;
        }
        if (EnsureResources(owner) is not { } resources)
            return;
        if (resources.IsFormOpen)
            resources.OnFormPopped();
        _resourceFormFromStudy = true;
        // The form opens before the first await and the load finishes on it. It opens before the
        // tab changes, so the Library's count read does not see the flag without a form.
        RunResources(() => resources.OpenAsync(id));
        if (!resources.IsFormOpen)
        {
            _resourceFormFromStudy = false;
            Publish();
            return;
        }
        SelectTab(LibraryTab);
    }

    /// <summary>
    /// Source OpenResourceAddFromDashboard/OpenResourceCreate (App/ApplicationController.cs:1107-1139):
    /// the new learner's Add a Resource opens the add form above the Library's Resources list.
    /// An open editor, Import or YouTube page is shown instead, so its draft is kept.
    /// </summary>
    internal void OpenResourceCreateFromStudy()
    {
        if (_disposed || !HasAuthenticatedShell || SelectedTab != StudyTab || IsLibraryNavigationBlocked
            || IsQuizOpen || IsActivityOpen || IsStudyPairsOpen)
            return;
        if (HasLibraryEditor || IsImportOpen || IsYouTubeOpen)
        {
            SelectTab(LibraryTab);
            return;
        }
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Study resource add refused an absent or untrusted owner.");
            return;
        }
        if (EnsureResources(owner) is not { } resources)
            return;
        if (resources.IsFormOpen)
            resources.OnFormPopped();
        // Vocabulary, Skills or Minimal Pairs (and Recent lookups above Vocabulary) close.
        CloseVocabulary();
        CloseSkills();
        if (IsLibraryPairsOpen)
            CloseMinimalPairs();
        _resourceFormFromStudy = false;
        RunResources(async () =>
        {
            var open = resources.OpenListAsync();
            resources.OpenCreate();
            await open;
        });
        SelectTab(LibraryTab);
    }

    /// <summary>
    /// Source ReturnToDashboardAfterResourceForm (App/ApplicationController.cs:1076): the form
    /// Study opened has closed (Back, Delete), so the Study tab shows again.
    /// </summary>
    private void ReturnToStudyAfterResourceForm()
    {
        if (!_resourceFormFromStudy || _resources?.IsFormOpen == true)
            return;
        _resourceFormFromStudy = false;
        SelectTab(StudyTab);
    }

    /// <summary>
    /// Source CloseResourceOpenedFromStudy (App/ApplicationController.Sam.cs:485): a Study launch
    /// from Sam closes the smart resource Study opened; an editor stays open.
    /// </summary>
    private void CloseResourceOpenedFromStudy()
    {
        if (!IsResourceFormFromStudy || _resources is not { IsCreating: false, FormState.IsSmartResource: true })
            return;
        _resources?.OnFormPopped();
        if (_resources?.IsFormOpen != true)
            _resourceFormFromStudy = false;
    }

    private AppResourcesBrowser? EnsureResources(string owner)
    {
        if (_services is null)
            return null;
        if (_resources is null)
        {
            var provider = _services.Provider;
            _resources = new AppResourcesBrowser(
                provider.GetRequiredService<NativeResourcePresenter>(),
                provider.GetService<NativeResourceStudyHistory>(),
                provider.GetRequiredService<ILogger<AppResourcesBrowser>>(),
                Text);
            _resources.Changed += OnResourcesChanged;
            _resources.Created += OnResourceCreated;
        }
        _resourceOwner = owner;
        return _resources;
    }

    private string? _resourceOwner;

    private void OnResourcesChanged()
    {
        if (_resources?.LoadedCount is { } count && _resourceOwner is { } owner && LibraryOwner() == owner)
            _resourceCount = (owner, count);
        ReturnToStudyAfterResourceForm();
        Publish();
    }

    /// <summary>
    /// Approved deviation D8 (user decision): the released app keeps Study on the new-user
    /// page until relaunch after the first resource save; Next reloads Study so it shows the plan.
    /// </summary>
    private void OnResourceCreated() => ReloadStudyOfNewLearner();

    private bool _newLearnerWaits;
    private Task _leavingStart = Task.CompletedTask;

    /// <summary>A first word or resource: the start page gives way to the plan, and stays while there is none.</summary>
    private void ReloadStudyOfNewLearner()
    {
        if (_dashboard is not { } dashboard || _disposed || !Dashboard.IsNewUser || _dashboardOwner != LibraryOwner())
            return;
        // What runs now can load Study itself; it is looked at again when that has ended.
        if (_newLearnerWaits = IsBusy)
            return;
        _leavingStart = ReloadDashboardAfterFirstResourceAsync(dashboard);
        _leavingStart.Observe(ex =>
            _logger?.LogWarning(ex, "Study reload after the first resource or word failed."));
    }

    private async Task ReloadDashboardAfterFirstResourceAsync(NativeDashboardPresenter dashboard)
    {
        try
        {
            Dashboard = await dashboard.LeaveStartAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Study could not be loaded after the first resource or word.");
            Dashboard = dashboard.ReportFailure(NativeText.UnexpectedError);
        }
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
        _resourceFormFromStudy = false;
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
        if (!LeaveNewWord())
            return;
        RunResources(() => resources.OpenAsync(id));
    }

    internal void AddResource()
    {
        if (Resources is not { IsFormOpen: false } resources)
            return;
        if (!LeaveNewWord())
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
        RunResourcesAsync(resources, action).Observe(error =>
        {
            _logger?.LogError(error, "Resources action failed.");
            Publish();
        });
    }

    // A resource's save, import or delete adds and removes words, skills' and pairs' among them.
    private async Task RunResourcesAsync(AppResourcesBrowser resources, Func<Task> action)
    {
        await resources.RunSafelyAsync(action);
        RefreshLibraryCounts();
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
        _resourceFormFromStudy = false;
        if (_resources is not { } resources)
            return;
        _resources = null;
        resources.Changed -= OnResourcesChanged;
        resources.Created -= OnResourceCreated;
        resources.Close();
        resources.Dispose();
    }
}
