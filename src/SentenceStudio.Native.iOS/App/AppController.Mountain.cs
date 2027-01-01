using CoreFoundation;
using Microsoft.SwiftUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.App;

/// <summary>The mountain's state with its store work off the main thread and its changes on it.</summary>
internal sealed class AppMountainBrowser(IServiceScopeFactory scopes, INativeResourceStore store, DeviceUserScopeProvider userScope,
    NativePendingWrites pendingWrites, ILogger<MountainBrowser> logger) : MountainBrowser(scopes, store, userScope, pendingWrites, logger)
{
    protected override Task<T> OffUiAsync<T>(Func<Task<T>> work) => MainThread.ReturnToAsync(work);
}

/// <summary>
/// The Library's "Your mountain". On a wide window it is what the Library shows when nothing else is open; on a
/// phone it is a page. <see cref="IsMountainOpen"/> is that page, and on a wide window that the learner used
/// it, so a Duo folded with the mountain in use shows it and not the list.
/// </summary>
internal sealed partial class AppController
{
    private AppMountainBrowser? _mountain;
    private bool _mountainOpen;
    private bool _wordFromMountain;
    private bool _quizFromMountain;
    private DateTimeOffset? _mountainSyncedAt;

    /// <summary>The app left the screen: what moves stands still.</summary>
    internal event Action? LeftForeground;

    /// <summary>Raised for what only the mountain's page draws (a pick during a drag), so that nothing else is drawn again.</summary>
    internal event Action? MountainChanged;

    internal AppMountainBrowser? Mountain => LibraryOwner() is null ? null : _mountain;

    internal bool IsMountainOpen => _mountainOpen && Mountain is not null;

    /// <summary>A word opened from the mountain: its page alone, without the Vocabulary list under it.</summary>
    internal bool IsWordFromMountain => _wordFromMountain && Vocabulary is not null;

    internal void OpenMountain()
    {
        if (_disposed || LibraryOwner() is null)
            return;
        _mountainOpen = true;
        LoadMountain();
        Publish();
    }

    internal void CloseMountain()
    {
        if (!_mountainOpen)
            return;
        _mountainOpen = false;
        KeepLibraryListSeen();
        _mountain?.ClosePicked();
        Publish();
    }

    /// <summary>The mountain beside the list is being used: folding the device now keeps it on screen.</summary>
    internal void UseMountain(Action<AppMountainBrowser> use)
    {
        if (Mountain is not { } mountain)
            return;
        _mountainOpen = true;
        use(mountain);
    }

    /// <summary>Reads the words when the Library comes on screen; an earlier picture stays meanwhile.</summary>
    private void LoadMountain()
    {
        if (_disposed || _services is null || LibraryOwner() is not { } owner)
            return;
        if (_mountain is null)
        {
            var provider = _services.Provider;
            _mountain = new(provider.GetRequiredService<IServiceScopeFactory>(), provider.GetRequiredService<INativeResourceStore>(),
                provider.GetRequiredService<DeviceUserScopeProvider>(), provider.GetRequiredService<NativePendingWrites>(),
                provider.GetRequiredService<ILogger<MountainBrowser>>());
            _mountain.Changed += () => MountainChanged?.Invoke();
        }
        var mountain = _mountain;
        mountain.RefreshAsync(owner).Observe(error => _logger?.LogWarning(error, "The mountain could not be read."));
    }

    /// <summary>A session, a sync or a change in the Library: a mountain that was shown follows.</summary>
    private void RefreshMountain()
    {
        if (_mountain is not null)
            LoadMountain();
    }

    internal void RetryMountain() => LoadMountain();

    internal void ReportMountainFailure(Exception error) => _logger?.LogError(error, "An action on the mountain failed.");

    /// <summary>Light or dark as it is drawn now, which the system can decide: the mountain's rings differ.</summary>
    internal Microsoft.SwiftUI.Elements.ColorScheme Scheme { get; private set; }

    internal void ChangeScheme(Microsoft.SwiftUI.Elements.ColorScheme scheme) => Scheme = scheme;

