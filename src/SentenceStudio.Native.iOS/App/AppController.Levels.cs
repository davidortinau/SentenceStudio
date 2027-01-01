using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.App;

/// <summary>The Library's Quick add of words by level (<see cref="LevelAdding"/>).</summary>
internal sealed partial class AppController
{
    private bool _isAddingLevels;
    private (string Owner, string Language)? _levelsOffered;

    /// <summary>The page while it is open.</summary>
    internal LevelAdding? Levels { get; private set; }

    internal bool IsAddingLevels => _isAddingLevels;

    internal bool HasLevelsFailed { get; private set; }

    /// <summary>The language studied has words by level, explained in the learner's own.</summary>
    internal bool OffersLevels => _levelsOffered is { } offered && offered.Owner == LibraryOwner() && offered.Language == Dashboard.TargetLanguage;

    private async Task ReadLevelsOfferedAsync(string owner)
    {
        if (_services is null || Dashboard.TargetLanguage is not { Length: > 0 } language)
            return;
        var profile = await _services.Provider.GetRequiredService<IUserProfileStore>().GetByIdAsync(owner);
        (string, string)? offered = profile is not null && LevelWords.For(language, profile.NativeLanguage) is not null ? (owner, language) : null;
        if (_disposed || offered == _levelsOffered)
            return;
        _levelsOffered = offered;
        Publish();
    }

    internal void OpenLevels()
    {
        if (_disposed || IsBusy || _services is null || !OffersLevels || LibraryOwner() is not { } owner)
            return;
        var (store, language) = (_services.Provider.GetRequiredService<IStartStore>(), Dashboard.TargetLanguage);
        OpenAsync().Observe(ReportLevelsFailure);

        async Task OpenAsync()
        {
            var page = await LevelAdding.OpenAsync(store, owner, language, "English", _lifetime.Token);
            if (_disposed || LibraryOwner() != owner)
                return;
            (Levels, HasLevelsFailed) = (page, false);
            Publish();
        }
    }

    internal void PickLevel(int level)
    {
        if (_isAddingLevels)
            return;
        Levels?.Pick(level);
        Publish();
    }

    internal void AddLevels()
    {
        if (_isAddingLevels || Levels is not { Level: > 0 } page)
            return;
        (_isAddingLevels, HasLevelsFailed) = (true, false);
        Publish();
        AddAsync().Observe(ReportLevelsFailure);

        async Task AddAsync()
        {
            // Hundreds of rows: not on the thread that draws.
            var added = await Task.Run(() => page.AddAsync(Text, _lifetime.Token));
            if (_disposed)
                return;
            _isAddingLevels = false;
            Levels = null;
            _newWordToast = new NativeMessage(NativeMessageKind.Success, null,
                string.Format(CultureInfo.CurrentCulture, Text("Levels_Saved"), added.ToString("N0", CultureInfo.CurrentCulture)));
            ReloadStudyOfNewLearner();
            RefreshLibraryCounts();
            RefreshResourceCount();
            Publish();
            if (Vocabulary is { } vocabulary)
                await vocabulary.ReloadAsync();
            if (Resources is { } resources)
                RunResources(resources.LoadListAsync);
        }
    }

    internal void CloseLevels()
    {
        if (_isAddingLevels)
            return;
        Levels = null;
        Publish();
    }

    private void ReportLevelsFailure(Exception error)
    {
        if (_disposed || error is OperationCanceledException)
            return;
        _logger?.LogError(error, "The words by level could not be read or added.");
        (_isAddingLevels, HasLevelsFailed) = (false, true);
        Publish();
    }
}
