using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;

namespace SentenceStudio.Native.iOS.App;

// Source ApplicationController (SetDashboardModeAsync, the Choose My Own selector, OpenChooseOwnQuizAsync,
// OpenChooseOwnActivityAsync and OpenFlashcardPreview) on the same shared NativeDashboardPresenter.
internal sealed partial class AppController
{
    private string? _chooseOwnSelector;
    private string _chooseOwnSearch = string.Empty;
    private ImmutableArray<NativeChooseOwnOption> _chooseOwnResourcesListed;
    private ImmutableArray<NativeChooseOwnOption> _chooseOwnResourceOrder;

    internal bool InsightExpanded { get; private set; }

    internal string? ChooseOwnSelector => _chooseOwnSelector;

    internal string ChooseOwnSearch => _chooseOwnSearch;

    /// <summary>The Guided card's "why this plan" explanation is open (in memory only).</summary>
    internal bool PlanExplanationOpen { get; private set; }

    /// <summary>The Guided card's skill details are open (in memory only); one sheet shows either.</summary>
    internal bool SkillDetailsOpen { get; private set; }

    internal void OpenPlanExplanation()
    {
        PlanExplanationOpen = true;
        SkillDetailsOpen = false;
        Publish();
    }

    /// <summary>The plan has no explanation now: forget an open flag so the sheet cannot open by itself later.</summary>
    internal void ForgetPlanExplanation() => PlanExplanationOpen = false;

    internal void OpenSkillDetails()
    {
        SkillDetailsOpen = true;
        PlanExplanationOpen = false;
        Publish();
    }

    /// <summary>The plan has no skill to show now: forget an open flag, as for the explanation.</summary>
    internal void ForgetSkillDetails() => SkillDetailsOpen = false;

    /// <summary>The Guided card's sheet was dismissed: whichever it showed is closed.</summary>
    internal void ClosePlanExplanation()
    {
        if (!PlanExplanationOpen && !SkillDetailsOpen)
            return;
        PlanExplanationOpen = false;
        SkillDetailsOpen = false;
        Publish();
    }

    internal void ToggleInsight()
    {
        InsightExpanded = !InsightExpanded;
        Publish();
    }

    internal void SelectDashboardMode(NativeDashboardMode mode)
    {
        if (_dashboard is not { } dashboard || Dashboard.Mode == mode)
            return;
        Run(async () =>
        {
            Dashboard = dashboard.SetMode(mode);
            Dashboard = mode == NativeDashboardMode.ChooseOwn
                ? await dashboard.LoadChooseOwnAsync(_lifetime.Token)
                : await dashboard.LoadAsync(_lifetime.Token);
        });
    }

    internal void RetryChooseOwn()
    {
        if (_dashboard is not { } dashboard)
            return;
        Run(async () => Dashboard = await dashboard.LoadChooseOwnAsync(_lifetime.Token));
    }

    internal void ExpandChooseOwnActivities(bool expanded)
    {
        if (_dashboard is null)
            return;
        Dashboard = _dashboard.SetChooseOwnExpanded(expanded);
        Publish();
    }

    internal void OpenChooseOwnSelector(string kind)
    {
        if (Dashboard.Mode != NativeDashboardMode.ChooseOwn
            || Dashboard.ChooseOwn is not { ErrorKey: null })
            return;
        _chooseOwnSelector = kind;
        _chooseOwnSearch = string.Empty;
        _chooseOwnResourceOrder = default;
        Publish();
    }

    internal void DismissChooseOwnSelector()
    {
        if (_chooseOwnSelector is null)
            return;
        _chooseOwnSelector = null;
        _chooseOwnSearch = string.Empty;
        _chooseOwnResourceOrder = default;
        Publish();
    }

    internal void FilterChooseOwn(string query)
    {
        if (_chooseOwnSelector is null || _chooseOwnSearch == query)
            return;
        _chooseOwnSearch = query;
        Publish();
    }

    /// <summary>
    /// Issue 244: the chosen resources lead the list as the selection stood when the sheet
    /// opened or the list was last reloaded. Switching a row does not reorder the list.
    /// </summary>
    internal ImmutableArray<NativeChooseOwnOption> ChooseOwnResourceOrder()
    {
        if (Dashboard.ChooseOwn is not { } state)
            return [];
        if (_chooseOwnResourceOrder.IsDefault || state.Resources != _chooseOwnResourcesListed)
        {
            _chooseOwnResourcesListed = state.Resources;
            _chooseOwnResourceOrder = NativeChooseOwnOrder.SelectedFirst(state.Resources, state.SelectedResourceIds);
        }
        return _chooseOwnResourceOrder;
    }

