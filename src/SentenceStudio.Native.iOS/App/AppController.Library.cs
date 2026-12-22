using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

/// <summary>
/// The Library tab (source ApplicationController.Library and .LibraryCounts): its list of
/// pages with their counts, and the pages the Next shell has ported so far.
/// </summary>
internal sealed partial class AppController
{
    internal const string LibraryTab = "native.tab.library";

    private (string Owner, NativeLibraryCountSet Counts)? _libraryCounts;
    private long _libraryCountGeneration;
    private SkillsCoordinator? _skills;

    internal SkillsCoordinator? Skills => _skills is { IsOpen: true } skills ? skills : null;

    internal int? LibrarySkillCount => TrustedLibraryCounts?.Skills;
    internal int? LibraryVocabularyCount => TrustedLibraryCounts?.Words;
    internal int? LibraryPairCount => TrustedLibraryCounts?.Pairs;

    private NativeLibraryCountSet? TrustedLibraryCounts =>
        _libraryCounts is { } counted && LibraryOwner() == counted.Owner ? counted.Counts : null;

    /// <summary>The signed-in owner, when the device scope agrees; otherwise no Library data.</summary>
    private string? LibraryOwner()
    {
        if (_services is null || !HasAuthenticatedShell || Auth.UserId is not { Length: > 0 } owner)
            return null;
        var scope = _services.Provider.GetRequiredService<DeviceUserScopeProvider>();
        return scope.TryGetUserProfileId(out var current) && current == owner ? owner : null;
    }

    private void OnLibrarySelected()
    {
        RefreshLibraryCounts();
        RefreshResourceCount();
    }

    /// <summary>Reads the counts again; a failure keeps the last ones (a side read never fails an action).</summary>
    private void RefreshLibraryCounts()
    {
        if (_disposed || _services is null || LibraryOwner() is not { } owner)
            return;
        var generation = Interlocked.Increment(ref _libraryCountGeneration);
        var counter = new NativeLibraryCounts(
            _services.Provider.GetRequiredService<IServiceScopeFactory>());
        CountLibraryAsync(counter, owner, generation).Observe(error =>
            _logger?.LogWarning(error, "Library counts could not be read."));
    }

    private async Task CountLibraryAsync(NativeLibraryCounts counter, string owner, long generation)
    {
        var counts = await counter.CountAsync(owner, _lifetime.Token);
        if (_disposed || counts is null || generation != Volatile.Read(ref _libraryCountGeneration)
            || LibraryOwner() != owner)
            return;
        _libraryCounts = (owner, counts);
        Publish();
    }

    /// <summary>The Library's Skills row (source ApplicationController.OpenSkills).</summary>
    internal void OpenSkills(bool create = false, string? editId = null)
    {
        if (_disposed || IsBusy || _services is null || IsLibraryPageOpen)
            return;
        if (LibraryOwner() is not { } owner)
        {
            _logger?.LogWarning("Skills navigation refused an absent or untrusted owner.");
            return;
        }
        if (_skills is null)
        {
            var provider = _services.Provider;
            _skills = new SkillsCoordinator(
                provider.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileEditStore>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<ILogger<SkillsCoordinator>>());
            _skills.Changed += Publish;
        }
        var skills = _skills;
        RunSkills(async () =>
        {
            await skills.OpenAsync(owner);
            // The Library's Quick Add "Skill profile" tile opens the add form over the list.
            if (create && skills.IsOpen && !skills.IsFormOpen)
                skills.OpenCreate();
            else if (editId is not null && skills.IsOpen && !skills.IsFormOpen)
                await skills.OpenEditAsync(editId);
        });
    }

    /// <summary>
    /// The Guided card's skill: the Library tab shows the Skills list with that skill's editor
    /// above it, as its row opens it. An open Library editor or another page is shown as it is,
    /// never discarded (as OpenResourceFromStudy does).
    /// </summary>
    internal void OpenSkillFromStudy(string? id)
    {
        if (_disposed || !HasAuthenticatedShell || SelectedTab != StudyTab || IsLibraryNavigationBlocked
            || string.IsNullOrWhiteSpace(id) || IsQuizOpen || IsActivityOpen || IsStudyPairsOpen
            || Dashboard.Phase != NativePhase.Ready)
            return;
        if (HasLibraryEditor || IsLibraryPageOpen && Skills is null)
        {
            SelectTab(LibraryTab);
            return;
        }
        if (Skills is { IsFormOpen: false } open)
            RunSkills(() => open.OpenEditAsync(id));
        else
            OpenSkills(editId: id);
        if (Skills is null)
            return;
        SelectTab(LibraryTab);
    }

    internal void OpenSkillCreate()
    {
        if (Skills is not { IsFormOpen: false } skills)
            return;
        skills.OpenCreate();
        Publish();
    }

    internal void OpenSkillEdit(string id)
    {
        if (Skills is not { IsFormOpen: false } skills)
            return;
        RunSkills(() => skills.OpenEditAsync(id));
    }

    /// <summary>The stack popped the Skills list (Back): the open form closes with it.</summary>
    internal void CloseSkills()
    {
        if (_skills is not { IsOpen: true } skills)
            return;
        skills.Close();
        RefreshLibraryCounts();
        Publish();
    }

    /// <summary>The stack popped the Skills form only (Back leaves without saving).</summary>
    internal void CloseSkillForm()
    {
        _skills?.CancelForm();
        Publish();
    }

    /// <summary>
    /// A Skills action. The coordinator refuses overlapping work itself and says so, so this does
    /// not wait on the controller's busy flag, which would drop the action silently.
    /// </summary>
    internal void RunSkills(Func<Task> action)
    {
        if (_disposed)
            return;
        RunSkillsAsync(action).Observe(error =>
        {
            _logger?.LogError(error, "Skills action failed.");
            Publish();
        });
    }

    private async Task RunSkillsAsync(Func<Task> action)
    {
        await action();
        RefreshLibraryCounts();
        Publish();
    }

    private void CloseLibrary()
    {
        Interlocked.Increment(ref _libraryCountGeneration);
        _libraryCounts = null;
        CloseVocabularyBrowser();
        ReleaseMinimalPairs();
        ReleaseResources();
        ReleaseImport();
        ReleaseYouTube();
        if (_skills is not { } skills)
            return;
        _skills = null;
        skills.Changed -= Publish;
        skills.Close();
        skills.Dispose();
    }
}
