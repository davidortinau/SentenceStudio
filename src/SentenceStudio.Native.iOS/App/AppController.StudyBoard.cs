using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Profile;
using SentenceStudio.Services;

namespace SentenceStudio.Native.iOS.App;

// The Study screen's focus column and Activities card (Study dashboard redesign):
// which focus is in use, the filter, and what a tile starts.
internal sealed partial class AppController
{
    /// <summary>The Activities card's filter. It lives with the screen, not the learner's data.</summary>
    internal NativeStudyFilter StudyFilter { get; private set; } = NativeStudyFilter.All;

    /// <summary>Tapping the collapsed focus card puts it in use; there is no other switch.</summary>
    internal void SelectStudyFocus(NativeDashboardMode focus)
    {
        if (_dashboard is not { } dashboard || Dashboard.Mode == focus || IsBusy)
            return;
        // Today's plan means nothing in Self study.
        StudyFilter = NativeStudyBoard.Effective(StudyFilter, focus);
        Dashboard = dashboard.SetMode(focus);
        Publish();
    }

    /// <summary>A Recent row: its combination becomes the Self study choice, with Self study in use.</summary>
    internal void SelectRecentSelfStudy(string recentId)
    {
        if (_dashboard is not { } dashboard || IsBusy)
            return;
        StudyFilter = NativeStudyBoard.Effective(StudyFilter, NativeDashboardMode.ChooseOwn);
        Dashboard = dashboard.SelectRecent(recentId);
        Publish();
        RefreshStudyResourceStats();
    }

    internal void SetStudyFilter(NativeStudyFilter filter)
    {
        if (StudyFilter == filter)
            return;
        StudyFilter = filter;
        Publish();
    }

    /// <summary>
    /// A tile starts its activity with the content of the focus in use. Under Guided, a plan
    /// step's tile opens that step (and records plan progress); any other tile takes the plan's
    /// resources and skill. Under Self study it takes the learner's choice.
    /// </summary>
    internal void LaunchStudyTile(string route)
    {
        if (_dashboard is null || IsBusy || IsQuizOpen || IsActivityOpen || IsStudyPairsOpen)
            return;
        GuidedLaunchErrorKey = null;
        var guided = Dashboard.Mode != NativeDashboardMode.ChooseOwn;
        if (guided && NativeStudyBoard.Marks(Dashboard.Cards).TryGetValue(route, out var mark))
        {
            OpenPlanCard(mark.Card.Id);
            return;
        }
        // A tile that takes no focus content starts the same under either focus.
        if (NativeStudyBoard.Tiles.FirstOrDefault(tile => tile.Route == route) is { UsesFocusContent: false })
        {
            Run(() => OpenOpenPracticeAsync(route));
            return;
        }
        if (ActivityResources.Asks(route))
        {
            Run(() => OpenWithResourceAsync(route));
            return;
        }
        if (!guided)
        {
            LaunchChooseOwnActivity(route);
            return;
        }
        if (route == NativeStudyBoard.QuizRoute)
            Run(OpenGuidedQuizAsync);
        else if (CanLaunchOutsidePlan(route))
            Run(() => OpenGuidedActivityAsync(route));
    }

    internal void StartQuickPass()
    {
        if (_services is null || IsBusy || IsQuizOpen || IsActivityOpen || IsStudyPairsOpen
            || _services.Provider.GetRequiredService<NativeActivityLaunchService>().QuickPass() is not { } launch)
            return;
        StartActivity(launch);
    }

    internal void DeclineQuickPass() => Run(async () =>
    {
        if (_dashboard is null)
            return;
        Dashboard = await _dashboard.DeclineQuickPassAsync(_lifetime.Token);
        _dashboardPlanToast = Dashboard.PlanNotice;
    });

    /// <summary>
    /// Whether a tile can start outside today's plan. Video Watching can: it opens the focus's
    /// video, or lets the learner pick one (<see cref="NativeResourceChooser"/>).
    /// </summary>
    internal static bool CanLaunchOutsidePlan(string route) =>
        route is NativeStudyBoard.QuizRoute or NativeActivityCatalog.VideoWatching
        || NativeActivityCatalog.ForRoute(route) is { PlanOnly: false }
        && ActivityPages.SupportsRoute(route);

