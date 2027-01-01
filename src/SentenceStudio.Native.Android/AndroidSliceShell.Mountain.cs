using System.Globalization;
using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native;
using SentenceStudio.Native.Features.Vocabulary;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Your mountain: read again when the Library opens, after a sync and after what its pages change, and
/// the quizzes, the word, the list and the sorting it opens, each of which comes back to it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private readonly AndroidMountain _mountain = new();
    private readonly AndroidMountainPicture _mountainPicture = new();
    private readonly AndroidMountainPicture _mountainSmallPicture = new();

    /// <summary>Moves with each pick: only the picture's highlight and the card read it, not the whole screen.</summary>
    private readonly MutableState<int> _mountainPicks = new(0);
    private AndroidMountainSort? _sorting;
    private string? _mountainErrorKey;
    private enum QuizFromMountain { None, Opening, Open }
    private QuizFromMountain _quizFromMountain;

    /// <summary>A word opened from the mountain: closing it goes back there, past the list it opened in.</summary>
    private bool _wordFromMountain;
    private bool _pageFromMountain;

    private MountainText MountainWordsText => new(Localize);

    /// <summary>The mountain of the language studied now; null before it is read.</summary>
    private Mountain? ShownMountain => IsMountainCurrent ? _mountain.Shown : null;

    private bool IsMountainCurrent => _mountain.Of.Owner == Auth.UserId
        && (Dashboard.TargetLanguage is not { Length: > 0 } studied || _mountain.Of.Language is not { Length: > 0 } read
            || string.Equals(studied, read, StringComparison.OrdinalIgnoreCase));

    private void RefreshMountain()
    {
        if (_scope is null || _preview || MoreOwner() is not { } owner)
            return;
        var provider = _scope.ServiceProvider;
        var words = provider.GetRequiredService<IMountainWordStore>();
        var resources = provider.GetRequiredService<INativeResourceStore>();
        var request = _mountain.StartRead();
        ReadAsync().Observe(error => ShellLog.LogError("The mountain's words could not be read ({Error}).", error.GetType().Name));

        async Task ReadAsync()
        {
            IReadOnlyList<MountainWord>? read = null;
            string? language = null;
            try
            {
                (language, read) = await Task.Run(async () =>
                    (await resources.GetOwnerTargetLanguageAsync(owner, _lifetime.Token), await words.GetMountainWordsAsync(owner, _lifetime.Token)));
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                return;
            }
            finally
            {
                Post(() =>
                {
                    if (Auth.UserId != owner || !_mountain.Took(request, (owner, read is null ? _mountain.Of.Language : language), read))
                        return;
                    ApplyPublishedState();
                    if (read is not null && _sorting is { IsSaving: false } sorting)
                        RunMoreOnUi(() => sorting.LoadAsync(read, _lifetime.Token));
                });
            }
        }
    }

    private void RetryMountain() => Publish(RefreshMountain);

    private void ResetMountain()
    {
        _mountain.Forget();
        // Also one that is still saving: it checks the learner before each word.
        DropSorting();
        _mountainErrorKey = null;
        (_quizFromMountain, _wordFromMountain, _pageFromMountain) = (QuizFromMountain.None, false, false);
    }

    /// <summary>The list's row beside the mountain: what is over it goes away.</summary>
    private void ShowMountainBeside()
    {
        if (!Busy.Value && LeaveNewWord())
            Publish(CloseSorting);
    }

    private void OpenMountainPage() => Publish(() =>
    {
        if (!IsLibraryListShown || Busy.Value)
            return;
        _libraryErrorKey = null;
        MorePage = MoreScreen.Mountain;
    });

    // A change of what is lit or of the view draws the page again; a pick only its highlight and card.
    private void ChangeMountain(Action<AndroidMountain> change) => Publish(() =>
    {
        _mountainErrorKey = null;
        change(_mountain);
        _mountainPicks.Value++;
    });

    private void PickOnMountain(Func<bool> pick)
    {
        if (pick())
            _mountainPicks.Value++;
    }

    private void StepOnMountain(int by) => PickOnMountain(() => _mountain.Step(by));

    private MountainCard MountainCardOf(MountainWord word) =>
        MountainWordsText.Card(word, DateOnly.FromDateTime(DateTime.Now), at => DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime());

    /// <summary>"Practice it" and "Bring 10 old ones back up": the ordinary quiz on these words, outside the plan.</summary>
    private void PracticeFromMountain(IReadOnlyList<string> wordIds) => Execute(async cancellationToken =>
    {
        if (_scope is null || _tab != ShellTab.Library || wordIds.Count == 0 || MoreOwner() is not { } owner)
            return;
        Publish(() => _mountainErrorKey = null);
        var launch = await _scope.ServiceProvider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(owner, [], null, focusVocabularyIds: [.. wordIds], cancellationToken: cancellationToken);
        if (launch is null)
        {
            Publish(() => _mountainErrorKey = "Mountain_QuizFailed");
            return;
        }
        Publish(() => _quizFromMountain = QuizFromMountain.Opening);
        await StartQuizAsync(launch, cancellationToken);
    });

    /// <summary>Runs with each publish: a quiz that the mountain started is over, or the word it opened is closed.</summary>
    private void ReturnToMountain()
    {
        if (_quizFromMountain == QuizFromMountain.Opening && IsRunOpen)
        {
            _quizFromMountain = QuizFromMountain.Open;
            // The quiz fills the screen; the page is there again when it ends.
            if (MorePage == MoreScreen.Mountain)
                (MorePage, _pageFromMountain) = (MoreScreen.None, true);
        }
        else if (_quizFromMountain == QuizFromMountain.Open
            && Destination is NativeDestination.Dashboard or NativeDestination.TodaysPlan)
        {
            _quizFromMountain = QuizFromMountain.None;
            if (_pageFromMountain && MorePage == MoreScreen.None && _tab == ShellTab.Library)
                MorePage = MoreScreen.Mountain;
            _pageFromMountain = false;
            RefreshLibrary();
        }
        if (_wordFromMountain && MorePage == MoreScreen.Vocabulary && _vocabulary is { IsFormOpen: false, IsNavigationBlocked: false, DuplicatePanel: null })
            CloseMoreScreen();
    }

    private void OpenWordFromMountain(string wordId) => OpenFromMountain(async vocabulary =>
    {
        if (await vocabulary.OpenWordAsync(wordId))
            Publish(() => _wordFromMountain = true);
    }, wordLoading: true);

    /// <summary>"See the list": Vocabulary with the source's filter, beside the language it opens with.</summary>
    private void OpenMountainList(string source) => OpenFromMountain(vocabulary =>
    {
        vocabulary.ChangeFilter("source", source, live: true);
        return Task.CompletedTask;
    }, wordLoading: false);

    private bool _mountainWordLoading;

    private void OpenFromMountain(Func<VocabularyBrowser, Task> opened, bool wordLoading) => Publish(() =>
    {
        if (_scope is null || Busy.Value || Destination != NativeDestination.Dashboard || _tab != ShellTab.Library
            || MorePage is not (MoreScreen.None or MoreScreen.Mountain) || MoreOwner() is not { } owner || !LeaveNewWord())
            return;
        _pageFromMountain = MorePage == MoreScreen.Mountain;
        _mountainWordLoading = wordLoading;
        _moreMenu = null;
        MorePage = MoreScreen.Vocabulary;
        var vocabulary = CreateVocabularyBrowser();
        _vocabulary = vocabulary;
        RunMoreOnUi(async () =>
        {
            try
            {
                if (await vocabulary.OpenAsync(owner) && ReferenceEquals(_vocabulary, vocabulary))
                    await opened(vocabulary);
            }
            finally
            {
                Publish(() => _mountainWordLoading = false);
            }
        });
    });

    // ---- Not sorted ---------------------------------------------------------------------------

    private void OpenSorting() => Publish(() =>
    {
        if (_scope is null || Busy.Value || _sorting is not null || MoreOwner() is not { } owner || _mountain.Words is not { } words)
            return;
        var provider = _scope.ServiceProvider;
        var sorting = new AndroidMountainSort(provider.GetRequiredService<INativeResourceStore>(),
            provider.GetRequiredService<DeviceUserScopeProvider>(), provider.GetRequiredService<NativePendingWrites>().MarkPending, owner,
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<AndroidMountainSort>());
        sorting.Changed += OnMoreChanged;
        sorting.Saved += OnSorted;
        _sorting = sorting;
        RunMoreOnUi(() => sorting.LoadAsync(words, _lifetime.Token));
    });

    private void OnSorted() => Publish(() =>
    {
        // Words have another colour, and a resource can have joined a filter's list.
        _studyReloadPending = true;
        _resources?.OnWordsAddedElsewhere();
        RefreshLibrary();
    });

    private void SortResource(AndroidMountainSort sorting, NativeResourceItem resource, string source) => RunMoreOnUi(async () =>
    {
        if (await sorting.SetSourceAsync(resource.Id, source, _lifetime.Token))
            Publish(() => _libraryToast = new NativeMessage(NativeMessageKind.Success, null,
                $"{resource.Title}: {Localize(WordSources.TextKey(source))}"));
    });

    private void PutWordsIn(AndroidMountainSort sorting, NativeResourceItem target) => RunMoreOnUi(async () =>
    {
        var put = await sorting.PutInAsync(target.Id, _lifetime.Token);
        if (put > 0)
            Publish(() => _libraryToast = new NativeMessage(NativeMessageKind.Success, null, string.Format(
                CultureInfo.CurrentCulture, Localize(put == 1 ? "Mountain_PutInDoneOne" : "Mountain_PutInDone"), put, target.Title)));
    });

    private void CloseSorting()
    {
        if (_sorting is { IsSaving: false })
            DropSorting();
    }

    private void DropSorting()
    {
        if (_sorting is not { } sorting)
            return;
        sorting.Changed -= OnMoreChanged;
        sorting.Saved -= OnSorted;
        _sorting = null;
    }

    private bool IsSortingShown => _sorting is not null && _tab == ShellTab.Library && Destination == NativeDestination.Dashboard
        && MorePage is MoreScreen.None or MoreScreen.Mountain;

    private bool HandleSortingBack()
    {
        if (!IsSortingShown)
            return false;
        if (_moreMenu is not null)
            CloseMoreMenu();
        else
            Publish(CloseSorting);
        return true;
    }
}
