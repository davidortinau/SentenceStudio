using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using SentenceStudio.Services;

namespace SentenceStudio.Native;

public sealed partial class NativeDashboardPresenter
{
    public static ImmutableArray<NativeChooseOwnActivity> ChooseOwnActivities { get; } =
    [
        new("conversation", "Activity_Conversation"),
        new("scene", "Activity_DescribeScene"),
        new("translation", "Activity_Translate"),
        new("cloze", "Activity_Cloze"),
        new("writing", "Activity_Writing"),
        new("diary", "Activity_Diary"),
        new("reading", "Activity_Reading"),
        new("vocab-quiz", "Activity_VocabQuiz"),
        new("vocab-matching", "Activity_VocabMatching"),
        new("shadowing", "Activity_Shadowing"),
        new("how-do-you-say", "Activity_HowDoYouSay"),
        new("minimal-pairs", "Activity_MinimalPairs"),
        new("word-association", "Activity_WordAssociation"),
        new("numberdrill", "Activity_NumberDrill"),
        new("daily-review", "Activity_DailyReview"),
        new("conjugation", "Activity_Conjugation")
    ];

    /// <summary>
    /// Whether a Choose My Own Dashboard shows its selectors and tiles. The source
    /// renders them in every phase of a load (only the plan has a spinner), so a
    /// reload keeps the already-loaded choices on screen instead of a spinner. A load
    /// that fails keeps them too: the source shows a plan error only under Today's Plan
    /// (Index.razor), never in place of Choose My Own (issue 239). A blocked load has no
    /// owner and no choices, so it still shows its message.
    /// </summary>
    public static bool ShowsChooseOwn(NativeDashboardState state) =>
        state.Phase is NativePhase.Ready or NativePhase.Empty
        || state.Phase is NativePhase.Loading or NativePhase.Error && state.ChooseOwn is not null;