    /// <summary>What an activity that needs a resource offers to pick from, when none that was chosen works for it.</summary>
    internal sealed record ResourcePick(string Route, ImmutableArray<ActivityResourceOption> Offered, string Search = "");

    /// <summary>Null while the picker is closed.</summary>
    internal ResourcePick? ResourcePicker { get; private set; }

    /// <summary>Starts with the first resource of the focus in use that works for the activity, or asks for one.</summary>
    private async Task OpenWithResourceAsync(string route)
    {
        if (_dashboard is null)
            return;
        var own = Dashboard.Mode == NativeDashboardMode.ChooseOwn;
        var selection = own ? await _dashboard.SelectChooseOwnQuizAsync(_lifetime.Token) : await _dashboard.SelectGuidedLaunchAsync(_lifetime.Token);
        if (own)
            Dashboard = _dashboard.State;
        if (await ChooseResourceAsync(route, selection?.ResourceIds ?? [], selection?.SkillId) && own && selection is not null)
            await _dashboard.RecordSelfStudyAsync(selection, _lifetime.Token);
    }

    /// <summary>Whether the activity started; otherwise the picker is open, or the page says why it could not.</summary>
    private async Task<bool> ChooseResourceAsync(string route, ImmutableArray<string> preferred, string? skillId)
    {
        if (_services is null || !_services.Provider.GetRequiredService<NativeActivityOwner>().TryCurrent(out var userId))
            return false;
        // Only the owner's own resources are opened, so the ids are a preference, not a grant.
        var choice = await _services.Provider.GetRequiredService<NativeResourceChooser>()
            .ChooseAsync(userId, route, preferred.IsDefault ? [] : preferred, _lifetime.Token);
        if (choice is null)
            GuidedLaunchErrorKey = "Study_LaunchUnavailable";
        else if (choice.Launch is { } launch)
            StartActivity(launch with { SkillId = skillId });
        else
            ResourcePicker = new(route, choice.Offered);
        return choice?.Launch is not null;
    }

    internal void SearchResources(string text)
    {
        if (ResourcePicker is not { } picker || picker.Search == text)
            return;
        ResourcePicker = picker with { Search = text };
        Publish();
    }

    internal void PickResource(string resourceId)
    {
        if (_services is null || ResourcePicker is not { } picker)
            return;
        ResourcePicker = null;
        Publish();
        Run(async () =>
        {
            if (_services is null
                || !_services.Provider.GetRequiredService<NativeActivityOwner>().TryCurrent(out var userId))
                return;
            var launch = await _services.Provider.GetRequiredService<NativeResourceChooser>()
                .FromPickAsync(userId, picker.Route, resourceId, _lifetime.Token);
            if (launch is null)
            {
                GuidedLaunchErrorKey = "Study_LaunchUnavailable";
                return;
            }
            StartActivity(launch);
        });
    }

    internal void DismissResourcePicker()
    {
        if (ResourcePicker is null)
            return;
        ResourcePicker = null;
        Publish();
    }

