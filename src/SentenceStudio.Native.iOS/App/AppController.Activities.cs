using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.iOS.App;

/// <summary>One learning activity page on the Next runtime, driven by its shared presenter.</summary>
internal interface IActivityPage : IDisposable
{
    string TitleKey { get; }
    Component Component { get; }

    /// <summary>It has no words to work with, or none it can use.</summary>
    bool IsEmpty => false;

    Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken);
    Task ExitAsync(CancellationToken cancellationToken);
}

/// <summary>An activity with sound or a recording to stop when the app leaves the screen.</summary>
internal interface IActivitySuspends
{
    void Suspend();
}

/// <summary>An activity with a second page on the Study stack (source HasChildPage/OnChildPopped).</summary>
internal interface IActivityWithChildPage
{
    /// <summary>The child page, or null when the activity shows only its own page.</summary>
    Element? ChildPage(string hostId);

    /// <summary>The child page left the stack (Back or the swipe).</summary>
    void OnChildPopped();

    /// <summary>Renders the mounted child page; the activity render does not reach its component.</summary>
    void RenderChildPage(string reason);
}

/// <summary>What an activity page gets from the controller: its scope services and the way back.</summary>
internal sealed record ActivityHost(
    IServiceProvider Services,
    Action Publish,
    Action Exit,
    ILogger? Logger,
    CancellationToken Lifetime,
    Func<AppStyle> Style,
    Func<bool> HingePartlyOpen,
    Func<NativePlanCard?> NextStep,
    Action<NativePlanCard> OpenNextStep);

internal static class ActivityPages
{
    internal static bool Supports(PlanActivityType type) =>
        NativeActivityCatalog.ForPlanType(type)?.Route is { } route && SupportsRoute(route);

    internal static bool SupportsRoute(string route) =>
        route is NativeActivityCatalog.Reading or NativeActivityCatalog.Shadowing
            or NativeActivityCatalog.Scene or NativeActivityCatalog.VideoWatching
            or NativeActivityCatalog.VocabularyMatching or NativeActivityCatalog.Cloze
            or NativeActivityCatalog.Translation or NativeActivityCatalog.NumberDrill
            or NativeActivityCatalog.Writing or NativeActivityCatalog.HowDoYouSay
            or NativeActivityCatalog.WordAssociation or NativeActivityCatalog.Conversation
            or NativeActivityCatalog.Diary or NativeActivityCatalog.FlashcardPreview
            or NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation
            // Minimal Pairs opens the shared pair list on the Study stack (OpenStudyPairs).
            or NativeActivityCatalog.MinimalPairs;

    internal static IActivityPage? Create(string route, ActivityHost host) => route switch
    {
        NativeActivityCatalog.Reading => new ReadingComponent(host),
        NativeActivityCatalog.Shadowing => new ShadowingComponent(host),
        NativeActivityCatalog.Scene => new SceneComponent(host),
        NativeActivityCatalog.VideoWatching => new VideoWatchingComponent(host),
        NativeActivityCatalog.VocabularyMatching => new VocabularyMatchingComponent(host),
        NativeActivityCatalog.Cloze => new ClozeComponent(host),
        NativeActivityCatalog.Translation => new TranslationComponent(host),
        NativeActivityCatalog.NumberDrill => new NumberDrillComponent(host),
        NativeActivityCatalog.Writing => new WritingComponent(host),
        NativeActivityCatalog.HowDoYouSay => new HowDoYouSayComponent(host),
        NativeActivityCatalog.WordAssociation => new WordAssociationComponent(host),
        NativeActivityCatalog.Conversation => new ConversationComponent(host),
        NativeActivityCatalog.Diary => new DiaryComponent(host),
        NativeActivityCatalog.FlashcardPreview => new FlashcardComponent(host),
        NativeActivityCatalog.DailyReview => new DailyReviewComponent(host, conjugation: false),
        NativeActivityCatalog.Conjugation => new DailyReviewComponent(host, conjugation: true),
        _ => null,
    };
}

// Source ApplicationController.Activities: a plan card opens one activity page on the Study
// stack. Exit always stops and saves the activity and returns to a refreshed Study page.
internal sealed partial class AppController
{
    private IActivityPage? _activity;
    private IServiceScope? _activityScope;
    private bool _activityOpenFailed;
    private bool _activityPopPending;
    private int _activitySequence;
    private string? _activityRoute;
    private NativeActivityLaunch? _activityLaunch;

    internal bool IsActivityOpen => _activity is not null;

    /// <summary>The page left the stack and its exit has not finished yet.</summary>
    internal bool IsActivityPopPending => IsActivityOpen && _activityPopPending;

    internal IActivityPage? Activity => _activity;

    internal string ActivityRoute => _activityRoute ?? string.Empty;

    /// <summary>The open threw, so the page shows the shared error with Go Back.</summary>
    internal bool HasActivityOpenFailed => IsActivityOpen && _activityOpenFailed;

    /// <summary>A new id for each activity, so a new page never reuses the old page's nodes.</summary>
    internal string ActivityHostId => $"native.activity.host.{_activitySequence}";

    private async Task OpenActivityCardAsync(NativePlanCard card)
    {
        if (_services is null || _dashboard is null)
            return;
        var result = await _dashboard.LaunchActivityCardAsync(
            card, _services.Provider.GetRequiredService<NativeActivityLaunchService>(), _lifetime.Token);
        if (result.Recovered is { } recovered)
        {
            Dashboard = recovered;
            return;
        }
        StartActivity(result.Launch!, card, result.LaunchOwner);
    }

