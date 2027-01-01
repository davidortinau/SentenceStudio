using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI;
using SentenceStudio.Abstractions;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

internal sealed class AppStudyMountain(IServiceScopeFactory scopes, DeviceUserScopeProvider userScope, IPreferencesService preferences,
    ILogger<StudyMountain> logger) : StudyMountain(scopes, userScope, preferences, logger)
{
    protected override Task<T> OffUiAsync<T>(Func<Task<T>> work) => MainThread.ReturnToAsync(work);
}

/// <summary>Today's mountain on Study: its words follow the page's state, and a tap shows them in the Library's.</summary>
internal sealed partial class AppController
{
    private AppStudyMountain? _studyMountain;
    private NativeDashboardState? _studyMountainOf;

    /// <summary>Raised for what only the small mountain draws.</summary>
    internal event Action? StudyMountainChanged;

    internal StudyMountain? StudyMountain => LibraryOwner() is null ? null : _studyMountain;

    /// <summary>Study itself is what the learner looks at, so a word may fill in.</summary>
    internal bool IsStudySeen => !_disposed && _scenePhase == SwiftUIScenePhase.Active && SelectedTab == StudyTab && IsOnStudyPage
        && ActivityLog is null && !IsSamPresented && !IsNoticesAlonePresented && ChooseOwnSelector is null && ResourcePicker is null;

    // With each publish: another focus, plan, language or session gives the page another state.
    private void FollowStudyMountain(bool again = false)
    {
        if (_services is null || _dashboard is null || !again && ReferenceEquals(_studyMountainOf, Dashboard))
            return;
        _studyMountainOf = Dashboard;
        if (_studyMountain is null)
        {
            var provider = _services.Provider;
            _studyMountain = new(provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<IPreferencesService>(), provider.GetRequiredService<ILogger<StudyMountain>>());
            _studyMountain.Changed += () => StudyMountainChanged?.Invoke();
        }
        _studyMountain.FollowAsync(LibraryOwner(), Dashboard).Observe(error => _logger?.LogWarning(error, "Today's mountain could not be read."));
    }

    private void ReleaseStudyMountain()
    {
        _studyMountain?.Dispose();
        (_studyMountain, _studyMountainOf) = (null, null);
    }

    /// <summary>
    /// The small mountain was tapped: the Library's, by source, with these words lit. The lists left open in the
    /// Library close. A page with something in it that is not saved, or that works, stays over the mountain.
    /// </summary>
    internal void OpenTodayOnMountain()
    {
        if (_disposed || IsBusy || StudyMountain is not { HasWords: true } today)
            return;
        var (words, practiced) = (today.WordIds.ToList(), today.PracticedIds.ToList());
        if (NewWord is null && ResourceForm is null && !IsImportOpen && !IsYouTubeOpen && !(IsLibraryPairsOpen && HasPairsChild)
            && Vocabulary is not { IsFormOpen: true } && Skills is not { IsFormOpen: true })
        {
            CloseVocabulary();
            CloseResources();
            CloseSkills();
            if (IsLibraryPairsOpen)
                CloseMinimalPairs();
        }
        SelectTab(LibraryTab);
        UseMountain(mountain =>
        {
            if (mountain.IsSorting)
                mountain.CloseSorting();
            mountain.LightWords(words, practiced);
        });
        Publish();
    }
}
