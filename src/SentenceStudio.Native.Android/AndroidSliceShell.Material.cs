using System.Collections.Immutable;
using AndroidX.Compose;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Native;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// An activity that has nothing to work with (iOS AppController.Material): the learner brings it in there, and the activity goes on with it.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    /// <summary>An empty page and what is typed on it. It is kept here, so a fold or a turn of the phone keeps the text.</summary>
    /// <param name="shown">The visit it belongs to: the picker, the quiz's launch, or the activity's scope.</param>
    private sealed class EmptyPage(object shown, string route)
    {
        internal object Shown { get; } = shown;
        internal string Route { get; } = route;

        /// <summary>What can be added; null when it is empty for another reason, or while that is not known.</summary>
        internal MaterialAdding? Adding { get; set; }
        internal bool IsKnown { get; set; }

        /// <summary>It was added, and the activity is being opened with it.</summary>
        internal bool GoesOn { get; set; }
        internal string? ErrorKey { get; set; }
        internal int Failures { get; set; }

        internal MutableState<TextFieldValue> Written { get; } = new(ComposeExtensions.NewTextFieldValue(string.Empty));
        internal MutableState<TextFieldValue> Link { get; } = new(ComposeExtensions.NewTextFieldValue(string.Empty));
        internal ComposeScrollState Scroll { get; } = new();

        /// <summary>The part with the field that has the keyboard; none below zero.</summary>
        internal MutableState<int> Field { get; } = new(-1);

        internal bool IsOffered => !IsKnown || Adding is not null;
    }

    private EmptyPage? _emptyPage;

    /// <summary>The page something is being added for, also after it was left.</summary>
    private EmptyPage? _addingFor;

    /// <summary>The plan card the open activity came from, and the owner its launch was made for.</summary>
    private (NativePlanCard? Card, string? Owner) _activityStep;

    private bool IsAddingMaterial => _addingFor is not null || _emptyPage is { GoesOn: true };

    private void ResetMaterial() => (_emptyPage, _addingFor) = (null, null);

    /// <summary>The page to draw in the place of <paramref name="shown"/>'s; null when that one says why it is empty, or is not empty.</summary>
    private EmptyPage? MaterialFor(object? shown) => _emptyPage is { IsOffered: true } page && ReferenceEquals(page.Shown, shown) ? page : null;

    /// <summary>What is empty on the screen now. The presenters' own state: what is drawn can still be the last visit's.</summary>
    private (object Shown, string Route)? EmptyNow() => Destination switch
    {
        NativeDestination.Dashboard or NativeDestination.TodaysPlan when _resourcePicker is { Offered.IsEmpty: true } picker => (picker, picker.Route),
        NativeDestination.VocabularyQuiz when Quiz.Phase == NativePhase.Empty && _quizLaunch is { } quiz => (quiz, NativeStudyBoard.QuizRoute),
        NativeDestination.Activity when !_activityOpenFailed && _activityScope is { } scope && _activityRoute is { } route && IsActivityEmpty(route) => (scope, route),
        _ => null,
    };

    private bool IsActivityEmpty(string route) => NativePhase.Empty == route switch
    {
        NativeActivityCatalog.VocabularyMatching => _matching?.State.Phase,
        NativeActivityCatalog.Cloze => _cloze?.State.Phase,
        NativeActivityCatalog.Translation => _translation?.State.Phase,
        NativeActivityCatalog.Writing => _writing?.State.Phase,
        NativeActivityCatalog.WordAssociation => _wordAssociation?.State.Phase,
        NativeActivityCatalog.Shadowing => _shadowing?.State.Phase,
        NativeActivityCatalog.DailyReview or NativeActivityCatalog.Conjugation => _dailyReview?.State.Phase,
        NativeActivityCatalog.MinimalPairs when _minimalPairs?.State is { Phase: NativePhase.Ready, Page: NativeMinimalPairsPage.List, List.IsEmpty: true } => NativePhase.Empty,
        _ => null,
    };

    /// <summary>Runs with each publish: an empty page that came is asked what can be added for it, and one that went is forgotten.</summary>
    private void FollowEmptyPage()
    {
        if (EmptyNow() is not { } now)
        {
            _emptyPage = null;
            return;
        }
        if (ReferenceEquals(_emptyPage?.Shown, now.Shown))
            return;
        var page = _emptyPage = new(now.Shown, now.Route);
        if (_scope is null || _preview || MoreOwner() is not { } owner)
        {
            page.IsKnown = true;
            return;
        }
        var provider = _scope.ServiceProvider;
        ReadAsync().Observe(error =>
        {
            ShellLog.LogError(error, "What an empty activity needs could not be read.");
            Publish(() => page.IsKnown = true);
        });

        async Task ReadAsync()
        {
            var found = await Task.Run(async () =>
            {
                var profile = await provider.GetRequiredService<IUserProfileStore>().GetByIdAsync(owner);
                return await MaterialAdding.OpenAsync(provider.GetRequiredService<IActivityMaterialSource>(), provider.GetRequiredService<IStartStore>(),
                    provider.GetService<IStarterWordWriter>(), owner, page.Route, profile?.NativeLanguage, Localize,
                    provider.GetRequiredService<ILogger<MaterialAdding>>(), _lifetime.Token);
            });
            Publish(() => (page.Adding, page.IsKnown) = (Auth.UserId == owner ? found : null, true));
        }
    }

    private void PickMaterialLevel(EmptyPage page, int level) => Publish(() =>
    {
        if (!IsAddingMaterial)
            page.Adding?.Levels?.Pick(level);
    });

    /// <summary>Adds it beside the shell's commands, so Back stays there; then the activity opens again with what was made, if its page is still there.</summary>
    private void AddMaterial(Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add) => Publish(() =>
    {
        if (IsAddingMaterial || _emptyPage is not { Adding: { } adding } page || MoreOwner() is null)
            return;
        (adding.Written, adding.Link) = (page.Written.Value.Text ?? string.Empty, page.Link.Value.Text ?? string.Empty);
        (_addingFor, page.ErrorKey) = (page, null);
        AddAsync().Observe(error => ShellLog.LogError(error, "An activity could not go on with what was added for it."));

        async Task AddAsync()
        {
            IReadOnlyList<string>? made = null;
            var failed = "Material_Failed";
            try
            {
                made = await Task.Run(() => add(adding, _lifetime.Token));
                failed = adding.ErrorKey ?? failed;
            }
            catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
            {
                // A request that took too long.
                ShellLog.LogWarning("What an activity needs was not added in time.");
            }
            finally
            {
                Post(() => EndAdding(page, adding.Material, made is { Count: > 0 } ? [.. made] : [], failed));
            }
        }
    });

    private void EndAdding(EmptyPage page, ActivityMaterial material, ImmutableArray<string> made, string failed)
    {
        // Another account is signed in.
        if (!ReferenceEquals(_addingFor, page))
            return;
        // The same kind of page opened again after this one was left waits for it, too.
        var open = _emptyPage is { } now && MaterialAdding.Needs(now.Route) == material ? now : null;
        Publish(() =>
        {
            _addingFor = null;
            if (made.IsEmpty)
                ((open ?? page).ErrorKey, (open ?? page).Failures) = (failed, (open ?? page).Failures + 1);
            else if (open is not null)
                open.GoesOn = true;
        });
        if (made.IsEmpty)
            return;
        _studyReloadPending = true;
        RefreshLibrary();
        _resources?.OnWordsAddedElsewhere();
        if (_vocabulary is { } vocabulary)
            RunMoreOnUi(vocabulary.ReloadAsync);
        if (open is not null)
            GoOnWith(open, made);
        else if (_tab == ShellTab.Study && AndroidStudyReloadPolicy.IsStudyPage(Destination))
        {
            _studyReloadPending = false;
            ReloadDashboardAfterResources();
        }
    }

    private void GoOnWith(EmptyPage page, ImmutableArray<string> made)
    {
        if (page.Shown is ResourcePick)
        {
            PickResource(made[0]);
            return;
        }
        Execute(async cancellationToken =>
        {
            try
            {
                if (page.Shown is NativeQuizLaunch quiz)
                    await QuizAgainAsync(quiz, made, cancellationToken);
                else
                    await ActivityAgainAsync(page.Shown, made, cancellationToken);
            }
            finally
            {
                Publish(() => page.GoesOn = false);
            }
        });
    }

    private async Task QuizAgainAsync(NativeQuizLaunch quiz, ImmutableArray<string> made, CancellationToken cancellationToken)
    {
        bool IsThere() => ReferenceEquals(_emptyPage?.Shown, quiz);
        if (_scope is null || !IsThere())
            return;
        // A plan step keeps its own launch.
        var again = quiz.PlanItemId.Length > 0 ? quiz : await _scope.ServiceProvider.GetRequiredService<NativeQuizLaunchService>()
            .CreateChooseOwnAsync(quiz.UserId, made, quiz.SkillId, cancellationToken: cancellationToken);
        if (!IsThere())
            return;
        if (again is null)
            ShowError(Localize("NativeDashboard_SelectionUnavailable"));
        else
            await ApplyQuizStateAsync(await OpenQuizPageAsync(again, cancellationToken), cancellationToken);
    }

    private async Task ActivityAgainAsync(object shown, ImmutableArray<string> made, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(_activityScope, shown) || _activityLaunch is not { } launch)
            return;
        var (card, owner) = _activityStep;
        await ExitActivityPresenterAsync(cancellationToken);
        if (ReferenceEquals(_activityScope, shown))
            await StartActivityAsync(AndroidMaterialRules.Again(launch, made), cancellationToken, planCard: card, launchOwner: owner);
    }
}
