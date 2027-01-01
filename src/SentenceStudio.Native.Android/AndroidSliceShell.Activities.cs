using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Registered learning activities (NativeActivityCatalog) launched from Today's
/// Plan cards and Choose My Own tiles. Each activity adds its route to
/// <see cref="RenderActivity"/> and <see cref="OpenActivityPresenterAsync"/>
/// and resolves its presenter from <see cref="ActivityServices"/> (one scope
/// per launch). Back always stops and saves the timer and returns to a
/// reloaded Dashboard, also while the activity is still loading.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private string? _activityRoute;

    /// <summary>The launch of the open activity, so Sam can name what it was opened with.</summary>
    private NativeActivityLaunch? _activityLaunch;
    private IServiceScope? _activityScope;

    /// <summary>The open threw: the page shows the shared error with Go Back (iOS ActivityOpenFailureView).</summary>
    private bool _activityOpenFailed;

    private void OpenPlanCard(string planItemId)
    {
        var card = Dashboard.Cards.IsDefaultOrEmpty ? null
            : Dashboard.Cards.FirstOrDefault(item => item.Id == planItemId);
        if (card?.Activity == PlanActivityType.VocabularyReview)
            OpenQuizCard(card);
        else if (card is not null && NativeActivityCatalog.IsImplemented(card.Activity))
            Execute(async cancellationToken =>
            {
                if (_scope is null || _dashboard is null)
                    return;
                // A refused card (the plan changed, its row or skill is gone) leaves the reloaded
                // plan on screen with the card named; the presenter's StateChanged draws it.
                var result = await _dashboard.LaunchActivityCardAsync(card,
                    _scope.ServiceProvider.GetRequiredService<NativeActivityLaunchService>(),
                    cancellationToken);
                if (result.Launch is not { } launch)
                    return;
                await StartActivityAsync(launch, cancellationToken,
                    planCard: card, launchOwner: result.LaunchOwner);
            });
    }

    private void OpenChooseOwnActivity(string route) => Execute(async cancellationToken =>
    {
        if (_dashboard is null || _scope is null
            || Dashboard.Mode != NativeDashboardMode.ChooseOwn
            || !NativeActivityCatalog.IsImplemented(route))
            return;
        // Same owned-selection re-validation as the quiz tile.
        var selection = await _dashboard.SelectChooseOwnQuizAsync(cancellationToken);
        if (selection is null)
            return;
        var launch = await _scope.ServiceProvider
            .GetRequiredService<NativeActivityLaunchService>()
            .FromChooseOwnAsync(selection, route, cancellationToken);
        if (launch is null)
        {
            ShowError(Localize("NativeDashboard_SelectionUnavailable"));
            return;
        }
        // The combination enters Recent on every client (StudyDayData).
        await _dashboard.RecordSelfStudyAsync(selection, cancellationToken);
        await StartActivityAsync(launch, cancellationToken);
    });

    /// <summary>Services for the open activity: one DI scope per launch, disposed in <see cref="ReleaseActivity"/>.</summary>
    private IServiceProvider? ActivityServices => _activityScope?.ServiceProvider;

    /// <param name="openMinimalPairsCreate">Library quick add: Minimal Pairs opens its create page.</param>
    /// <param name="planCard">The plan card it opens, whose page timer can still refuse it.</param>
    /// <param name="launchOwner">The owner <paramref name="planCard"/>'s launch was made for.</param>
    private Task StartActivityAsync(
        NativeActivityLaunch launch, CancellationToken cancellationToken,
        bool openMinimalPairsCreate = false, NativePlanCard? planCard = null,
        string? launchOwner = null)
    {
        ReleaseActivity();
        // Set after the release, which clears it.
        _minimalPairsOpenCreate = openMinimalPairsCreate;
        if (_host is null)
            return Task.CompletedTask;
        _activityStep = (planCard, launchOwner);
        // As on iOS: the activity's transient presenter and timer live in their
        // own scope, not in the shell scope until sign-out.
        var scope = _host.CreateScope();
        _activityScope = scope;
        Publish(() =>
        {
            BeginVisit(planCard);
            _activityRoute = launch.Route;
            _activityLaunch = launch;
            Destination = NativeDestination.Activity;
        });
        // The presenter opens outside Execute's Busy gate, so Back (in-page and
        // system) stays enabled and stops the activity at once while it loads.
        _ = OpenActivityOutsideBusyAsync(launch, scope, planCard, launchOwner);
        return Task.CompletedTask;
    }

    private async Task OpenActivityOutsideBusyAsync(NativeActivityLaunch launch, IServiceScope scope,
        NativePlanCard? planCard, string? launchOwner)
    {
        try
        {
            if (planCard is not null && launchOwner is not null && _dashboard is { } dashboard)
                // A plan card the page's timer refuses (its row changed after the launch was
                // made) goes back to the reloaded plan with the notice, not a blocked page.
                await dashboard.OpenActivityCardPageAsync(planCard, launchOwner,
                    token => OpenActivityPresenterAsync(launch, token),
                    scope.ServiceProvider.GetRequiredService<NativeActivityLaunchOutcome>(),
                    () => ReferenceEquals(_activityScope, scope),
                    () =>
                    {
                        ReleaseActivity();
                        Publish(() => Destination = NativeDestination.Dashboard);
                    }, _lifetime.Token);
            else
                await OpenActivityPresenterAsync(launch, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (!ReferenceEquals(_activityScope, scope))
        {
            // Back released this activity while it was opening.
            AndroidShellLog.ReleasedActivityOpenEnded(ShellLog, ex);
        }
        catch (Exception ex)
        {
            AndroidShellLog.ActivityOpenFailed(ShellLog, ex);
            Publish(() =>
            {
                if (ReferenceEquals(_activityScope, scope))
                    _activityOpenFailed = true;
            });
        }
    }

    /// <summary>One case per implemented route.</summary>
    private async Task OpenActivityPresenterAsync(
        NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        switch (launch.Route)
        {
            case NativeActivityCatalog.VocabularyMatching:
                await OpenMatchingAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Cloze:
                await OpenClozeAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Translation:
                await OpenTranslationAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.NumberDrill:
                await OpenNumberDrillAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Writing:
                await OpenWritingAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Reading:
                await OpenReadingAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Shadowing:
                await OpenShadowingAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.HowDoYouSay:
                await OpenHowDoYouSayAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.WordAssociation:
                await OpenWordAssociationAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Conversation:
                await OpenConversationAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Diary:
                await OpenDiaryAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.VideoWatching:
                await OpenVideoWatchingAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.FlashcardPreview:
                await OpenFlashcardsAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.Scene:
                await OpenSceneAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.MinimalPairs:
                await OpenMinimalPairsAsync(launch, cancellationToken);
                break;
            case NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation:
                await OpenDailyReviewAsync(launch, cancellationToken);
                break;
        }
    }

    private ComposableNode RenderActivity(AndroidVisualPalette palette) => _activityOpenFailed
        ? RenderActivityOpenFailure(palette)
        : MaterialFor(_activityScope) is { } material
        ? RenderMaterial(material, ScreenHeader(Localize(ActivityTitleKey(_activityRoute)), palette, back: true, backAutomationId: MaterialKey + ".back"), palette)
        : _activityRoute switch
    {
        NativeActivityCatalog.VocabularyMatching => RenderMatching(palette),
        NativeActivityCatalog.Cloze => RenderCloze(palette),
        NativeActivityCatalog.Translation => RenderTranslation(palette),
        NativeActivityCatalog.NumberDrill => RenderNumberDrill(palette),
        NativeActivityCatalog.Writing => RenderWriting(palette),
        NativeActivityCatalog.Reading => RenderReading(palette),
        NativeActivityCatalog.Shadowing => RenderShadowing(palette),
        NativeActivityCatalog.HowDoYouSay => RenderHowDoYouSay(palette),
        NativeActivityCatalog.WordAssociation => RenderWordAssociation(palette),
        NativeActivityCatalog.Conversation => RenderConversation(palette),
        NativeActivityCatalog.Diary => RenderDiary(palette),
        NativeActivityCatalog.VideoWatching => RenderVideoWatching(palette),
        NativeActivityCatalog.FlashcardPreview => RenderFlashcards(palette),
        NativeActivityCatalog.Scene => RenderScene(palette),
        NativeActivityCatalog.MinimalPairs => RenderMinimalPairs(palette),
        NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation => RenderDailyReview(palette),
        _ => Body(Localize(NativeMatchingText.Unavailable), palette),
    };

    /// <summary>
    /// iOS ActivityOpenFailureView: the open threw, so the page says so under the activity's
    /// title and offers Go Back, which stops the activity and returns to a reloaded Study.
    /// </summary>
    private ComposableNode RenderActivityOpenFailure(AndroidVisualPalette palette) => new Column
    {
        Modifier.FillMaxSize().TestTag("native.activity.open-failed.page"),
        ScreenHeader(Localize(ActivityTitleKey(_activityRoute)), palette,
            back: true, backAutomationId: "native.activity.open-failed.header-back"),
        new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().Weight(1f)
                .Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 16)
                .TestTag("native.activity.open-failed"),
            StatusAlert(Localize(NativeText.UnexpectedError), palette, error: true,
                automationId: "native.activity.open-failed.message"),
            Action(Localize("Common_GoBack"), "native.activity.open-failed.back",
                ExitActivity, !Busy.Value, primary: false),
        },
    };

    /// <summary>The title each activity page shows (iOS IActivityPage.TitleKey).</summary>
    private static string ActivityTitleKey(string? route) => route switch
    {
        NativeActivityCatalog.VocabularyMatching => NativeMatchingText.Title,
        NativeActivityCatalog.Cloze => NativeClozeText.Title,
        NativeActivityCatalog.Translation => NativeTranslationText.Title,
        NativeActivityCatalog.NumberDrill => NativeNumberDrillText.Title,
        NativeActivityCatalog.Writing => NativeWritingText.Title,
        NativeActivityCatalog.Reading => NativeReadingText.Title,
        NativeActivityCatalog.Shadowing => NativeShadowingText.Title,
        NativeActivityCatalog.HowDoYouSay => NativeHowDoYouSayText.Title,
        NativeActivityCatalog.WordAssociation => NativeWordAssociationText.Title,
        NativeActivityCatalog.Conversation => NativeConversationText.Title,
        NativeActivityCatalog.Diary => NativeDiaryText.Title,
        NativeActivityCatalog.VideoWatching => NativeVideoWatchingText.Title,
        NativeActivityCatalog.FlashcardPreview => NativeFlashcardText.Title,
        NativeActivityCatalog.Scene => NativeSceneText.Title,
        NativeActivityCatalog.MinimalPairs => NativeMinimalPairsText.Title,
        NativeActivityCatalog.DailyReview => "Activity_DailyReview",
        NativeActivityCatalog.Conjugation => "Activity_Conjugation",
        _ => NativeMatchingText.Unavailable,
    };

    private void ExitActivity()
    {
        // Diary editor/viewer Back returns to the Diary list (source /diary); a page that
        // failed to open has no inner page to step back through.
        if (!_activityOpenFailed && _activityRoute == NativeActivityCatalog.Diary && DiaryBack())
            return;
        // Minimal Pairs create/session Back returns to the pair list (source /minimal-pairs).
        if (!_activityOpenFailed && _activityRoute == NativeActivityCatalog.MinimalPairs
            && MinimalPairsBack())
            return;
        ExitActivityToDashboard();
    }

    /// <param name="thenPlanStep">The plan card opened once Study is read again; null stays on Study.</param>
    private void ExitActivityToDashboard(string? thenPlanStep = null) => Execute(async cancellationToken =>
    {
        try
        {
            await ExitActivityPresenterAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException
            || !_lifetime.IsCancellationRequested)
        {
            // As iOS: the page is released either way and Study still reloads.
            AndroidShellLog.ActivityExitFailed(ShellLog, ex);
        }
        ReleaseActivity();
        Publish(() => Destination = NativeDestination.Dashboard);
        await ReturnToStudyAsync(cancellationToken);
        if (thenPlanStep is not null)
            // After the plan that was just read is on screen.
            Post(() => OpenPlanCard(thenPlanStep));
    });

    private async Task ExitActivityPresenterAsync(CancellationToken cancellationToken)
    {
        switch (_activityRoute)
        {
            case NativeActivityCatalog.VocabularyMatching:
                await ExitMatchingAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Cloze:
                await ExitClozeAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Translation:
                await ExitTranslationAsync(cancellationToken);
                break;
            case NativeActivityCatalog.NumberDrill:
                await ExitNumberDrillAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Writing:
                await ExitWritingAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Reading:
                await ExitReadingAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Shadowing:
                await ExitShadowingAsync(cancellationToken);
                break;
            case NativeActivityCatalog.HowDoYouSay:
                await ExitHowDoYouSayAsync(cancellationToken);
                break;
            case NativeActivityCatalog.WordAssociation:
                await ExitWordAssociationAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Conversation:
                await ExitConversationAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Diary:
                await ExitDiaryAsync(cancellationToken);
                break;
            case NativeActivityCatalog.VideoWatching:
                await ExitVideoWatchingAsync(cancellationToken);
                break;
            case NativeActivityCatalog.FlashcardPreview:
                await ExitFlashcardsAsync(cancellationToken);
                break;
            case NativeActivityCatalog.Scene:
                await ExitSceneAsync(cancellationToken);
                break;
            case NativeActivityCatalog.MinimalPairs:
                await ExitMinimalPairsAsync(cancellationToken);
                break;
            case NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation:
                await ExitDailyReviewAsync(cancellationToken);
                break;
        }
    }

    private void ReleaseActivity()
    {
        ReleaseMatching();
        ReleaseCloze();
        ReleaseTranslation();
        ReleaseNumberDrill();
        ReleaseWriting();
        ReleaseReading();
        ReleaseShadowing();
        ReleaseHowDoYouSay();
        ReleaseWordAssociation();
        ReleaseConversation();
        ReleaseDiary();
        ReleaseVideoWatching();
        ReleaseFlashcards();
        ReleaseScene();
        ReleaseMinimalPairs();
        ReleaseDailyReview();
        _activityScope?.Dispose();
        _activityScope = null;
        _activityRoute = null;
        _activityLaunch = null;
        _activityStep = default;
        _activityOpenFailed = false;
        ResetActivityToast();
    }
}