    private async Task OpenOpenPracticeAsync(string route)
    {
        if (_dashboard is null || _services is null || !CanLaunchOutsidePlan(route)
            || _dashboard.SelectOpenPracticeLaunch() is not { } selection)
            return;
        var launch = await _services.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, route, _lifetime.Token);
        if (launch is null)
        {
            GuidedLaunchErrorKey = "Study_LaunchUnavailable";
            Publish();
            return;
        }
        StartActivity(launch);
    }

    private async Task OpenGuidedQuizAsync()
    {
        if (_dashboard is null || _services is null)
            return;
        var selection = await _dashboard.SelectGuidedLaunchAsync(_lifetime.Token);
        if (selection is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        var launch = await _services.Provider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(selection.UserId, selection.ResourceIds, selection.SkillId,
                selection.DueOnly, selection.FocusVocabularyIds, _lifetime.Token);
        if (launch is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        await StartQuizAsync(launch);
    }

    private async Task OpenGuidedActivityAsync(string route)
    {
        if (_dashboard is null || _services is null)
            return;
        var selection = await _dashboard.SelectGuidedLaunchAsync(_lifetime.Token);
        if (selection is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        var launch = await _services.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, route, _lifetime.Token);
        if (launch is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        StartActivity(launch);
    }

    private void MarkGuidedUnavailable()
    {
        GuidedLaunchErrorKey = "Study_GuidedUnavailable";
        Publish();
    }

    /// <summary>A Guided launch outside the plan was refused; shown on the Activities card until the next tap.</summary>
    internal string? GuidedLaunchErrorKey { get; private set; }

    internal void DismissGuidedLaunchError()
    {
        if (GuidedLaunchErrorKey is null)
            return;
        GuidedLaunchErrorKey = null;
        Publish();
    }

    /// <summary>
    /// The word counts follow the Self study choice. Not through Run, which skips work while the
    /// app is busy: a choice made during a load would keep stale counts. A load in progress reads
    /// the counts itself, so the presenter skips this one then.
    /// </summary>
    private void RefreshStudyResourceStats()
    {
        if (_dashboard is not { } dashboard || _disposed)
            return;
        RefreshStudyResourceStatsAsync(dashboard).Observe(ex =>
            _logger?.LogWarning(ex, "Study word counts could not be refreshed."));
    }

    private async Task RefreshStudyResourceStatsAsync(NativeDashboardPresenter dashboard)
    {
        try
        {
            Dashboard = await dashboard.RefreshResourceStatsAsync(_lifetime.Token);
            Publish();
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
    }
}

// The Study header's language switcher.
internal sealed partial class AppController
{
    /// <summary>
    /// Makes <paramref name="language"/> the learner's target language through the profile save
    /// (the server first, then this device, which also applies the language's quiz and voice
    /// settings), then reloads Study. The language is one the header's switch offers: one the
    /// learner studies, or one under "Add a language".
    /// </summary>
    internal void SwitchStudyLanguage(string language)
    {
        if (_services is null || IsBusy || _dashboard is not { } dashboard
            || string.Equals(Dashboard.TargetLanguage, language, StringComparison.OrdinalIgnoreCase)
            || !Dashboard.OffersLanguage(language))
            return;
        var scope = _services.Provider.GetRequiredService<DeviceUserScopeProvider>();
        if (ShellOwner is not { } owner || !scope.TryGetUserProfileId(out var active)
            || !string.Equals(owner, active, StringComparison.Ordinal))
        {
            _logger?.LogWarning("Study language switch refused an absent or untrusted owner.");
            return;
        }
        GuidedLaunchErrorKey = null;
        DashboardStarterErrorKey = null;
        Run(async () =>
        {
            using var profile = new ProfileCoordinator(
                _services.Provider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileWriteStore>(), scope,
                _services.Provider.GetRequiredService<ILogger<ProfileCoordinator>>(),
                _services.Provider.GetRequiredService<DeviceStudySettings>(),
                _services.Provider.GetRequiredService<INativeProfileRemoteStore>());
            var saved = await profile.OpenAsync(owner, _lifetime.Token)
                && profile.SetTargetLanguage(language)
                && await profile.SaveAsync(_lifetime.Token);
            if (!saved)
            {
                GuidedLaunchErrorKey = "Study_LanguageUnavailable";
                return;
            }
            await FollowStudyLanguageOnProfilePageAsync(language);
            await RefreshProfileSummaryAsync();
            // The Library counts the words of the language studied.
            _mountain?.Reset();
            RefreshLibraryCounts();
            Dashboard = await dashboard.LoadAsync(_lifetime.Token);
        });
    }

    // A Profile page left open holds the language studied when it was read, and its Save sends
    // it: it takes the language now studied, keeping edits not saved yet, so a later save does
    // not put the earlier language back.
    private async Task FollowStudyLanguageOnProfilePageAsync(string language)
    {
        if (_profile is not { IsOpen: true } open)
            return;
        if (open.HasUnsavedChanges)
            open.SetTargetLanguage(language);
        else
            await open.ReloadAsync(_lifetime.Token);
    }
}