    internal void SelectChooseOwn(string? id)
    {
        if (_dashboard is null || Dashboard.ChooseOwn is not { } state)
            return;
        if (_chooseOwnSelector == "resources")
        {
            if (id is null)
                return;
            var selected = state.SelectedResourceIds.IsDefault ? [] : state.SelectedResourceIds.ToList();
            if (!selected.Remove(id))
                selected.Add(id);
            Dashboard = _dashboard.SelectChooseOwn(selected, state.SelectedSkillId);
            if (Dashboard is { ChooseOwn.ErrorKey: not null } || Dashboard.Phase == NativePhase.Blocked)
            {
                DismissChooseOwnSelector();
                return;
            }
        }
        else
        {
            Dashboard = _dashboard.SelectChooseOwn(state.SelectedResourceIds, id);
            DismissChooseOwnSelector();
            RefreshStudyResourceStats();
            return;
        }
        Publish();
        RefreshStudyResourceStats();
    }

    /// <summary>
    /// Source StudyResources, a Library row's "Study This": Study opens on Choose My Own with these
    /// resources selected (a resource row's, or the resources a word row's word belongs to), for
    /// the learner to pick the activity. With none of them offered (another language's) Study
    /// keeps its focus and choice and says why.
    /// </summary>
    internal void StudyResources(IReadOnlyList<string> resourceIds)
    {
        if (_dashboard is not { } dashboard || resourceIds.Count == 0 || IsBusy
            || _resources?.IsNavigationBlocked == true || _vocabulary?.IsNavigationBlocked == true)
            return;
        GuidedLaunchErrorKey = null;
        // One step: the tab switch inside it cannot start a competing load first.
        Run(async () =>
        {
            SelectTab(StudyTab);
            var outcome = await dashboard.StudyThisAsync(resourceIds, _lifetime.Token);
            Dashboard = dashboard.State;
            if (outcome == NativeStudyThisOutcome.NotOffered)
                GuidedLaunchErrorKey = "Study_StudyThisNotOffered";
        });
    }

    /// <summary>Source LaunchChooseOwnActivity: the quiz tile, or an activity Next can draw.</summary>
    internal void LaunchChooseOwnActivity(string route)
    {
        if (IsQuizOpen || IsActivityOpen || IsStudyPairsOpen)
            return;
        if (route == "vocab-quiz")
            Run(OpenChooseOwnQuizAsync);
        else if (NativeActivityCatalog.IsImplemented(route) && ActivityPages.SupportsRoute(route))
            Run(() => OpenChooseOwnActivityAsync(route));
    }

    private async Task OpenChooseOwnQuizAsync()
    {
        if (_dashboard is null || _services is null || Dashboard.Mode != NativeDashboardMode.ChooseOwn)
            return;
        // Same re-validation against owned resources and skills as the source tile.
        var selection = await _dashboard.SelectChooseOwnQuizAsync(_lifetime.Token);
        Dashboard = _dashboard.State;
        if (selection is null)
            return;
        var launch = await _services.Provider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(selection.UserId, selection.ResourceIds, selection.SkillId,
                selection.DueOnly, selection.FocusVocabularyIds, _lifetime.Token);
        if (launch is null)
        {
            MarkChooseOwnUnavailable();
            return;
        }
        await _dashboard.RecordSelfStudyAsync(selection, _lifetime.Token);
        await StartQuizAsync(launch);
    }

    private async Task OpenChooseOwnActivityAsync(string route)
    {
        if (_dashboard is null || _services is null || Dashboard.Mode != NativeDashboardMode.ChooseOwn)
            return;
        var selection = await _dashboard.SelectChooseOwnQuizAsync(_lifetime.Token);
        Dashboard = _dashboard.State;
        if (selection is null)
            return;
        var launch = await _services.Provider.GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, route, _lifetime.Token);
        if (launch is null)
        {
            MarkChooseOwnUnavailable();
            return;
        }
        await _dashboard.RecordSelfStudyAsync(selection, _lifetime.Token);
        StartActivity(launch);
    }

    private void MarkChooseOwnUnavailable() => Dashboard = Dashboard with
    {
        ChooseOwn = Dashboard.ChooseOwn is { } choice
            ? choice with { ErrorKey = "NativeDashboard_SelectionUnavailable" }
            : null,
    };

    /// <summary>
    /// Source OpenFlashcardPreview (insight "Preview plan vocabulary"): Flashcard Preview for the
    /// shown plan's date. In memory only, no timer.
    /// </summary>
    internal void OpenFlashcardPreview()
    {
        if (_services is null || IsActivityOpen || IsQuizOpen
            || Dashboard.Phase != NativePhase.Ready
            || Dashboard.PlanDate is not { } planDate
            || Dashboard.Narrative?.VocabInsight?.PreviewWords is not { Count: > 0 })
            return;
        var launch = _services.Provider.GetRequiredService<NativeActivityLaunchService>().FromPlanPreview(planDate);
        if (launch is null)
        {
            Dashboard = Dashboard with { Phase = NativePhase.Error, ErrorKey = NativeMatchingText.Unavailable };
            Publish();
            return;
        }
        StartActivity(launch);
    }
}
