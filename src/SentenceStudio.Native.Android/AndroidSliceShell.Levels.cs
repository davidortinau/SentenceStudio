using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Native;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Library's Quick add of words by level (<see cref="LevelAdding"/>, docs/moeum.md "Korean words by level"): a page over the list on a
/// phone, and in the place of the mountain beside it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private LevelAdding? _levels;
    private bool _isOpeningLevels, _isAddingLevels, _haveLevelsFailed;

    private bool IsLevelsShown => _tab == ShellTab.Library && !IsRunOpen && _levels is not null;

    /// <summary>The language studied has words by level, explained in the learner's own.</summary>
    private bool OffersLevels => !_preview && _profileSummary is { } profile && LevelWords.For(Dashboard.TargetLanguage, profile.NativeLanguage) is not null;

    private void OpenLevels() => Publish(() =>
    {
        if (_scope is null || _isOpeningLevels || Busy.Value || !IsLibraryListShown || !OffersLevels || _profileSummary is not { } profile || !LeaveNewWord())
            return;
        if (MoreOwner() is not { } owner)
        {
            ShellLog.LogWarning("Words by level refused an absent or untrusted owner.");
            return;
        }
        (_isOpeningLevels, _libraryErrorKey, _moreMenu) = (true, null, null);
        var (store, language, explainedIn) = (_scope.ServiceProvider.GetRequiredService<IStartStore>(), Dashboard.TargetLanguage, profile.NativeLanguage);
        OpenAsync().Observe(error =>
        {
            ShellLog.LogError(error, "The words by level could not be read.");
            Publish(() => (_isOpeningLevels, _libraryErrorKey) = (false, "NativeVocabulary_LoadFailed"));
        });

        async Task OpenAsync()
        {
            var page = await Task.Run(() => LevelAdding.OpenAsync(store, owner, language, explainedIn, _lifetime.Token));
            Publish(() =>
            {
                _isOpeningLevels = false;
                if (Auth.UserId == owner && IsLibraryListShown && NewWord is null)
                    (_levels, _haveLevelsFailed) = (page, false);
            });
        }
    });

    private void PickLevel(int level) => Publish(() =>
    {
        if (!_isAddingLevels)
            _levels?.Pick(level);
    });

    private void AddLevels() => Publish(() =>
    {
        if (_isAddingLevels || _levels is not { Level: > 0 } page || Auth.UserId is not { } owner)
            return;
        (_isAddingLevels, _haveLevelsFailed) = (true, false);
        AddAsync().Observe(error =>
        {
            ShellLog.LogError(error, "The words by level could not be added.");
            Publish(() =>
            {
                if (ReferenceEquals(_levels, page))
                    (_isAddingLevels, _haveLevelsFailed) = (false, true);
            });
        });

        async Task AddAsync()
        {
            // Hundreds of rows: not on the thread that draws.
            var added = await Task.Run(() => page.AddAsync(Localize, _lifetime.Token));
            Post(() =>
            {
                if (!ReferenceEquals(_levels, page) || Auth.UserId != owner)
                    return;
                Publish(() =>
                {
                    (_levels, _isAddingLevels) = (null, false);
                    _libraryToast = new NativeMessage(NativeMessageKind.Success, null,
                        string.Format(CultureInfo.CurrentCulture, Localize("Levels_Saved"), Number(added)));
                });
                _studyReloadPending = true;
                RefreshLibrary();
                _resources?.OnWordsAddedElsewhere();
                if (_vocabulary is { } vocabulary)
                    RunMoreOnUi(vocabulary.ReloadAsync);
            });
        }
    });

    /// <summary>"Not now", Back, or another page from the list beside it; not while the words are added.</summary>
    /// <returns>Whether it is not there now.</returns>
    private bool LeaveLevels()
    {
        if (_isAddingLevels)
            return false;
        if (_levels is not null)
            Publish(() => _levels = null);
        return true;
    }

    private void ResetLevels() => (_levels, _isOpeningLevels, _isAddingLevels, _haveLevelsFailed) = (null, false, false, false);
}
