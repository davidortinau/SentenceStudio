using SentenceStudio.Services;
using System.Collections.Immutable;
using AndroidX.Compose;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The Study page's focus column and Activities card (iOS AppController.StudyBoard): which focus
/// is in use, the filter, what a tile starts, and the picker of what to read or watch. The rules are the
/// shared ones (<see cref="NativeStudyBoard"/>); this head only draws and launches.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>The Activities card's filter. It lives with the screen, not the learner's data.</summary>
    private NativeStudyFilter _studyFilter = NativeStudyFilter.All;

    /// <summary>A launch from the board was refused; shown on the Activities card until the next tap.</summary>
    private string? _studyLaunchErrorKey;

    /// <summary>What an activity that needs a resource offers to pick from, when none that was chosen works for it.</summary>
    private sealed record ResourcePick(string Route, ImmutableArray<ActivityResourceOption> Offered)
    {
        internal MutableState<TextFieldValue> Search { get; } = new(ComposeExtensions.NewTextFieldValue(string.Empty));
    }

    /// <summary>Null while the picker is closed.</summary>
    private ResourcePick? _resourcePicker;

    /// <summary>Another account, or the Debug preview, starts the board afresh.</summary>
    private void ResetStudyBoard()
    {
        _studyFilter = NativeStudyFilter.All;
        _studyLaunchErrorKey = null;
        _resourcePicker = null;
        ResetMaterial();
        ResetStudyTime();
    }

    /// <summary>Tapping the collapsed focus card puts it in use; there is no other switch.</summary>
    private void SelectStudyFocus(NativeDashboardMode focus) => Execute(_ =>
    {
        if (_preview || !HasDashboardOwner(Auth.UserId) || _dashboard is not { } dashboard
            || Dashboard.Mode == focus)
            return Task.CompletedTask;
        // Today's plan means nothing in Self study.
        Publish(() =>
        {
            _studyFilter = NativeStudyBoard.Effective(_studyFilter, focus);
            _studyLaunchErrorKey = null;
        });
        dashboard.SetMode(focus);
        return Task.CompletedTask;
    });

    /// <summary>A Recent row: its combination becomes the Self study choice, with Self study in use.</summary>
    private void SelectRecentSelfStudy(string recentId) => Execute(async cancellationToken =>
    {
        if (_preview || !HasDashboardOwner(Auth.UserId) || _dashboard is not { } dashboard)
            return;
        Publish(() =>
        {
            _studyFilter = NativeStudyBoard.Effective(_studyFilter, NativeDashboardMode.ChooseOwn);
            _studyLaunchErrorKey = null;
        });
        dashboard.SelectRecent(recentId);
        await dashboard.RefreshResourceStatsAsync(cancellationToken);
    });

    private void SetStudyFilter(NativeStudyFilter filter)
    {
        if (_studyFilter == filter)
            return;
        Publish(() => _studyFilter = filter);
    }

    /// <summary>The Self study card's Retry: the choices are read again.</summary>
    private void RetryChooseOwn() => Execute(async cancellationToken =>
    {
        if (!HasDashboardOwner(Auth.UserId) || _dashboard is not { } dashboard)
            return;
        await dashboard.LoadChooseOwnAsync(cancellationToken);
        await dashboard.RefreshResourceStatsAsync(cancellationToken);
    });

    /// <summary>
    /// A tile starts its activity with the content of the focus in use. Under Guided, a plan
    /// step's tile opens that step (and records plan progress); any other tile takes the plan's
    /// resources and skill. Under Self study it takes the learner's choice.
    /// </summary>
    private void LaunchStudyTile(string route)
    {
        if (Busy.Value || _dashboard is null || !_preview && !HasDashboardOwner(Auth.UserId))
            return;
        Publish(() => _studyLaunchErrorKey = null);
        // The Debug preview opens its sample plan's steps only.
        if (_preview)
        {
            if (Dashboard.Phase == NativePhase.Ready
                && NativeStudyBoard.Marks(Dashboard.Cards).TryGetValue(route, out var sample))
                OpenPlanCard(sample.Card.Id);
            return;
        }
        var guided = Dashboard.Mode != NativeDashboardMode.ChooseOwn;
        if (guided && Dashboard.Phase == NativePhase.Ready
            && NativeStudyBoard.Marks(Dashboard.Cards).TryGetValue(route, out var mark))
        {
            OpenPlanCard(mark.Card.Id);
            return;
        }
        // A tile that takes no focus content starts the same under either focus.
        if (NativeStudyBoard.Tiles.FirstOrDefault(tile => tile.Route == route) is { UsesFocusContent: false })
        {
            Execute(cancellationToken => OpenOpenPracticeAsync(route, cancellationToken));
            return;
        }
        if (ActivityResources.Asks(route))
        {
            Execute(cancellationToken => OpenWithResourceAsync(route, cancellationToken));
            return;
        }
        if (!guided)
        {
            if (route == NativeStudyBoard.QuizRoute)
                OpenChooseOwnQuiz();
            else if (NativeActivityCatalog.IsImplemented(route))
                OpenChooseOwnActivity(route);
            return;
        }
        if (route == NativeStudyBoard.QuizRoute)
            Execute(OpenGuidedQuizAsync);
        else if (CanLaunchOutsidePlan(route))
            Execute(cancellationToken => OpenGuidedActivityAsync(route, cancellationToken));
    }

    /// <summary>The quick pass over the words missed today, offered once the plan is done.</summary>
    private void StartQuickPass() => Execute(async cancellationToken =>
    {
        if (_scope is null || !HasDashboardOwner(Auth.UserId)
            || _scope.ServiceProvider.GetRequiredService<NativeActivityLaunchService>().QuickPass() is not { } launch)
            return;
        await StartActivityAsync(launch, cancellationToken);
    });

    private void DeclineQuickPass() => Execute(async cancellationToken =>
    {
        if (_dashboard is not null)
            await _dashboard.DeclineQuickPassAsync(cancellationToken);
    });

    /// <summary>
    /// Whether a tile can start outside today's plan. Video Watching can: it opens the focus's
    /// video, or lets the learner pick one (<see cref="NativeResourceChooser"/>).
    /// </summary>
    private static bool CanLaunchOutsidePlan(string route) =>
        route is NativeStudyBoard.QuizRoute or NativeActivityCatalog.VideoWatching
        || NativeActivityCatalog.ForRoute(route) is { PlanOnly: false };

    /// <summary>Whether this head can start a tile under Self study.</summary>
    private static bool CanLaunchSelfStudy(string route) =>
        route == NativeStudyBoard.QuizRoute || NativeActivityCatalog.IsImplemented(route);

    /// <summary>Starts with the first resource of the focus in use that works for the activity, or asks for one.</summary>
    private async Task OpenWithResourceAsync(string route, CancellationToken cancellationToken)
    {
        if (_dashboard is null)
            return;
        var own = Dashboard.Mode == NativeDashboardMode.ChooseOwn;
        var selection = own ? await _dashboard.SelectChooseOwnQuizAsync(cancellationToken) : await _dashboard.SelectGuidedLaunchAsync(cancellationToken);
        if (await ChooseResourceAsync(route, selection?.ResourceIds ?? [], selection?.SkillId, cancellationToken) && own && selection is not null)
            await _dashboard.RecordSelfStudyAsync(selection, cancellationToken);
    }

    /// <summary>Whether the activity started; otherwise the picker is open, or the page says why it could not.</summary>
    private async Task<bool> ChooseResourceAsync(string route, ImmutableArray<string> preferred, string? skillId, CancellationToken cancellationToken)
    {
        if (_scope is null || Auth.UserId is not { } owner || !HasDashboardOwner(owner))
            return false;
        // Only the owner's own resources are opened, so the ids are a preference, not a grant.
        var choice = await _scope.ServiceProvider.GetRequiredService<NativeResourceChooser>()
            .ChooseAsync(owner, route, preferred.IsDefault ? [] : preferred, cancellationToken);
        if (choice is null)
            Publish(() => _studyLaunchErrorKey = "Study_LaunchUnavailable");
        else if (choice.Launch is { } launch)
            await StartActivityAsync(launch with { SkillId = skillId }, cancellationToken);
        else
            Publish(() => _resourcePicker = new(route, choice.Offered));
        return choice?.Launch is not null;
    }

    private void PickResource(string resourceId)
    {
        if (_resourcePicker is not { Route: var route })
            return;
        Publish(() => _resourcePicker = null);
        Execute(async cancellationToken =>
        {
            if (_scope is null || Auth.UserId is not { } owner || !HasDashboardOwner(owner))
                return;
            var launch = await _scope.ServiceProvider.GetRequiredService<NativeResourceChooser>()
                .FromPickAsync(owner, route, resourceId, cancellationToken);
            if (launch is null)
            {
                Publish(() => _studyLaunchErrorKey = "Study_LaunchUnavailable");
                return;
            }
            await StartActivityAsync(launch, cancellationToken);
        });
    }

    private void DismissResourcePicker()
    {
        if (_resourcePicker is not null)
            Publish(() => _resourcePicker = null);
    }

    private async Task OpenOpenPracticeAsync(string route, CancellationToken cancellationToken)
    {
        if (_dashboard is null || _scope is null || !CanLaunchOutsidePlan(route)
            || _dashboard.SelectOpenPracticeLaunch() is not { } selection)
            return;
        var launch = await _scope.ServiceProvider.GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, route, cancellationToken);
        if (launch is null)
        {
            Publish(() => _studyLaunchErrorKey = "Study_LaunchUnavailable");
            return;
        }
        await StartActivityAsync(launch, cancellationToken);
    }

    private async Task OpenGuidedQuizAsync(CancellationToken cancellationToken)
    {
        if (_dashboard is null || _scope is null)
            return;
        var selection = await _dashboard.SelectGuidedLaunchAsync(cancellationToken);
        if (selection is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        var launch = await _scope.ServiceProvider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(selection.UserId, selection.ResourceIds, selection.SkillId,
                selection.DueOnly, selection.FocusVocabularyIds, cancellationToken);
        if (launch is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        await StartQuizAsync(launch, cancellationToken);
    }

    private async Task OpenGuidedActivityAsync(string route, CancellationToken cancellationToken)
    {
        if (_dashboard is null || _scope is null)
            return;
        var selection = await _dashboard.SelectGuidedLaunchAsync(cancellationToken);
        if (selection is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        var launch = await _scope.ServiceProvider.GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, route, cancellationToken);
        if (launch is null)
        {
            MarkGuidedUnavailable();
            return;
        }
        await StartActivityAsync(launch, cancellationToken);
    }

    private void MarkGuidedUnavailable() => Publish(() => _studyLaunchErrorKey = "Study_GuidedUnavailable");
}