    private void StartActivity(
        NativeActivityLaunch launch, NativePlanCard? card = null, string? launchOwner = null)
    {
        if (_services is null)
            return;
        if (launch.Route == NativeActivityCatalog.MinimalPairs)
        {
            OpenStudyPairs(launch);
            return;
        }
        ReleaseActivity();
        // One DI scope per activity page, disposed with it.
        _activityScope = _services.Provider.CreateScope();
        _activity = ActivityPages.Create(launch.Route, new ActivityHost(
            _activityScope.ServiceProvider, PublishActivity, ExitActivity, _logger, _lifetime.Token, () => Style,
            () => IsHingePartlyOpen, NextPlanStep, OpenNextPlanStep));
        if (_activity is null)
        {
            ReleaseActivity();
            return;
        }
        BeginVisit(card);
        (_activityRoute, _activityLaunch) = (launch.Route, launch);
        _activitySequence++;
        _logger?.LogInformation("NEXT_ACTIVITY {Route} opening.", launch.Route);
        Publish();
        // Outside the busy gate, so Back stays available while the content (often AI) loads.
        _ = OpenActivityOutsideBusyAsync(_activity, launch, card, launchOwner);
    }

    private string? _nextStep;

    /// <summary>The first step of today's plan still to do besides the one on screen; null with no plan or nothing left.</summary>
    private NativePlanCard? NextPlanStep() => Dashboard.Cards.IsDefaultOrEmpty ? null : Dashboard.Cards.FirstOrDefault(card =>
        !card.IsExtra && !card.IsCompleted && NativeActivityCatalog.ForPlanType(card.Activity)?.Route != _activityRoute);

    /// <summary>Leaves the activity as Back does, and opens the step once its minutes are saved and the plan is read again.</summary>
    private void OpenNextPlanStep(NativePlanCard card)
    {
        _nextStep = card.Id;
        ExitActivity();
    }

    private void OpenNextStepIfPending()
    {
        if (_nextStep is not { } id || IsBusy || IsActivityOpen)
            return;
        _nextStep = null;
        OpenPlanCard(id);
    }

    private void PublishActivity()
    {
        if (_activity is IActivityPractice practice)
            NotePractice(practice.HasPracticed, practice.IsRoundOver);
        Publish();
    }

    private async Task OpenActivityOutsideBusyAsync(
        IActivityPage screen, NativeActivityLaunch launch, NativePlanCard? card, string? launchOwner)
    {
        try
        {
            if (card is not null && launchOwner is not null && _dashboard is not null
                && _activityScope is { } scope)
            {
                // A plan card the page's timer refuses (its row changed after the launch was
                // made) goes back to the reloaded plan with the notice, not a blocked page.
                var recovered = await _dashboard.OpenActivityCardPageAsync(
                    card, launchOwner, token => screen.OpenAsync(launch, token),
                    scope.ServiceProvider.GetRequiredService<NativeActivityLaunchOutcome>(),
                    () => ReferenceEquals(_activity, screen),
                    () =>
                    {
                        ReleaseActivity();
                        Publish();
                    }, _lifetime.Token);
                if (recovered is not null)
                {
                    Dashboard = recovered;
                    return;
                }
            }
            else
            {
                await screen.OpenAsync(launch, _lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_disposed || _lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (!ReferenceEquals(_activity, screen))
        {
            _logger?.LogInformation("A released activity's open ended with {Failure}.", ex.GetType().Name);
            return;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Next activity open failed.");
            _activityOpenFailed = true;
        }
        if (ReferenceEquals(_activity, screen) && !_disposed)
            Publish();
    }

    /// <summary>
    /// Go Back and Back on every activity page. Run drops an action while another is busy
    /// (the card tap's tail), so a Go Back tapped then did nothing; the exit is kept as a pending
    /// pop instead, as for the swipe, and runs when the busy action ends.
    /// </summary>
    internal void ExitActivity()
    {
        if (IsBusy && IsActivityOpen)
            LeaveActivity();
        else
            Run(ExitActivityAsync);
    }

    private async Task ExitActivityAsync()
    {
        if (_activity is not { } screen)
            return;
        _logger?.LogInformation("NEXT_ACTIVITY {Title} exit requested.", screen.TitleKey);
        try
        {
            await screen.ExitAsync(_lifetime.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !_lifetime.IsCancellationRequested)
        {
            // The page is released either way; Study still refreshes.
            _logger?.LogError(ex, "Next activity {Title} exit failed.", screen.TitleKey);
        }
        finally
        {
            ReleaseActivity();
        }
        await ReturnToDashboardAsync();
    }

    /// <summary>The activity page left the stack (Back or the swipe).</summary>
    internal void LeaveActivity()
    {
        if (!IsActivityOpen || _activityPopPending)
            return;
        _activityPopPending = true;
        Publish();
        if (!IsBusy)
            HandlePoppedActivity();
    }

    private void LeaveActivityIfPending()
    {
        if (IsActivityPopPending && !IsBusy)
            HandlePoppedActivity();
    }

    private void HandlePoppedActivity() => Run(async () =>
    {
        try
        {
            await ExitActivityAsync();
        }
        finally
        {
            _activityPopPending = false;
        }
    });

    private void ReleaseActivity()
    {
        _activity?.Dispose();
        _activity = null;
        _activityOpenFailed = false;
        _activityScope?.Dispose();
        _activityScope = null;
        _activityPopPending = false;
    }
}
