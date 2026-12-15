using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.iOS.App;

// The Study screen's focus column and Activities card (Study dashboard redesign, 2026-12-15):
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
        if (Dashboard.Mode == NativeDashboardMode.ChooseOwn)
        {
            LaunchChooseOwnActivity(route);
            return;
        }
        if (NativeStudyBoard.Marks(Dashboard.Cards).TryGetValue(route, out var mark))
        {
            OpenPlanCard(mark.Card.Id);
            return;
        }
        if (route == NativeStudyBoard.QuizRoute)
            Run(OpenGuidedQuizAsync);
        else if (CanLaunchOutsidePlan(route))
            Run(() => OpenGuidedActivityAsync(route));
    }

    /// <summary>
    /// Whether a tile can start outside today's plan: Video Watching opens only as a plan step
    /// until it can pick a video of its own.
    /// </summary>
    internal static bool CanLaunchOutsidePlan(string route) =>
        route == NativeStudyBoard.QuizRoute
        || NativeActivityCatalog.ForRoute(route) is { PlanOnly: false }
        && ActivityPages.SupportsRoute(route);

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
        GuidedLaunchErrorKey = "NativeDashboard_SelectionUnavailable";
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

    /// <summary>The word counts follow the Self study choice.</summary>
    private void RefreshStudyResourceStats()
    {
        if (_dashboard is not { } dashboard)
            return;
        Run(async () => Dashboard = await dashboard.RefreshResourceStatsAsync(_lifetime.Token));
    }
}