    public async Task<NativeDashboardState> LoadChooseOwnAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryCurrentUser(out var owner))
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
        EnsureMode(owner);
        if (!ShowsBothFocuses && _mode != NativeDashboardMode.ChooseOwn)
            return State;
        await LoadChooseOwnDataAsync(owner, cancellationToken);
        return SetState(_state with { ChooseOwn = _chooseOwn }, owner);
    }

    /// <summary>
    /// A Library row's Study this: Self study in use with those of the resources it offers
    /// chosen and the skill kept. With none of them offered (another language's, or gone) the
    /// choice and focus stay as they are.
    /// </summary>
    public async Task<NativeStudyThisOutcome> StudyThisAsync(
        IReadOnlyList<string> resourceIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resourceIds);
        if (!TryCurrentUser(out var owner))
        {
            SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
            return NativeStudyThisOutcome.Unavailable;
        }
        EnsureMode(owner);
        await LoadChooseOwnDataAsync(owner, cancellationToken);
        if (!TryCurrentUser(out var current) || current != owner
            || _chooseOwn is not { } chooseOwn || chooseOwn.Resources.IsDefault)
            return NativeStudyThisOutcome.Unavailable;
        if (chooseOwn.ErrorKey == "NativeDashboard_ChooseOwnUnavailable")
        {
            // Self study shows why it could not load.
            SetMode(NativeDashboardMode.ChooseOwn);
            SetState(_state with { ChooseOwn = _chooseOwn }, owner);
            return NativeStudyThisOutcome.Unavailable;
        }
        var offered = ChooseOwnSelectionPreferences.StudyThisResources(
            resourceIds, chooseOwn.Resources.Select(option => option.Id));
        if (offered.Count < resourceIds.Count)
            logger.LogInformation("Study this: {Left} of {Requested} resources are not offered in Self study.",
                resourceIds.Count - offered.Count, resourceIds.Count);
        if (offered.Count == 0)
        {
            if (ShowsBothFocuses || _mode == NativeDashboardMode.ChooseOwn)
                SetState(_state with { ChooseOwn = _chooseOwn }, owner);
            return NativeStudyThisOutcome.NotOffered;
        }
        SetMode(NativeDashboardMode.ChooseOwn);
        SetState(_state with { ChooseOwn = _chooseOwn }, owner);
        var selected = SelectChooseOwn(offered, chooseOwn.SelectedSkillId);
        return selected.ChooseOwn?.ErrorKey is null
            ? NativeStudyThisOutcome.Chosen : NativeStudyThisOutcome.Unavailable;
    }

    public NativeDashboardState SelectChooseOwn(
        IEnumerable<string>? resourceIds, string? skillId)
    {
        if (!TryCurrentUser(out var owner))
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
        EnsureMode(owner);
        if (!ShowsBothFocuses && _mode != NativeDashboardMode.ChooseOwn
            || _chooseOwn is null || _chooseOwn.ErrorKey is not null)
            return SetState(_state with { ErrorKey = "NativeDashboard_ChooseOwnUnavailable" },
                owner);

        var reconciliation = ChooseOwnSelectionPreferences.Reconcile(
            new ChooseOwnSelection(resourceIds?.ToArray() ?? [], skillId),
            _chooseOwn.Resources.Select(option => option.Id),
            _chooseOwn.Skills.Select(option => option.Id));
        if (reconciliation.RejectedCount > 0)
        {
            logger.LogWarning(
                "Native Choose My Own refused {RejectedCount} unavailable selections.",
                reconciliation.RejectedCount);
            ChooseOwnSelectionPreferences.Save(preferences, owner,
                new ChooseOwnSelection([], null));
            _chooseOwn = _chooseOwn with {
                SelectedResourceIds = [],
                SelectedSkillId = null,
                ErrorKey = "NativeDashboard_SelectionUnavailable"
            };
        }
        else
        {
            ChooseOwnSelectionPreferences.Save(preferences, owner,
                reconciliation.Selection);
            _chooseOwn = _chooseOwn with {
                SelectedResourceIds = reconciliation.Selection.ResourceIds.ToImmutableArray(),
                SelectedSkillId = reconciliation.Selection.SkillId,
                ErrorKey = null
            };
        }
        return SetState(_state with { ChooseOwn = _chooseOwn }, owner);
    }

    public NativeDashboardState SetChooseOwnExpanded(bool expanded)
    {
        if (!TryCurrentUser(out var owner))
            return SetState(new(NativePhase.Blocked, ErrorKey: NativeText.PlanError));
        EnsureMode(owner);
        if (_mode != NativeDashboardMode.ChooseOwn || _chooseOwn is null)
            return State;
        _chooseOwn = _chooseOwn with { ShowAllActivities = expanded };
        return SetState(_state with { ChooseOwn = _chooseOwn }, owner);
    }

    public async Task<NativeQuizLaunch?> SelectChooseOwnQuizAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryCurrentUser(out var owner))
            return null;
        EnsureMode(owner);
        if (_mode != NativeDashboardMode.ChooseOwn
            || _chooseOwn is not { ErrorKey: null })
            return null;
        await LoadChooseOwnDataAsync(owner, cancellationToken);
        if (!TryCurrentUser(out var currentOwner) || currentOwner != owner
            || _chooseOwn is not { ErrorKey: null } selection)
        {
            if (currentOwner == owner)
                SetState(_state with { ChooseOwn = _chooseOwn }, owner);
            return null;
        }

        using var lease = plans.ForOwner(owner);
        if (!TryCurrentUser(out currentOwner) || currentOwner != owner)
            return null;
        SetState(_state with { ChooseOwn = selection }, owner);
        return new NativeQuizLaunch(owner, lease.LocalDate,
            string.Empty, selection.SelectedResourceIds, selection.SelectedSkillId,
            []);
    }

    /// <summary>
    /// The launch for a tile outside today's plan while Guided is in use: the plan's resources
    /// and skill, checked against what the owner still has, with no plan step (so it records no
    /// plan progress). Null when there is no plan or nothing of it is still the owner's.
    /// </summary>
    public async Task<NativeQuizLaunch?> SelectGuidedLaunchAsync(CancellationToken cancellationToken = default)
    {
        if (!TryCurrentUser(out var owner))
            return null;
        EnsureMode(owner);
        // Only this owner's loaded plan, checked against the choices loaded for this owner.
        if (_stateOwner != owner || _state.Phase != NativePhase.Ready
            || _chooseOwn is not { ErrorKey: null } offered)
            return null;
        var guided = NativeStudyBoard.GuidedContent(_state.Cards);
        if (guided.IsEmpty)
            return null;
        var resourceIds = guided.ResourceIds
            .Where(id => offered.Resources.Any(option => option.Id == id)).ToImmutableArray();
        var skillId = guided.SkillId is { } skill && offered.Skills.Any(option => option.Id == skill)
            ? skill : null;
        if (resourceIds.IsEmpty && skillId is null)
            return null;
        using var lease = plans.ForOwner(owner);
        if (!TryCurrentUser(out var current) || current != owner)
            return null;
        return new NativeQuizLaunch(owner, lease.LocalDate, string.Empty, resourceIds, skillId, []);
    }

    /// <summary>
    /// The launch for an open practice tile (Conversation, Describe a Scene, Number Drill): it
    /// takes no focus content, so it starts under either focus with nothing chosen.
    /// </summary>
    public NativeQuizLaunch? SelectOpenPracticeLaunch()
    {
        if (!TryCurrentUser(out var owner))
            return null;
        using var lease = plans.ForOwner(owner);
        return TryCurrentUser(out var current) && current == owner
            ? new NativeQuizLaunch(owner, lease.LocalDate, string.Empty, [], null, [])
            : null;
    }

    private async Task LoadChooseOwnDataAsync(
        string owner, CancellationToken cancellationToken)
    {
        var generation = Interlocked.Increment(ref _chooseOwnGeneration);
        var stamp = userScope.CaptureStamp();
        try
        {
            // Self study offers the target language's resources and skills only
            // (TargetLanguageScope); a saved choice from another language is reconciled away below.
            var ownedResources = await resources.GetResourcesInTargetLanguageAsync(
                owner, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var ownedSkills = await skills.ListInTargetLanguageAsync(owner, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != Volatile.Read(ref _chooseOwnGeneration)
                || !userScope.IsCurrent(stamp)
                || !TryCurrentUser(out var current) || current != owner)
                return;

            var resourceOptions = ownedResources.Select(resource =>
                new NativeChooseOwnOption(resource.Id,
                    resource.Title ?? $"Resource {resource.Id}")).ToImmutableArray();
            var skillOptions = ownedSkills.Select(skill =>
                new NativeChooseOwnOption(skill.Id,
                    skill.Title ?? $"Skill {skill.Id}", skill.Description)).ToImmutableArray();
            var saved = ChooseOwnSelectionPreferences.Load(preferences, owner);
            var reconciled = ChooseOwnSelectionPreferences.Reconcile(
                saved, resourceOptions.Select(option => option.Id),
                skillOptions.Select(option => option.Id));
            ChooseOwnSelectionPreferences.Save(preferences, owner,
                reconciled.Selection);
            if (reconciled.RejectedCount > 0)
                logger.LogWarning(
                    "Native Choose My Own removed {RejectedCount} stale saved selections.",
                    reconciled.RejectedCount);
            _chooseOwn = new(resourceOptions, skillOptions,
                reconciled.Selection.ResourceIds.ToImmutableArray(),
                reconciled.Selection.SkillId,
                _chooseOwn?.ShowAllActivities ?? false,
                reconciled.RejectedCount > 0
                    ? "NativeDashboard_SelectionUnavailable" : null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Native Choose My Own selectors could not be loaded.");
            if (generation == Volatile.Read(ref _chooseOwnGeneration)
                && userScope.IsCurrent(stamp)
                && TryCurrentUser(out var current) && current == owner)
                _chooseOwn = new([], [], [], null,
                    ErrorKey: "NativeDashboard_ChooseOwnUnavailable");
        }
    }
}
