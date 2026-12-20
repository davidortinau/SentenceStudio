using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

internal sealed partial class AndroidSliceShell
{
    /// <summary>
    /// A Library row's Study This (iOS StudyResources): Study opens on Choose My Own with these
    /// resources selected (a resource row's, or the resources a word belongs to), for the
    /// learner to pick the activity. Only resources Choose My Own offers are selected; with none
    /// offered (another language's) Study keeps its focus and choice and says why.
    /// </summary>
    private void StudyResources(IReadOnlyList<string> resourceIds) => Publish(() =>
    {
        if (_dashboard is not { } dashboard || resourceIds.Count == 0
            || !HasDashboardOwner(Auth.UserId) || _tab == ShellTab.Study
            || !ShowsBottomTabs || IsTabNavigationBlocked
            || _vocabulary?.IsNavigationBlocked == true)
            return;
        var ids = resourceIds.Distinct(StringComparer.Ordinal).ToArray();
        _studyLaunchErrorKey = null;
        // Study's root, not its Today's Plan page: Choose My Own shows there.
        _studyDestination = NativeDestination.Dashboard;
        if (!SelectTabNow(ShellTab.Study))
            return;
        // Queued after any reload the switch started, so the selection is the last word.
        Execute(async cancellationToken =>
        {
            if (!ReferenceEquals(_dashboard, dashboard) || !HasDashboardOwner(Auth.UserId))
                return;
            var outcome = await dashboard.StudyThisAsync(ids, cancellationToken);
            if (!ReferenceEquals(_dashboard, dashboard))
                return;
            if (outcome == NativeStudyThisOutcome.NotOffered)
                Publish(() => _studyLaunchErrorKey = "Study_StudyThisNotOffered");
            else if (dashboard.State.ChooseOwn?.ErrorKey is { } error)
                ShowError(Localize(error));
        });
    });
}
