using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.App;

/// <summary>The tabs' introductions: one card on a tab's page, for new accounts, until "Got it".</summary>
internal sealed partial class AppController
{
    private (string Owner, IReadOnlySet<IntroducedTab> Tabs)? _introductions;
    private long _introductionsRead;
    private bool _wasLibraryIntroduced;

    /// <summary>The card of a tab while it is to be shown. The Library's waits for the words it counts.</summary>
    internal TabIntroduction? Introduction(IntroducedTab tab)
    {
        if (_introductions is not { } open || open.Owner != LibraryOwner() || !open.Tabs.Contains(tab))
            return null;
        if (tab != IntroducedTab.Library)
            return TabIntroductions.Card(tab, Text);
        return Mountain?.Mountain is { Met: > 0 } words
            ? TabIntroductions.Card(tab, Text, Services.Progress.Mountain.BySource(words.Words)) : null;
    }

    /// <summary>A mountain opened from Study on a phone has the Library's card only while the list has not shown it.</summary>
    internal bool IsLibraryIntroducedOnMountain => IsRegularWidth || !_wasLibraryIntroduced;

    /// <summary>The Library's list is what the learner sees there.</summary>
    internal void KeepLibraryListSeen() => _wasLibraryIntroduced |= SelectedTab == LibraryTab && !IsMountainOpen;

    /// <summary>After a sign-in, after a sync and when Settings is opened, as another device may have put a card away.</summary>
    private async Task ReadIntroductionsAsync()
    {
        if (_services is null || LibraryOwner() is not { } owner)
            return;
        var read = Interlocked.Increment(ref _introductionsRead);
        try
        {
            var profiles = _services.Provider.GetRequiredService<IUserProfileStore>();
            var tabs = await MainThread.ReturnToAsync(() => TabIntroductions.OpenAsync(profiles, owner, _lifetime.Token));
            if (_disposed || read != _introductionsRead || LibraryOwner() != owner)
                return;
            var before = _introductions;
            _introductions = (owner, tabs);
            if (before is not { } had || had.Owner != owner || !had.Tabs.SetEquals(tabs))
                Publish();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "The introductions could not be read; the pages go without them.");
        }
    }

    private void RefreshIntroductions() => ReadIntroductionsAsync().Observe(error =>
        _logger?.LogWarning(error, "The introductions could not be read again."));

    internal void CloseIntroduction(IntroducedTab tab)
    {
        if (_services is null || _introductions is not { } open || open.Owner != LibraryOwner())
            return;
        Interlocked.Increment(ref _introductionsRead);
        _introductions = (open.Owner, open.Tabs.Where(other => other != tab).ToHashSet());
        Publish();
        StoreAsync().Observe(error => _logger?.LogWarning(error, "The introduction of {Tab} could not be put away; it comes back.", tab));

        async Task StoreAsync()
        {
            if (!await TabIntroductions.GotItAsync(_services.Provider.GetRequiredService<IUserProfileStore>(), open.Owner, tab, _lifetime.Token))
                _logger?.LogWarning("The introduction of {Tab} could not be put away; it comes back.", tab);
        }
    }
}
