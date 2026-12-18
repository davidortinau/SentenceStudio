using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

internal sealed partial class AndroidSliceShell
{
    /// <summary>
    /// A Library row's Study This (iOS StudyResources): Study opens on Choose My Own with these
    /// resources selected (a resource row's, or the resources a word belongs to), for the
    /// learner to pick the activity. Only resources Choose My Own offers are selected.
    /// </summary>
    private void StudyResources(IReadOnlyList<string> resourceIds) => Publish(() =>
    {
        if (_dashboard is not { } dashboard || resourceIds.Count == 0
            || !HasDashboardOwner(Auth.UserId) || _tab == ShellTab.Study
            || !ShowsBottomTabs || IsTabNavigationBlocked
            || _vocabulary?.IsNavigationBlocked == true)
            return;
        var ids = resourceIds.Distinct(StringComparer.Ordinal).ToArray();
        // Study's root, not its Today's Plan page: Choose My Own shows there.
        _studyDestination = NativeDestination.Dashboard;
        if (!SelectTabNow(ShellTab.Study))
            return;
        // Queued after any reload the switch started, so the selection is the last word.
        Execute(async cancellationToken =>
        {
            if (!ReferenceEquals(_dashboard, dashboard) || !HasDashboardOwner(Auth.UserId)
                || dashboard.SetMode(NativeDashboardMode.ChooseOwn).Phase == NativePhase.Blocked)
                return;
            var state = await dashboard.LoadChooseOwnAsync(cancellationToken);
            if (!ReferenceEquals(_dashboard, dashboard)
                || state.ChooseOwn is not { } chooseOwn || chooseOwn.Resources.IsDefault)
                return;
            var offered = ids.Where(id => chooseOwn.Resources.Any(option => option.Id == id))
                .ToArray();
            var selected = dashboard.SelectChooseOwn(offered, chooseOwn.SelectedSkillId);
            if (selected.ChooseOwn?.ErrorKey is { } error)
                ShowError(Localize(error));
        });
    });
}
