using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.Android;

/// <summary>
/// A tab's introduction (<see cref="TabIntroductions"/>, docs/moeum.md "Milestone 7"): one card among what the page shows, for new
/// accounts, until "Got it".
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private (string Owner, IReadOnlySet<IntroducedTab> Tabs)? _introductions;
    private readonly HashSet<IntroducedTab> _introductionsPutAway = [];
    private int _introductionsRequest;

    /// <summary>The Library's list had its card on this visit, so the mountain's own page does not repeat it.</summary>
    private bool _isLibraryIntroductionSeen;

    /// <summary>After a sign-in and a sync: another device can have put one away.</summary>
    private void RefreshIntroductions()
    {
        if (_scope is null || _preview || MoreOwner() is not { } owner)
            return;
        var profiles = _scope.ServiceProvider.GetRequiredService<IUserProfileStore>();
        var request = ++_introductionsRequest;
        ReadAsync().Observe(error => ShellLog.LogWarning("The introductions could not be read ({FailureType}).", error.GetType().Name));

        async Task ReadAsync()
        {
            var open = await Task.Run(() => TabIntroductions.OpenAsync(profiles, owner, _lifetime.Token));
            Post(() =>
            {
                if (request != _introductionsRequest || Auth.UserId != owner
                    || _introductions is { } last && last.Owner == owner && last.Tabs.SetEquals(open))
                    return;
                _introductions = (owner, open);
                ApplyPublishedState();
            });
        }
    }

    /// <summary>So that Study opens with its card, and nothing moves for it a moment later.</summary>
    private async Task<(string Owner, IReadOnlySet<IntroducedTab> Tabs)?> ReadIntroductionsAsync(string? owner, CancellationToken cancellationToken)
    {
        if (_scope is null || owner is null)
            return null;
        var profiles = _scope.ServiceProvider.GetRequiredService<IUserProfileStore>();
        try
        {
            return (owner, await Task.Run(() => TabIntroductions.OpenAsync(profiles, owner, cancellationToken), cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShellLog.LogWarning("The introductions could not be read ({FailureType}).", ex.GetType().Name);
            return null;
        }
    }

    private void ResetIntroductions()
    {
        _introductionsRequest++;
        _introductions = null;
        _introductionsPutAway.Clear();
        _isLibraryIntroductionSeen = false;
    }

    private bool IsIntroduced(IntroducedTab tab) => _introductions is { } open && open.Owner == Auth.UserId && HasDashboardOwner(open.Owner)
        && open.Tabs.Contains(tab) && !_introductionsPutAway.Contains(tab);

    private void PutIntroductionAway(IntroducedTab tab)
    {
        if (_scope is null || MoreOwner() is not { } owner)
            return;
        var profiles = _scope.ServiceProvider.GetRequiredService<IUserProfileStore>();
        Publish(() =>
        {
            _introductionsPutAway.Add(tab);
            _hasJustSaved |= !Dashboard.HasPendingSync;
        });
        RunMoreOnUi(async () =>
        {
            var isStored = false;
            try
            {
                isStored = await Task.Run(() => TabIntroductions.GotItAsync(profiles, owner, tab, _lifetime.Token));
            }
            finally
            {
                // It comes back, as on the next launch.
                if (!isStored && Auth.UserId == owner)
                {
                    ShellLog.LogWarning("The introduction of {Tab} could not be put away.", tab);
                    Publish(() => _introductionsPutAway.Remove(tab));
                }
            }
        });
    }

    /// <summary>The card of a tab, or null when it has none to show.</summary>
    /// <param name="library">The Library's mountain by source; its card waits for it.</param>
    private ComposableNode? IntroductionCard(IntroducedTab tab, AndroidVisualPalette palette, Mountain? library = null)
    {
        if (!IsIntroduced(tab) || tab == IntroducedTab.Library && library is null)
            return null;
        var card = TabIntroductions.Card(tab, Localize, library);
        var key = "native.intro." + tab.ToString().ToLowerInvariant();
        var title = StartWords(card.Title, 22, palette.OnPrimary, palette.HeadingFont, FontWeight.ExtraBold, key + ".title", heading: true);
        var button = new TextButton(() => PutIntroductionAway(tab), enabled: true)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).WidthIn(min: 104).Border(2, palette.OnPrimary, 24).TestTag(key + ".got-it"),
        };
        button.Add(StartWords(card.Button, AndroidVisualTheme.ReadableText, palette.OnPrimary, null, FontWeight.SemiBold));
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(key),
            Shape = Shape.RoundedCorners(20),
            Color = palette.Primary,
        };
        surface.Add(new Column(Arrangement.SpacedBy(8))
        {
            Modifier.FillMaxWidth().Padding(horizontal: 20, vertical: 16),
            title,
            StartWords(card.Body, AndroidVisualTheme.ReadableText, palette.OnPrimary, null, FontWeight.Normal, key + ".body"),
            button,
        });
        return surface;
    }
}
