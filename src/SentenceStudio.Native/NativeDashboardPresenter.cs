using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

public sealed partial class NativeDashboardPresenter(
    NativePlanLeaseFactory plans,
    DeviceUserScopeProvider userScope,
    IPreferencesService preferences,
    INativeSyncReadiness sync,
    INativePlanCreation creation,
    IActivitySessionService sessions,
    NativePendingWrites pendingWrites,
    IVocabularyProgressStore vocabulary,
    ILearningResourceStore resources,
    ISkillProfileStore skills,
    INativeStudyQueries queries,
    ILogger<NativeDashboardPresenter> logger,
    NativeStudyReview? review = null)
{
    private const string ModeKeyPrefix = "DashboardMode:";
    private NativeDashboardState _state = new(NativePhase.Idle);
    private string? _stateOwner;
    private string? _modeOwner;
    private NativeDashboardMode _mode = NativeDashboardMode.TodaysPlan;
    private ImmutableArray<NativeNumberContextStat> _numberContexts = [];
    private string? _numberErrorKey;
    private bool _numbersApplicable;
    private VocabProgressSummary? _vocabSummary;
    private string? _vocabErrorKey;
    private string? _profileName;
    private string? _targetLanguage;
    private ImmutableArray<string> _studyLanguages = [];
    private ImmutableArray<string> _addableLanguages = [];
    private NativeChooseOwnState? _chooseOwn;
    private long _chooseOwnGeneration;
    private DateOnly? _localDate;
    private string? _resourceStatsErrorKey;
    private ImmutableDictionary<string, ResourceWordStats> _resourceStats =
        ImmutableDictionary<string, ResourceWordStats>.Empty.WithComparers(StringComparer.Ordinal);

    /// <summary>
    /// True for a head whose Study screen shows Guided and Self study together (the iOS Study
    /// redesign): the plan and the Self study choices are read in either focus, Self
    /// study is kept only for the day it was chosen, and per-resource word counts are read. False
    /// (the default) keeps the two-mode dashboard a head still draws (Android) as it was.
    /// </summary>
    public bool ShowsBothFocuses { get; set; }

    private long _statsGeneration;

    public NativeDashboardState State =>
        _stateOwner is not null
        && (!TryCurrentUser(out var active) || active != _stateOwner)
            ? new(NativePhase.Blocked, ErrorKey: NativeText.PlanError)
            : _state;

    public event Action<NativeDashboardState>? StateChanged;

    public NativeDashboardState SetMode(NativeDashboardMode mode)
    {
        if (!TryCurrentUser(out var owner))
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        EnsureMode(owner);
        _mode = mode;
        if (ShowsBothFocuses)
        {
            // Self study is kept for the learner's local day it was chosen: the plan's day, read
            // now (not a day remembered from an earlier load or owner); each new day opens on Guided.
            using var lease = plans.ForOwner(owner);
            _localDate = lease.LocalDate;
            preferences.Set(ModeKeyPrefix + owner, NativeStudyBoard.FocusValue(mode, lease.LocalDate));
        }
        else
            preferences.Set(ModeKeyPrefix + owner,
                mode == NativeDashboardMode.TodaysPlan ? "TodaysPlan" : "ChooseOwn");
        return SetState(_state with { Mode = mode }, owner);
    }

    public Task<NativeDashboardState> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(generateIfMissing: true, synchronize: false, cancellationToken);

    /// <summary>
    /// The learner asks for a plan. A plan with no steps this build can show gets this build's
    /// steps; only opening the page leaves it as it is.
    /// </summary>
    public Task<NativeDashboardState> GenerateAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(generateIfMissing: true, synchronize: false, cancellationToken, generateIfEmpty: true);

    public Task<NativeDashboardState> RefreshAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(generateIfMissing: true, synchronize: true, cancellationToken,
            keepLoadedBoard: true);

    /// <summary>
    /// Comes back to Study from an activity or the quiz: the same local read as
    /// <see cref="LoadAsync"/> (no sync), but the board this owner already has loaded stays on
    /// screen until the new read replaces it.
    /// </summary>
    public Task<NativeDashboardState> ReturnAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(generateIfMissing: true, synchronize: false, cancellationToken,
            keepLoadedBoard: true);

    /// <summary>
    /// Comes back to a new learner's start view after the Library was used: the board replaces it when there is now
    /// something to study. Until then, also offline, it stays as it is and nothing is loaded.
    /// </summary>
    public async Task<NativeDashboardState> LeaveStartAsync(CancellationToken cancellationToken = default)
    {
        if (!TryCurrentUser(out var owner) || _stateOwner != owner || !_state.IsNewUser)
            return State;
        using (var lease = plans.ForOwner(owner))
        {
            var scope = new NativeStudyScope(lease);
            // The rules by which a load shows the start view, or waits for the first sync.
            var presence = await queries.GetResourcePresenceAsync(scope, owner, cancellationToken);
            if (!presence.Any && pendingWrites.IsPending(owner)
                || !presence.Own && !await queries.HasVocabularyWordsAsync(scope, owner, cancellationToken)
                || await queries.GetTargetLanguageAsync(scope, owner, cancellationToken) is { } studied
                && !await queries.HasStudyContentAsync(scope, owner, studied, cancellationToken))
                return State;
        }
        // Not ReturnAsync: the start view would keep its buttons while the plan is read.
        return await LoadAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the Vocabulary counts again and nothing else (no plan, no sync): the learner comes
    /// back to Study after changing word statuses, deleting or adding words elsewhere in the
    /// app ("the counts on the dashboard aren't updating"). While a full
    /// load is running it does nothing, since that load reads the counts itself.
    /// </summary>
    public async Task<NativeDashboardState> RefreshVocabularyAsync(CancellationToken cancellationToken = default)
    {
        if (!TryCurrentUser(out var owner) || _stateOwner != owner
            || _state.Phase is NativePhase.Loading or NativePhase.Blocked)
            return State;
        VocabProgressSummary summary;
        try
        {
            summary = await LoadVocabSummaryAsync(owner, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The counts on screen are older, not wrong: one failed read does not take them away.
            logger.LogWarning(ex, "Study's word counts could not be read again.");
            return State;
        }
        if (!TryCurrentUser(out var current) || current != owner || _stateOwner != owner
            || _state.Phase is NativePhase.Loading or NativePhase.Blocked)
            return State;
        (_vocabSummary, _vocabErrorKey) = (summary, null);
        return SetState(_state with { VocabSummary = summary }, owner);
    }

    /// <summary>
    /// First Dashboard load after sign-in or restore: load from local data, then,
    /// if sync is still unconfirmed on a loaded Dashboard (a plan or Choose My
    /// Own with no plan), synchronize once so the pending caption reflects the
    /// real outcome instead of the initial assumption.
    /// </summary>
    public async Task<NativeDashboardState> LoadAfterSignInAsync(CancellationToken cancellationToken = default)
    {
        var state = await LoadAsync(cancellationToken);
        return NeedsSyncConfirmation(state) ? await RefreshAsync(cancellationToken) : state;
    }

    /// <summary>
    /// An action on this presenter failed with something it did not handle, and the head caught
    /// it. The presenter's own state becomes that failure too (not only the head's copy), so a
    /// later read cannot bring back the load that was in progress: the statistics already read
    /// stay, nothing is left loading, and Retry starts from a known state.
    /// </summary>
    public NativeDashboardState ReportFailure(string errorKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorKey);
        if (!TryCurrentUser(out var owner))
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
        return SetState(new(NativePhase.Error, ErrorKey: errorKey,
            HasPendingSync: pendingWrites.IsPending(owner)), owner);
    }

    /// <summary>
    /// The owner's pending writes changed (a sync confirmed them, or a write queued more): the
    /// state's pending caption follows, without reloading Study. Android shows that caption
    /// whenever <see cref="NativeDashboardState.HasPendingSync"/> is set, so a load taken while a
    /// write waited would otherwise keep "Sync is pending" after the sync that confirmed it.
    /// </summary>
    public NativeDashboardState RefreshPendingSync()
    {
        if (!TryCurrentUser(out var owner) || _stateOwner != owner
            || _state.Phase is NativePhase.Loading or NativePhase.Blocked)
            return State;
        var pending = pendingWrites.IsPending(owner);
        return _state.HasPendingSync == pending ? State : SetState(_state with { HasPendingSync = pending }, owner);
    }

    internal static bool NeedsSyncConfirmation(NativeDashboardState state) =>
        state is { HasPendingSync: true, Phase: NativePhase.Ready or NativePhase.Empty };

    /// <summary>
    /// The message the Vocabulary section shows in place of its statistics, or null
    /// when it shows its spinner, the statistics, or the empty card. A load that failed
    /// or was blocked before the statistics were read has neither a summary nor a
    /// statistics error: it shows that load's message (Dashboard_UnableToLoadPlan when
    /// none), never "No vocabulary data yet". Statistics that did load stay on screen
    /// when only the plan fails.
    /// </summary>
    public static string? VocabularySectionErrorKey(NativeDashboardState state) =>
        state.StatisticsLoading || state.VocabSummary is not null
            ? null
            : state.VocabErrorKey
                ?? (state.Phase is NativePhase.Error or NativePhase.Blocked
                    ? state.ErrorKey ?? NativeText.PlanError
                    : null);

    public Task<NativeDashboardState> RegenerateAsync(CancellationToken cancellationToken = default) =>
        RegenerateAsync(keepResource: false, cancellationToken);

    private async Task<NativeDashboardState> RegenerateAsync(bool keepResource, CancellationToken cancellationToken)
    {
        if (!TryCurrentUser(out var owner))
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

        EnsureMode(owner);
        if (!ShowsBothFocuses && _mode != NativeDashboardMode.TodaysPlan)
            return State;
        SetState(new(NativePhase.Loading, HasPendingSync: pendingWrites.IsPending(owner))
        {
            StatisticsLoading = true
        }, owner);
        try
        {
            using var lease = plans.ForOwner(owner);
            queries.RequireRegenerationSupport(new NativeStudyScope(lease));
            ApplyFocusDay(owner, lease.LocalDate);

            await LoadVocabStateAsync(owner, cancellationToken);
            var vocabSummary = _vocabSummary;
            if (!TryCurrentUser(out var currentOwner) || currentOwner != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
            await LoadNumberContextsAsync(lease, owner, cancellationToken);
            await LoadStudyDayAsync(lease, owner, cancellationToken);
            // The statistics show while the replacement plan is generated.
            SetState(new(NativePhase.Loading, HasPendingSync: pendingWrites.IsPending(owner)),
                owner);

            await using var transaction = await queries.BeginRegenerationAsync(new NativeStudyScope(lease), cancellationToken);
            if (!TryCurrentUser(out currentOwner) || currentOwner != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            var current = await lease.Service.GetTodayAsync(cancellationToken);
            if (!TryCurrentUser(out currentOwner) || currentOwner != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            var generated = keepResource ? await lease.RemakeTodayAsync(cancellationToken)
                : await lease.GenerateNativeTodayAsync(cancellationToken);
            if (generated.GeneratedForDate != lease.LocalDate
                || current is { Items.Count: > 0 } && generated.Items.Count == 0)
                throw new InvalidOperationException(
                    "Plan regeneration returned an empty or mismatched replacement.");
            if (!TryCurrentUser(out currentOwner) || currentOwner != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            var resourceTitles = await GetOwnedResourceTitlesAsync(
                lease, owner, generated.Items, cancellationToken);
            if (!TryCurrentUser(out currentOwner) || currentOwner != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            await transaction.CommitAsync(cancellationToken);
            pendingWrites.MarkPending(owner);
            await LoadResourceStatsAsync(owner, MapCards(generated.Items, resourceTitles), cancellationToken);
            await LoadDailyReviewAsync(owner, cancellationToken);
            return generated.Items.Count == 0
                ? SetState(new(NativePhase.Empty, generated.GeneratedForDate,
                    ErrorKey: NativeText.NoPlan, HasPendingSync: true,
                    VocabSummary: vocabSummary), owner)
                : SetState(new(NativePhase.Ready, generated.GeneratedForDate,
                    MapCards(generated.Items, resourceTitles), HasPendingSync: true,
                    CompletedCount: generated.CompletedCount,
                    TotalCount: generated.TotalCount,
                    EstimatedTotalMinutes: generated.EstimatedTotalMinutes,
                    MinutesSpent: generated.Items.Sum(item => item.MinutesSpent),
                    CompletionPercentage: generated.CompletionPercentage,
                    CurrentStreak: generated.Streak.CurrentStreak,
                    LongestStreak: generated.Streak.LongestStreak,
                    Narrative: generated.Narrative,
                    Rationale: generated.Rationale,
                    VocabSummary: vocabSummary)
                {
                    PlanNotice = PlanUnchanged(current, generated)
                        ? NativeMessage.Info(NativeText.PlanRegeneratedSame)
                        : NativeMessage.Success(NativeText.PlanRegeneratedChanged)
                }, owner);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Native plan regeneration failed while offline.");
            return SetState(new(NativePhase.Error,
                ErrorKey: NativeText.PlanNetworkError, HasPendingSync: true), owner);
        }
        catch (Exception ex) when (ex is DbException
            or InvalidOperationException or NotSupportedException)
        {
            logger.LogError(ex, "Native plan regeneration was not committed.");
            return SetState(new(NativePhase.Error,
                ErrorKey: NativeText.PlanGenerationError, HasPendingSync: true), owner);
        }
    }

    /// <summary>
    /// A plan card was refused (the plan changed, the row or skill is gone). While the active
    /// owner is still the one that started the launch, today's plan is read again and stays on
    /// screen with the refused card named in <see cref="NativeDashboardState.RefusedCard"/>.
    /// An owner change returns the error that names the profile, which is then the real reason.
    /// </summary>
    public async Task<NativeDashboardState> ReloadAfterRefusedCardAsync(
        NativePlanCard card, string launchOwner, string ownerChangedKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (!TryCurrentUser(out var owner) || owner != launchOwner)
        {
            logger.LogWarning("Native plan card {Activity} was refused because the active owner changed.",
                card.Activity);
            return SetState(new(NativePhase.Error, ErrorKey: ownerChangedKey));
        }

        logger.LogWarning("Native plan card {Activity} was refused; reloading today's plan.", card.Activity);
        var state = await LoadAsync(cancellationToken);
        return state.Phase == NativePhase.Ready
            ? SetState(state with { RefusedCard = card }, owner)
            : state;
    }

    /// <summary>
    /// Opens a Vocabulary Review plan card. A refused selection, or a quiz the quiz presenter
    /// opens as unavailable (the card's skill was archived, its row changed), goes back to the
    /// reloaded plan with the notice instead of the quiz's own "active profile" error.
    /// <paramref name="open"/> opens the head's quiz page; <paramref name="closeRefused"/> closes
    /// it when it was refused. An owner change still gets the old error.
    /// </summary>
    public async Task<NativePlanCardOpen<NativeQuizState>> OpenQuizCardAsync(
        NativePlanCard card, Func<NativeQuizLaunch, Task<NativeQuizState>> open, Action closeRefused,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(closeRefused);
        var launchOwner = LaunchOwner();
        var launch = await SelectAssignedQuizAsync(card.Id, cancellationToken);
        if (launch is null)
            return new(null, await ReloadAfterRefusedCardAsync(
                card, launchOwner, NativeText.QuizUnavailable, cancellationToken));
        var opened = await open(launch);
        if (opened is not { Phase: NativePhase.Blocked, ErrorKey: NativeText.QuizUnavailable })
            return new(opened, null);
        closeRefused();
        return new(null, await ReloadAfterRefusedCardAsync(
            card, launchOwner, NativeText.QuizUnavailable, cancellationToken));
    }

    /// <summary>
    /// The first half of opening an activity plan card: the launch, or, when it is refused, the
    /// reloaded plan with the notice. Pair it with <see cref="OpenActivityCardPageAsync"/>
    /// to open the page, because the page's timer can still refuse the card.
    /// </summary>
    public async Task<NativeActivityCardLaunch> LaunchActivityCardAsync(
        NativePlanCard card, NativeActivityLaunchService launcher, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(launcher);
        var launchOwner = LaunchOwner();
        var launch = await launcher.FromPlanCardAsync(card.Id, cancellationToken);
        return launch is null
            ? new(launchOwner, null, await ReloadAfterRefusedCardAsync(
                card, launchOwner, NativeMatchingText.Unavailable, cancellationToken))
            : new(launchOwner, launch, null);
    }

    /// <summary>
    /// The second half of opening an activity plan card: opens the head's page through
    /// <paramref name="openPage"/>, then, when the page's timer refused the card and the page is
    /// still the current one, releases it and returns the reloaded plan with the notice. Null
    /// when the card was accepted or the page was replaced while it opened.
    /// </summary>
    public async Task<NativeDashboardState?> OpenActivityCardPageAsync(
        NativePlanCard card, string launchOwner, Func<CancellationToken, Task> openPage,
        NativeActivityLaunchOutcome outcome, Func<bool> pageIsCurrent, Action releasePage,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openPage);
        ArgumentNullException.ThrowIfNull(pageIsCurrent);
        await openPage(cancellationToken);
        return pageIsCurrent()
            ? await RecoverFromRefusedActivityAsync(card, launchOwner, outcome, releasePage, cancellationToken)
            : null;
    }

    /// <summary>
    /// After an activity page opened: when its timer refused the plan card (its row changed after
    /// the launch), release the page and return the reloaded plan with the notice; null when the
    /// card was accepted.
    /// </summary>
    public async Task<NativeDashboardState?> RecoverFromRefusedActivityAsync(
        NativePlanCard card, string launchOwner, NativeActivityLaunchOutcome outcome, Action releasePage,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(releasePage);
        if (!outcome.PlanCardRefused)
            return null;
        releasePage();
        return await ReloadAfterRefusedCardAsync(card, launchOwner, NativeMatchingText.Unavailable, cancellationToken);
    }

    private string LaunchOwner() => TryCurrentUser(out var owner) ? owner : string.Empty;

    public async Task<NativeQuizLaunch?> SelectAssignedQuizAsync(
        string planItemId, CancellationToken cancellationToken = default)
    {
        if (!TryCurrentUser(out var userId) || string.IsNullOrWhiteSpace(planItemId))
        {
            logger.LogWarning("Native plan card launch refused an absent owner or item.");
            return null;
        }

        using var lease = plans.ForOwner(userId);
        var plan = await lease.Service.GetTodayAsync(cancellationToken);
        if (!TryCurrentUser(out var currentUser) || currentUser != userId)
        {
            logger.LogWarning("Native quiz card launch refused: the active owner changed while it opened.");
            return null;
        }
        if (plan is null)
        {
            logger.LogWarning("Native quiz card launch refused: the owner has no plan for today.");
            return null;
        }

        var item = plan.Items.SingleOrDefault(card =>
            card.Id == planItemId && card.ActivityType == nameof(PlanActivityType.VocabularyReview));
        if (item?.IsCompleted == true)
            await ReconcileCompletedQuizSessionsAsync(userId, plan, cancellationToken);
        if (item is null)
        {
            logger.LogWarning("Native quiz card launch refused: the card is not a vocabulary review in today's plan.");
            return null;
        }

        // The web launches a Vocabulary Review card with no resource and DueOnly=true
        // (Index.razor LaunchPlanItem, PlanConverter.BuildRouteParameters), so its run ID is
        // AssignedQuizContextKey(item). Native builds the same launch so a run started on one
        // client resumes on the other (docs/activity-session-format.md, LaunchContextKey).
        return new NativeQuizLaunch(
            userId,
            plan.GeneratedForDate,
            item.Id,
            [],
            item.SkillId,
            item.FocusVocabularyIds.ToImmutableArray(),
            DueOnly: true)
        {
            IsRepractice = item.IsCompleted
        };
    }

    private async Task<NativeDashboardState> LoadCoreAsync(
        bool generateIfMissing, bool synchronize, CancellationToken cancellationToken,
        bool keepLoadedBoard = false, bool generateIfEmpty = false)
    {
        if (!TryCurrentUser(out var owner))
        {
            logger.LogWarning("Native dashboard refused an absent or mismatched owner.");
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
        }

        EnsureMode(owner);
        var pendingSync = State.Phase == NativePhase.Idle
            || State.HasPendingSync || pendingWrites.IsPending(owner);
        // A return (from an activity or the quiz) or a refresh leaves the board this owner
        // already has on screen until the new read replaces it. A first load, a load after a
        // failure, and the learner's own Generate or language change show the loading state.
        var keepBoard = keepLoadedBoard && _stateOwner == owner
            && _state.Phase is NativePhase.Ready or NativePhase.Empty or NativePhase.PendingSync;
        if (!keepBoard)
            SetState(new(NativePhase.Loading, HasPendingSync: pendingSync)
            {
                StatisticsLoading = true
            }, owner);
        try
        {
            var syncOutcome = NativeSyncOutcome.Unconfirmed;
            if (synchronize)
            {
                var syncRevision = pendingWrites.Revision(owner);
                syncOutcome = await sync.SynchronizeAsync(owner, cancellationToken);
                pendingSync = syncOutcome != NativeSyncOutcome.Confirmed;
                if (!pendingSync && TryCurrentUser(out var syncedOwner) && syncedOwner == owner)
                {
                    pendingWrites.MarkConfirmedIfUnchanged(owner, syncRevision);
                    pendingSync = pendingWrites.IsPending(owner);
                }
            }
            if (!TryCurrentUser(out var current) || current != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            using var lease = plans.ForOwner(owner);
            ApplyFocusDay(owner, lease.LocalDate);
            var planService = lease.Service;
            // Any resource at all says the device has synced something down; only the learner's
            // own say they have started (the app's smart lists do not count, source
            // CheckNewUserAsync). The sync below waits on the first, the new-learner screen on
            // the second, so a learner with words and only smart lists still gets their plan.
            var presence = await queries.GetResourcePresenceAsync(new NativeStudyScope(lease), owner, cancellationToken);
            var hasAnyResources = presence.Any;
            var hasOwnResources = presence.Own;
            var synced = synchronize;
            if (!hasOwnResources)
            {
                if (!synchronize && !hasAnyResources)
                {
                    synced = true;
                    var revision = pendingWrites.Revision(owner);
                    var readiness = await sync.SynchronizeAsync(owner, cancellationToken);
                    if (!TryCurrentUser(out var syncedOwner) || syncedOwner != owner)
                        return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
                    if (readiness == NativeSyncOutcome.Confirmed)
                        pendingWrites.MarkConfirmedIfUnchanged(owner, revision);
                    pendingSync = readiness != NativeSyncOutcome.Confirmed
                        || pendingWrites.IsPending(owner);
                    presence = await queries.GetResourcePresenceAsync(new NativeStudyScope(lease), owner, cancellationToken);
                    hasAnyResources = presence.Any;
                    hasOwnResources = presence.Own;
                }
                // Source CheckNewUserAsync: a new learner owns no resources of their own and no
                // vocabulary words; progress rows alone do not count.
                var hasVocabulary = await queries.HasVocabularyWordsAsync(new NativeStudyScope(lease), owner, cancellationToken);
                if (!hasAnyResources && pendingSync)
                    return SetState(new(NativePhase.PendingSync,
                        HasPendingSync: true), owner);
                if (!hasOwnResources && !hasVocabulary)
                {
                    // The start view keeps the language switch, so a language chosen by
                    // mistake can be left.
                    await LoadStudyLanguagesAsync(lease, owner, cancellationToken);
                    return SetState(new(NativePhase.Empty) {
                        IsNewUser = true
                    }, owner);
                }
            }
            // A language the learner has nothing in yet (no resource of their own, no skill, no
            // word) gets the start view for that language instead of an empty board.
            if (await queries.GetTargetLanguageAsync(new NativeStudyScope(lease), owner, cancellationToken) is { } studied
                && !await queries.HasStudyContentAsync(new NativeStudyScope(lease), owner, studied, cancellationToken))
            {
                // What another device made in the language may not be here yet: one sync
                // before saying there is nothing.
                if (!synced)
                {
                    var revision = pendingWrites.Revision(owner);
                    var readiness = await sync.SynchronizeAsync(owner, cancellationToken);
                    if (!TryCurrentUser(out var syncedOwner) || syncedOwner != owner)
                        return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
                    if (readiness == NativeSyncOutcome.Confirmed)
                        pendingWrites.MarkConfirmedIfUnchanged(owner, revision);
                    pendingSync = readiness != NativeSyncOutcome.Confirmed
                        || pendingWrites.IsPending(owner);
                }
                if (synced || !await queries.HasStudyContentAsync(new NativeStudyScope(lease), owner, studied, cancellationToken))
                {
                    ClearBoard();
                    await LoadStudyLanguagesAsync(lease, owner, cancellationToken);
                    return SetState(new(NativePhase.Empty, HasPendingSync: pendingSync) {
                        IsNewUser = true,
                        StartLanguage = studied,
                    }, owner);
                }
            }
            // Source order: vocabulary and number statistics load before, and
            // independently of, the plan so a plan failure cannot hide them.
            await LoadVocabStateAsync(owner, cancellationToken);
            if (!TryCurrentUser(out current) || current != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
            await LoadNumberContextsAsync(lease, owner, cancellationToken);
            await LoadStudyDayAsync(lease, owner, cancellationToken);
            // Publish the statistics now: the source renders them as soon as they load,
            // while the plan (and its create-if-absent) is still loading.
            SetState(keepBoard
                ? _state with { VocabSummary = _vocabSummary, HasPendingSync = pendingSync }
                : new(NativePhase.Loading, HasPendingSync: pendingSync), owner);
            if (!TryCurrentUser(out current) || current != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
            // With both focuses on screen (the one not in use collapsed) the Self study choices
            // and today's plan are read in either; the two-mode dashboard reads only its mode's.
            if (ShowsBothFocuses || _mode == NativeDashboardMode.ChooseOwn)
                await LoadChooseOwnDataAsync(owner, cancellationToken);
            var plan = await planService.GetTodayAsync(cancellationToken);
            if ((generateIfMissing && plan is null || generateIfEmpty && plan is { Items.Count: 0 })
                && (ShowsBothFocuses || _mode == NativeDashboardMode.TodaysPlan))
            {
                NativePlanCreateResult created;
                try
                {
                    created = await creation.CreateIfAbsentAsync(
                        owner, lease.LocalDate, cancellationToken);
                }
                catch (NotSupportedException ex)
                {
                    logger.LogWarning(ex, "Native plan create-if-absent requires a shared atomic operation.");
                    return SetState(new(NativePhase.Blocked,
                        ErrorKey: NativeText.PlanGenerationError), owner);
                }
                if (created.Plan.GeneratedForDate != lease.LocalDate)
                    throw new InvalidOperationException(
                        "Plan creation returned a different user-local date.");
                plan = await planService.GetTodayAsync(cancellationToken)
                    ?? throw new InvalidOperationException(
                        "Plan creation returned success without a persisted owner-scoped plan.");
                if (created.Created)
                {
                    pendingWrites.MarkPending(owner);
                    pendingSync = true;
                }
            }

            if (!TryCurrentUser(out current) || current != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            if (plan is not null)
            {
                await ReconcileCompletedQuizSessionsAsync(owner, plan, cancellationToken);
                if (!TryCurrentUser(out current) || current != owner)
                    return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
            }

            var vocabSummary = _vocabSummary;
            if (plan is null)
                return SetState(new(NativePhase.Empty,
                    ErrorKey: NativeText.NoPlan,
                    HasPendingSync: pendingSync,
                    VocabSummary: vocabSummary), owner);
            if (plan.Items.Count == 0)
                return SetState(new(NativePhase.Empty, plan.GeneratedForDate,
                    ErrorKey: generateIfMissing ? NativeText.PlanGenerationError : NativeText.NoPlan,
                    HasPendingSync: pendingSync,
                    VocabSummary: vocabSummary), owner);

            var resourceTitles = await GetOwnedResourceTitlesAsync(
                lease, owner, plan.Items, cancellationToken);
            if (!TryCurrentUser(out current) || current != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
            var cards = MapCards(plan.Items, resourceTitles);
            await LoadResourceStatsAsync(owner, cards, cancellationToken);
            await LoadDailyReviewAsync(owner, cancellationToken);
            if (!TryCurrentUser(out current) || current != owner)
                return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));

            return SetState(new(NativePhase.Ready, plan.GeneratedForDate,
                cards,
                HasPendingSync: pendingSync,
                CompletedCount: plan.CompletedCount,
                TotalCount: plan.TotalCount,
                EstimatedTotalMinutes: plan.EstimatedTotalMinutes,
                MinutesSpent: plan.Items.Sum(item => item.MinutesSpent),
                CompletionPercentage: plan.CompletionPercentage,
                CurrentStreak: plan.Streak.CurrentStreak,
                LongestStreak: plan.Streak.LongestStreak,
                Narrative: plan.Narrative,
                Rationale: plan.Rationale,
                VocabSummary: vocabSummary), owner);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Native dashboard read failed while offline.");
            return SetState(new(NativePhase.Error,
                ErrorKey: NativeText.PlanNetworkError, HasPendingSync: true), owner);
        }
        catch (Exception ex) when (ex is not DbException
            && NativeConnectionFailure.Is(ex, cancellationToken))
        {
            // A request cut off mid-way (the app was suspended, the connection dropped) is not
            // an unexpected error. The statistics already read stay on screen (SetState keeps
            // them) and nothing is left spinning. Never the message: it can carry request details.
            logger.LogWarning(ex, "Native dashboard load was interrupted ({Failure}).",
                NativeConnectionFailure.Describe(ex));
            return SetState(new(NativePhase.Error,
                ErrorKey: NativeText.ConnectionInterrupted, HasPendingSync: pendingSync), owner);
        }
        catch (Exception ex) when (ex is DbException)
        {
            logger.LogError(ex, "Native dashboard plan generation could not be saved.");
            return SetState(new(NativePhase.Error,
                ErrorKey: NativeText.PlanGenerationError, HasPendingSync: true), owner);
        }
        catch (InvalidOperationException ex) when (generateIfMissing)
        {
            logger.LogWarning(ex, "Native dashboard could not generate a feasible plan.");
            return SetState(new(NativePhase.Error,
                ErrorKey: NativeText.PlanGenerationError, HasPendingSync: pendingSync), owner);
        }
    }

    private async Task ReconcileCompletedQuizSessionsAsync(
        string owner, TodaysPlanDto plan, CancellationToken cancellationToken)
    {
        foreach (var card in plan.Items.Where(item =>
            item.IsCompleted
            && item.ActivityType == nameof(PlanActivityType.VocabularyReview)))
        {
            if (!TryCurrentUser(out var active) || active != owner)
                throw new UnauthorizedAccessException(
                    "Plan owner changed before completed-session reconciliation.");

            // A run saved under the older native key (due=false) is left as it
            // is; NativeQuizPresenter.OpenAsync can still resume it on its own day.
            var context = AssignedQuizContextKey(card);
            var unfinished = await sessions.GetResumableAsync(
                owner, nameof(PlanActivityType.VocabularyReview), context);
            if (unfinished is null)
                continue;

            if (!TryCurrentUser(out active) || active != owner)
                throw new UnauthorizedAccessException(
                    "Plan owner changed before completed-session reconciliation.");
            await sessions.CompleteAsync(
                owner, nameof(PlanActivityType.VocabularyReview), context);
            logger.LogInformation("Completed an interrupted quiz session for an already-completed plan card.");
        }
    }

    /// <summary>
    /// The run ID text of an assigned Vocabulary Review card, the same on every client: the web's
    /// plan launch carries the card, its focus words and skill, no resource, and DueOnly=true.
    /// </summary>
    internal static string AssignedQuizContextKey(PlanItemDto card) =>
        VocabQuizSessionSnapshot.BuildLaunchContextKey(
            card.Id, card.FocusVocabularyIds, [], dueOnly: true, card.SkillId);

    private bool TryCurrentUser(out string userId)
    {
        if (userScope.TryGetUserProfileId(out userId)
            && !string.IsNullOrWhiteSpace(userId)
            && string.Equals(
                preferences.Get(ActiveProfile.PreferenceKey, string.Empty),
                userId,
                StringComparison.Ordinal))
            return true;

        userId = string.Empty;
        return false;
    }

    private async Task<Dictionary<string, string>> GetOwnedResourceTitlesAsync(
        NativePlanLease lease, string owner, IEnumerable<PlanItemDto> items,
        CancellationToken cancellationToken)
    {
        var ids = items.Select(item => item.ResourceId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (ids.Length == 0)
            return new(StringComparer.Ordinal);

        return new(await queries.GetOwnedResourceTitlesAsync(new NativeStudyScope(lease), owner, ids, cancellationToken),
            StringComparer.Ordinal);
    }

    private async Task<VocabProgressSummary> LoadVocabSummaryAsync(
        string owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (newCount, learning, familiar, review, known) =
            await vocabulary.GetVocabSummaryCountsAsync(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var accuracy = await vocabulary.GetSuccessRate7dAsync(owner);
        cancellationToken.ThrowIfCancellationRequested();
        return new(newCount, learning, familiar, review, known, accuracy);
    }

    private async Task LoadVocabStateAsync(
        string owner, CancellationToken cancellationToken)
    {
        try
        {
            var summary = await LoadVocabSummaryAsync(owner, cancellationToken);
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            _vocabSummary = summary;
            _vocabErrorKey = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native dashboard vocabulary statistics could not be loaded.");
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            _vocabSummary = null;
            _vocabErrorKey = NativeText.VocabInsightError;
        }
    }

    // The languages the owner has content in (TargetLanguageScope), for the Study header's
    // language switcher. A failed read offers only the profile's languages rather than failing
    // the load.
    private async Task<IReadOnlyList<string>> ResourceLanguagesAsync(
        NativePlanLease lease, string owner, CancellationToken cancellationToken)
    {
        try
        {
            return await queries.ContentLanguagesAsync(new NativeStudyScope(lease), owner, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native dashboard resource languages could not be read.");
            return [];
        }
    }

    // The owner's name and the languages of the Study header's switch: the one studied, the
    // others it can switch to, and those it can add.
    private async Task LoadStudyLanguagesAsync(
        NativePlanLease lease, string owner, CancellationToken cancellationToken)
    {
        var owned = await queries.GetStudyProfileAsync(new NativeStudyScope(lease), owner, cancellationToken);
        // Read on every load so a rename shows in the welcome heading.
        _profileName = owned?.Name;
        _targetLanguage = owned?.TargetLanguage;
        _studyLanguages = NativeStudyBoard.Languages(owned?.TargetLanguage, owned?.TargetLanguages,
            await ResourceLanguagesAsync(lease, owner, cancellationToken));
        _addableLanguages = NativeStudyBoard.AddableLanguages(_studyLanguages, owned?.NativeLanguage);
    }

    // The start view has no board: nothing read for the language shown before stays in the state.
    private void ClearBoard()
    {
        _numberContexts = [];
        _numberErrorKey = null;
        _numbersApplicable = false;
        _vocabSummary = null;
        _vocabErrorKey = null;
        _studyToday = null;
        _recentSelfStudy = [];
    }

    private async Task LoadNumberContextsAsync(
        NativePlanLease lease, string owner, CancellationToken cancellationToken)
    {
        _numberContexts = [];
        _numberErrorKey = null;
        try
        {
            await LoadStudyLanguagesAsync(lease, owner, cancellationToken);
            _numbersApplicable = string.Equals(
                _targetLanguage, "Korean", StringComparison.OrdinalIgnoreCase);
            if (!_numbersApplicable)
                return;
            var rows = await queries.GetKoreanNumberMasteryAsync(new NativeStudyScope(lease), owner, cancellationToken);
            var now = DateTime.UtcNow;
            _numberContexts = rows.GroupBy(progress => progress.ContextCode)
                .Select(group =>
                {
                    var correct = group.Sum(item => item.CorrectCount);
                    var total = group.Sum(item => item.TotalCount);
                    return new NativeNumberContextStat(
                        group.Key, correct, total,
                        group.Count(item => item.DueDate <= now),
                        total > 0 ? (int)Math.Round(100.0 * correct / total) : 0);
                })
                .OrderBy(item => item.ContextCode, StringComparer.Ordinal)
                .ToImmutableArray();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native dashboard number insight could not be loaded.");
            _numberErrorKey = NativeText.NumberInsightError;
        }
    }

    /// <summary>
    /// True when the replacement offers the same cards as the plan it replaced: the same ids
    /// in the same order, with the same activity, resource, skill, planned minutes and focus
    /// words. Time spent and completion are progress, not the plan, so they are not compared.
    /// </summary>
    internal static bool PlanUnchanged(TodaysPlanDto? before, TodaysPlanDto after) =>
        before is not null && before.Items.Count == after.Items.Count
        && before.Items.Zip(after.Items).All(pair =>
            pair.First.Id == pair.Second.Id
            && pair.First.ActivityType == pair.Second.ActivityType
            && pair.First.ResourceId == pair.Second.ResourceId
            && pair.First.SkillId == pair.Second.SkillId
            && pair.First.EstimatedMinutes == pair.Second.EstimatedMinutes
            && pair.First.FocusVocabularyIds.SequenceEqual(pair.Second.FocusVocabularyIds));

    private static ImmutableArray<NativePlanCard> MapCards(
        IEnumerable<PlanItemDto> items, IReadOnlyDictionary<string, string> resourceTitles) =>
        items.Where(item => PlanStepTypes.IsKnown(item.ActivityType)).Select(item =>
        {
            PlanStepTypes.TryRead(item.ActivityType, out var activity);
            return new NativePlanCard(
                item.Id, activity, item.Title, item.Description,
                item.EstimatedMinutes, item.MinutesSpent, item.IsCompleted,
                item.ResourceId, item.SkillId,
                item.FocusVocabularyIds.ToImmutableArray(),
                TitleKey: activity switch
                {
                    PlanActivityType.VocabularyReview => "Activity_VocabularyReview",
                    PlanActivityType.Reading => "Activity_Reading",
                    PlanActivityType.Listening => "Activity_Listening",
                    PlanActivityType.VideoWatching => "Activity_VideoWatching",
                    PlanActivityType.Shadowing => "Activity_Shadowing",
                    PlanActivityType.Cloze => "Activity_ClozeExercise",
                    PlanActivityType.Translation => "Activity_Translate",
                    PlanActivityType.Writing => "Activity_Writing",
                    PlanActivityType.SceneDescription => "Activity_DescribeScene",
                    PlanActivityType.Conversation => "Activity_Conversation",
                    PlanActivityType.VocabularyGame => "Activity_VocabMatching",
                    PlanActivityType.NumberDrill => "Activity_NumberDrill",
                    PlanActivityType.DailyReview => "Activity_DailyReview",
                    PlanActivityType.Conjugation => "Activity_Conjugation",
                    _ => "Activity_Generic",
                },
                DescriptionKey: activity == PlanActivityType.VocabularyReview
                    ? NativeText.PlanVocabDescription : null,
                ResourceTitle: item.ResourceId is { } id
                    && resourceTitles.TryGetValue(id, out var title) ? title : null,
                VocabDueCount: item.VocabDueCount,
                IsExtra: PlanStepTypes.IsExtra(item.Priority));
        }).ToImmutableArray();

    private NativeDashboardState SetState(
        NativeDashboardState value, string? expectedOwner = null)
    {
        if (expectedOwner is not null
            && (!TryCurrentUser(out var current) || current != expectedOwner))
        {
            value = new(NativePhase.Blocked, ErrorKey: NativeText.PlanError);
            expectedOwner = null;
        }
        if (expectedOwner is not null)
        {
            EnsureMode(expectedOwner);
            value = value with {
                Mode = _mode,
                NumberContexts = _numberContexts,
                NumberErrorKey = _numberErrorKey,
                NumbersApplicable = _numbersApplicable,
                VocabSummary = value.VocabSummary ?? _vocabSummary,
                VocabErrorKey = value.VocabSummary is null ? _vocabErrorKey : null,
                ProfileName = _profileName,
                TargetLanguage = _targetLanguage,
                StudyLanguages = _studyLanguages,
                AddableLanguages = _addableLanguages,
                ChooseOwn = _chooseOwn,
                ResourceStats = _resourceStats,
                ResourceStatsErrorKey = _resourceStatsErrorKey,
                StudyToday = _studyToday,
                RecentSelfStudy = _recentSelfStudy,
                DailyReview = _dailyReview,
                SessionMinutes = _sessionMinutes,
            };
        }
        _stateOwner = expectedOwner;
        _state = value;
        StateChanged?.Invoke(State);
        return State;
    }

    private void EnsureMode(string owner)
    {
        if (_modeOwner == owner)
            return;
        _modeOwner = owner;
        _numberContexts = [];
        _numberErrorKey = null;
        _numbersApplicable = false;
        _vocabSummary = null;
        _vocabErrorKey = null;
        _profileName = null;
        _targetLanguage = null;
        _studyLanguages = [];
        _addableLanguages = [];
        _studyToday = null;
        _recentSelfStudy = [];
        (_dailyReview, _sessionMinutes) = (null, 0);
        _chooseOwn = null;
        _chooseOwnGeneration++;
        _resourceStats = _resourceStats.Clear();
        _resourceStatsErrorKey = null;
        _statsGeneration++;
        // A new owner's day is read at its first load, never carried over from the last owner.
        _localDate = null;
        _mode = ReadFocus(owner, Today());
    }

    private NativeDashboardMode ReadFocus(string owner, DateOnly today)
    {
        var saved = preferences.Get(ModeKeyPrefix + owner, "TodaysPlan");
        if (ShowsBothFocuses)
            return NativeStudyBoard.FocusOnOpen(saved, today);
        return saved == "ChooseOwn" ? NativeDashboardMode.ChooseOwn : NativeDashboardMode.TodaysPlan;
    }

    /// <summary>The learner's local day: the plan's, once a load has read it; the device's before.</summary>
    private DateOnly Today() => _localDate ?? DateOnly.FromDateTime(DateTime.Now);

    /// <summary>
    /// The plan's local day is known once a lease is open. A new day turns a Self study focus
    /// chosen on an earlier day back to Guided.
    /// </summary>
    private void ApplyFocusDay(string owner, DateOnly localDate)
    {
        if (_localDate == localDate)
            return;
        _localDate = localDate;
        _mode = ReadFocus(owner, localDate);
    }

    /// <summary>
    /// The word count and Known count of every resource the Study screen names: the plan's and
    /// the Self study choice. A failure leaves the counts out; the cards still show.
    /// </summary>
    private async Task LoadResourceStatsAsync(
        string owner, ImmutableArray<NativePlanCard> cards, CancellationToken cancellationToken)
    {
        if (!ShowsBothFocuses)
            return;
        // Only the newest read is kept: an older one finishing later must not replace it.
        var generation = Interlocked.Increment(ref _statsGeneration);
        var ids = NativeStudyBoard.GuidedContent(cards).ResourceIds
            .Concat(_chooseOwn?.SelectedResourceIds is { IsDefault: false } chosen ? chosen : [])
            .Distinct(StringComparer.Ordinal).ToArray();
        try
        {
            var stats = await vocabulary.GetResourceWordStatsAsync(owner, ids, cancellationToken);
            if (generation != Volatile.Read(ref _statsGeneration)
                || !TryCurrentUser(out var current) || current != owner)
                return;
            _resourceStats = stats.ToImmutableDictionary(StringComparer.Ordinal);
            _resourceStatsErrorKey = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The cards still show; the screen says the counts could not be read.
            logger.LogWarning(ex, "Native Study resource word counts could not be loaded.");
            if (generation != Volatile.Read(ref _statsGeneration))
                return;
            _resourceStats = _resourceStats.Clear();
            _resourceStatsErrorKey = "Study_CountsUnavailable";
        }
    }

    /// <summary>
    /// Reads the word counts again after the Self study choice changed, and nothing else.
    /// </summary>
    public async Task<NativeDashboardState> RefreshResourceStatsAsync(CancellationToken cancellationToken = default)
    {
        // A load in progress reads the counts itself, with the plan it is reading.
        if (!TryCurrentUser(out var owner) || _stateOwner != owner
            || _state.Phase is NativePhase.Loading or NativePhase.Idle or NativePhase.Blocked)
            return State;
        await LoadResourceStatsAsync(owner, _state.Cards, cancellationToken);
        if (!TryCurrentUser(out var current) || current != owner || _stateOwner != owner)
            return State;
        return SetState(_state, owner);
    }
}