    // A confirmed sync can have brought words from another device.
    private void OnSyncChanged(string owner, NativeSyncStatus status) => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        if (_disposed || status.LastConfirmedAt is not { } at || at == _mountainSyncedAt || LibraryOwner() != owner)
            return;
        _mountainSyncedAt = at;
        RefreshLibraryCounts();
        RefreshIntroductions();
        FollowStudyMountain(again: true);
    });

    /// <summary>The third view. The one before stays on screen until the words' past is read.</summary>
    internal void ShowMountainOverTime()
    {
        if (LibraryOwner() is { } owner)
            UseMountain(mountain => mountain.ShowOverTimeAsync(owner).Observe(ReportMountainFailure));
    }

    /// <summary>The mountain over time is what the learner looks at: nothing is over it or in its place.</summary>
    internal bool IsOverTimeSeen(MountainPlayer player) => !_disposed && _scenePhase != SwiftUIScenePhase.Background && SelectedTab == LibraryTab
        && Mountain is { IsOverTime: true, IsSorting: false } mountain && ReferenceEquals(mountain.Player, player)
        && !IsSamPresented && !IsNoticesAlonePresented && !IsLibraryPageOpen && (IsRegularWidth || IsMountainOpen);

    private void ReleaseMountain()
    {
        (_mountainOpen, _wordFromMountain, _quizFromMountain) = (false, false, false);
        _mountain?.Dispose();
        _mountain = null;
    }

    // ------------------------------------------------------------------ where it leads

    /// <summary>"Open word": the word's page, from which Back returns to the mountain.</summary>
    internal void OpenMountainWord(string wordId)
    {
        if (_disposed || IsBusy || IsLibraryPageOpen || LibraryOwner() is not { } owner)
            return;
        _mountainOpen = true;
        _wordFromMountain = true;
        var vocabulary = _vocabulary ??= CreateVocabularyBrowser();
        RunVocabulary(async () =>
        {
            string? reason;
            try
            {
                if (await vocabulary.OpenAsync(owner))
                    await vocabulary.OpenWordAsync(wordId);
                reason = MountainBrowser.WhyNotOpened(vocabulary, wordId);
            }
            catch (Exception ex) when (!_lifetime.IsCancellationRequested)
            {
                _logger?.LogError(ex, "A word of the mountain could not open.");
                reason = "NativeVocabulary_LoadFailed";
            }
            if (reason is null || !_wordFromMountain)
                return;
            CloseVocabulary();
            _mountain?.Notice(reason);
        });
    }

    /// <summary>"See the list": Vocabulary with the words that are lit; for given words every one, as the list has no filter for them.</summary>
    internal void SeeMountainList()
    {
        if (_disposed || IsBusy || IsLibraryPageOpen || Mountain is not { } mountain || LibraryOwner() is not { } owner)
            return;
        var filters = mountain.Choice != MountainChoice.Words;
        var (type, value) = mountain.Choice == MountainChoice.NotKnown ? ("status", SearchQueryParser.StatusNotKnown)
            : ("source", mountain.Source ?? WordSources.Unsorted);
        mountain.CloseSorting();
        _mountainOpen = true;
        var vocabulary = _vocabulary ??= CreateVocabularyBrowser();
        RunVocabulary(async () =>
        {
            var open = vocabulary.OpenAsync(owner);
            // With the language the list opens in; set before its words are read, so it never shows others first.
            if (await open && filters)
                vocabulary.ChangeWideFilter(type, value);
        });
    }

    /// <summary>The quiz on named words outside the plan. It runs on the Study tab as every quiz does, and returns here.</summary>
    internal void PracticeFromMountain(IReadOnlyList<string> wordIds)
    {
        if (_disposed || _services is null || IsBusy || wordIds.Count == 0 || Mountain is not { } mountain || LibraryOwner() is not { } owner)
            return;
        if (IsQuizOpen || IsActivityOpen || IsStudyPairsOpen)
        {
            mountain.Notice("Mountain_PracticeBusy");
            return;
        }
        mountain.Notice(null);
        _mountainOpen = true;
        Run(async () =>
        {
            NativeQuizLaunch? launch = null;
            try
            {
                launch = await _services.Provider.GetRequiredService<NativeQuizLaunchService>()
                    .CreateChooseOwnAsync(owner, [], null, focusVocabularyIds: wordIds, cancellationToken: _lifetime.Token);
            }
            catch (Exception ex) when (!_lifetime.IsCancellationRequested)
            {
                // Said here: a failure left to Run is Study's, which is not on screen.
                _logger?.LogError(ex, "A quiz could not start from the mountain.");
            }
            if (launch is null)
            {
                mountain.Notice("Mountain_PracticeFailed");
                return;
            }
            _quizFromMountain = true;
            SelectedTab = StudyTab;
            await StartQuizAsync(launch);
        });
    }

    /// <summary>The quiz has closed: one the mountain started goes back to it, with what was learned on it.</summary>
    private void ReturnFromQuizToMountain()
    {
        if (!_quizFromMountain)
            return;
        _quizFromMountain = false;
        SelectedTab = LibraryTab;
        OnLibrarySelected();
    }
}
