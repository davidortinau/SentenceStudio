using System.Globalization;
using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Native.Features.WordMountain;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Your mountain on Android: the shared <see cref="MountainBrowser"/>, read again when the Library opens, after a
/// sync and after what its pages change, and the quizzes, the word and the list it opens
/// (<see cref="AndroidMountainWay"/>).
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private readonly AndroidMountainWay _mountainWay = new();
    private readonly AndroidMountainPicture _mountainPicture = new();
    private readonly AndroidMountainPicture _mountainSmallPicture = new();
    private MountainBrowser? _mountain;
    private (Mountain Of, Mountain BySource)? _mountainSmall;
    private object? _mountainDrawn;

    /// <summary>Moves with each pick: only the picture's highlight and the card read it, not the whole screen.</summary>
    private readonly MutableState<int> _mountainPicks = new(0);

    private MountainText MountainWordsText => new(Localize);

    /// <summary>The words by source, whatever the view, for the small picture.</summary>
    private Mountain? MountainBySource
    {
        get
        {
            if (_mountain is not { Mountain: { } shown } browser)
                return null;
            if (browser.View == MountainView.BySource)
                return shown;
            if (_mountainSmall is not { } small || !ReferenceEquals(small.Of, shown))
                _mountainSmall = small = (shown, Mountain.BySource(shown.Words));
            return small.BySource;
        }
    }

    private void RefreshMountain()
    {
        if (_scope is null || _preview || MoreOwner() is not { } owner)
            return;
        if (_mountain is null)
        {
            var provider = _scope.ServiceProvider;
            _mountain = new MountainBrowser(provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<INativeResourceStore>(), provider.GetRequiredService<DeviceUserScopeProvider>(),
                provider.GetRequiredService<NativePendingWrites>(), provider.GetRequiredService<ILogger<MountainBrowser>>());
            _mountain.Changed += OnMountainChanged;
        }
        var mountain = _mountain;
        RunMoreOnUi(() => mountain.RefreshAsync(owner));
    }

    // A pick draws only the highlight and the card. Anything else draws the page again.
    private void OnMountainChanged() => Post(() =>
    {
        if (_mountain is not { } browser)
            return;
        _mountainPicks.Value++;
        var drawn = (browser.Mountain, browser.View, browser.Light, browser.IsLoading, browser.HasFailed, browser.IsSorting, browser.Unsorted,
            browser.IsSaving, browser.NoticeKey, browser.Put, (browser.IsOverTime, browser.Player, browser.IsOverTimeLater, browser.OverTimeFailed));
        if (drawn.Equals(_mountainDrawn))
            return;
        _mountainDrawn = drawn;
        ApplyPublishedState();
    });

    /// <summary>Another language is studied: nothing of the last one's mountain shows while this one's is read.</summary>
    private void FollowMountainLanguage(string? before, string? now)
    {
        if (before is not { Length: > 0 } || now is not { Length: > 0 } || before == now)
            return;
        _mountain?.Reset();
        RefreshLibrary();
    }

    private void RetryMountain() => Publish(RefreshMountain);

    private void ResetMountain()
    {
        ResetStudyMountain();
        _mountainWay.Reset();
        (_mountainSmall, _mountainDrawn) = (null, null);
        _mountain?.Dispose();
        _mountain = null;
    }

    /// <summary>Another place, the tab tapped again or Back: the sorting page does not wait under it.</summary>
    private void LeaveMountain()
    {
        _mountainWay.Leave();
        if (_mountain is { IsSorting: true } browser)
            browser.CloseSorting();
    }

    /// <summary>The list's row beside the mountain: what is over it goes away.</summary>
    private void ShowMountainBeside()
    {
        if (!Busy.Value && LeaveNewWord())
            Publish(() => _mountain?.CloseSorting());
    }

    private void OpenMountainPage() => Publish(() =>
    {
        if (!IsLibraryListShown || Busy.Value)
            return;
        _libraryErrorKey = null;
        _mountainWay.Use();
    });

    /// <summary>Study's small mountain was tapped: the Library's, by source, with these words lit.</summary>
    private void OpenTodayOnMountain() => Publish(() =>
    {
        if (_studyMountain is not { HasWords: true } today || Busy.Value || _preview)
            return;
        var (words, practiced) = (today.WordIds.ToList(), today.PracticedIds.ToList());
        // A new word that is being filled in is over the mountain, and there asks first.
        if (!SelectTabNow(ShellTab.Library) || !LeaveNewWord())
            return;
        // Past what was left open in the Library; a form that is being filled in asks first.
        for (var left = 0; left < 2 && !IsLibraryListShown; left++)
            PopTabToRoot();
        if (!IsLibraryListShown || _mountain is not { } browser)
            return;
        _mountainWay.Use();
        if (browser.IsSorting)
            browser.CloseSorting();
        browser.LightWords(words, practiced);
    });

    private void UseMountain(Action<MountainBrowser> use)
    {
        if (_mountain is not { } browser)
            return;
        _mountainWay.Use();
        use(browser);
    }

    private MountainCard MountainCardOf(MountainWord word) =>
        MountainWordsText.Card(word, DateOnly.FromDateTime(DateTime.Now), at => DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime());

    // ---- Where it leads -----------------------------------------------------------------------

    /// <summary>"Practice it" and "Bring 10 old ones back up": the ordinary quiz on these words, outside the plan.</summary>
    private void PracticeFromMountain(IReadOnlyList<string> wordIds) => Execute(async cancellationToken =>
    {
        if (_scope is null || _tab != ShellTab.Library || wordIds.Count == 0 || MoreOwner() is not { } owner || _mountain is not { } browser)
            return;
        Publish(() => browser.Notice(null));
        var launch = await _scope.ServiceProvider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(owner, [], null, focusVocabularyIds: [.. wordIds], cancellationToken: cancellationToken);
        if (launch is null)
        {
            Publish(() => browser.Notice("Mountain_PracticeFailed"));
            return;
        }
        Publish(_mountainWay.OpenQuiz);
        await StartQuizAsync(launch, cancellationToken);
    });

    private bool _libraryRunOpen;

    /// <summary>Runs with each publish: what the mountain opened is over, or a quiz or activity closed onto the Library.</summary>
    private void FollowLibrary()
    {
        var running = IsRunOpen;
        _mountainWay.QuizIsOver(running);
        // Words were practiced, or pairs made: the counts and the mountain follow.
        if (_libraryRunOpen && !running && _tab == ShellTab.Library)
            RefreshLibrary();
        _libraryRunOpen = running;
        if (_tab != ShellTab.Library || MorePage != MoreScreen.Vocabulary || _vocabulary is not { } vocabulary
            || !_mountainWay.WordIsOver(vocabulary.IsFormOpen || vocabulary.IsNavigationBlocked || vocabulary.DuplicatePanel is not null))
            return;
        // The list that would say what was saved is not shown.
        var list = vocabulary.ListState;
        if (list.Feedback is { Length: > 0 } saved)
            _libraryToast = new NativeMessage(list.FeedbackWarning ? NativeMessageKind.Info : NativeMessageKind.Success, null, saved);
        CloseMoreScreen();
    }

    private void OpenWordFromMountain(string wordId) => OpenFromMountain(async vocabulary =>
    {
        await vocabulary.OpenWordAsync(wordId);
        if (MountainBrowser.WhyNotOpened(vocabulary, wordId) is { } reason)
            BackToMountain(vocabulary, reason);
    }, word: true);

    /// <summary>The word is not there: back to the mountain, which says why. Nothing when it was closed meanwhile.</summary>
    private void BackToMountain(VocabularyBrowser vocabulary, string reason) => Publish(() =>
    {
        if (!ReferenceEquals(_vocabulary, vocabulary))
            return;
        _mountainWay.ForgetWord();
        CloseMoreScreen();
        _mountain?.Notice(reason);
    });

    /// <summary>"See the list": Vocabulary with the words that are lit, beside the language it opens with.</summary>
    private void OpenMountainList()
    {
        if (_mountain is not { } browser)
            return;
        var (type, value) = browser.Choice == MountainChoice.NotKnown ? ("status", SearchQueryParser.StatusNotKnown)
            : ("source", browser.Source ?? WordSources.Unsorted);
        // The list has no filter for given words, so after today's it is every word.
        var filters = browser.Choice != MountainChoice.Words;
        OpenFromMountain(vocabulary =>
        {
            if (filters)
                vocabulary.ChangeFilter(type, value, live: true);
            return Task.CompletedTask;
        }, word: false);
    }

    private void OpenFromMountain(Func<VocabularyBrowser, Task> opened, bool word) => Publish(() =>
    {
        if (_scope is null || Busy.Value || Destination != NativeDestination.Dashboard || _tab != ShellTab.Library
            || MorePage is not (MoreScreen.None or MoreScreen.Mountain) || MoreOwner() is not { } owner || !LeaveNewWord())
            return;
        _mountain?.CloseSorting();
        if (word)
            _mountainWay.OpenWord();
        else
            _mountainWay.Use();
        _moreMenu = null;
        MorePage = MoreScreen.Vocabulary;
        var vocabulary = CreateVocabularyBrowser();
        _vocabulary = vocabulary;
        RunMoreOnUi(async () =>
        {
            try
            {
                if (!ReferenceEquals(_vocabulary, vocabulary))
                    return;
                if (await vocabulary.OpenAsync(owner))
                {
                    if (ReferenceEquals(_vocabulary, vocabulary))
                        await opened(vocabulary);
                    return;
                }
            }
            catch (Exception ex) when (word && !_lifetime.IsCancellationRequested)
            {
                ShellLog.LogError(ex, "A word could not be opened from the mountain.");
            }
            // Its page would say that it loads for ever.
            if (word)
                BackToMountain(vocabulary, "NativeVocabulary_LoadFailed");
        });
    });

    // ---- Not sorted ---------------------------------------------------------------------------

    private bool IsSortingShown => _mountain is { IsSorting: true } && _tab == ShellTab.Library && Destination == NativeDestination.Dashboard
        && (MorePage == MoreScreen.Mountain || IsLibrarySplit && MorePage == MoreScreen.None);

    private void OpenSorting() => UseMountain(browser =>
    {
        if (MoreOwner() is { } owner)
            RunMoreOnUi(() => browser.OpenSortingAsync(owner));
    });

    private void SortResource(UnsortedResource resource, string source) => Sort(browser => browser.SetSourceAsync(MoreOwner()!, resource.Id, source),
        _ => $"{resource.Title}: {Localize(WordSources.TextKey(source))}");

    private void PutWordsIn(NativeResourceItem target) => Sort(browser => browser.PutInAsync(MoreOwner()!, target.Id),
        browser => browser.Put is { } put ? MountainWordsText.PutDone(put.Words, put.Resource, browser.PutSkipped) : null);

    private void Sort(Func<MountainBrowser, Task<bool>> save, Func<MountainBrowser, string?> saved) => RunMoreOnUi(async () =>
    {
        if (_mountain is not { } browser || MoreOwner() is null)
            return;
        // Not the notice: reading again after a save can fail too, and the save stands.
        if (!await save(browser) || !ReferenceEquals(_mountain, browser))
            return;
        Publish(() =>
        {
            if (saved(browser) is { } message)
                _libraryToast = new NativeMessage(NativeMessageKind.Success, null, message);
            _studyReloadPending = true;
            _resources?.OnWordsAddedElsewhere();
            RefreshLibraryCounts();
        });
    });

    private bool HandleSortingBack()
    {
        if (!IsSortingShown)
            return false;
        if (_moreMenu is not null)
            CloseMoreMenu();
        else if (_mountain is { IsSaving: false } browser)
            browser.CloseSorting();
        return true;
    }
}
