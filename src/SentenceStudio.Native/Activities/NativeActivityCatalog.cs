using System.Collections.Immutable;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native;

/// <summary>
/// One native learning activity. <see cref="Route"/> is the source
/// Choose My Own tile id (Index.razor tile list) and the stable key heads use
/// to pick a screen; <see cref="PlanTypes"/> are the Today's Plan types that
/// open it (PlanActivityPresentation.Route()). The first plan type is the
/// timer/ad-hoc row type; an empty list (Word Association) means a Choose My
/// Own-only page that starts no timer. <see cref="TimerRecordsSkill"/> mirrors whether the
/// source page passes its skill to ActivityTimer.StartSession (Matching,
/// NumberDrill and VideoWatching pass null). <see cref="PlanOnly"/> marks a
/// page reachable only from a plan card (Video Watching has no Choose My Own
/// tile), so a Choose My Own launch of it is refused.
/// </summary>
public sealed record NativeActivityDefinition(
    string Route, ImmutableArray<PlanActivityType> PlanTypes, bool TimerRecordsSkill = true,
    bool PlanOnly = false)
{
    public PlanActivityType? TimerType => PlanTypes.IsDefaultOrEmpty ? null : PlanTypes[0];
}

/// <summary>
/// Registry of activities that have a working native screen. To add an
/// activity, append one definition here; plan cards and Choose My Own tiles
/// for every other route/type keep their disabled presentation. The Vocabulary
/// Quiz keeps its dedicated launch path and is not listed here.
/// <para>
/// Presenter recipe (Cloze, Translation and Shadowing are the references):
/// Back/Exit must work at once, even while an AI call is slow or hung, and
/// must always stop and save the timer.
/// <list type="bullet">
/// <item>Never await AI, speech or other network work while holding the
/// presenter gate. Load content through <see cref="NativeActivityLoad"/>:
/// Begin under the gate, await off the gate with the ticket token, then
/// re-take the gate with <see cref="NativeActivityExit.EnterAsync"/> and apply
/// only when it returns true and the ticket is current.</item>
/// <item>Back/Exit uses <see cref="NativeActivityExit"/>: Begin, then cancel
/// in-flight work, then wait on the gate, publish the destination, release the
/// gate and End. Once Exit has begun no continuation may return or publish a
/// non-Exit state: a cancelled continuation returns
/// <see cref="NativeActivityExit.StateAsync{T}"/>, and every other one re-enters
/// through EnterAsync, which waits for Exit to settle. Do not hand-roll a
/// completion source for this.</item>
/// <item>Background work a command starts (audio preparation, grading) uses a
/// presenter-owned token, not the caller's, and re-takes the gate through
/// <see cref="NativeActivityExit.EnterAsync"/> (it always returns holding the
/// gate) so its busy flag is always cleared.</item>

/// <item>Write UserActivity rows with <see cref="NativeUserActivity.Create"/>
/// (UTC instants, explicit owner).</item>
/// <item>Heads: Android resolves the presenter from the per-launch activity
/// scope and opens it outside Execute's Busy gate; iOS opens it outside the
/// controller's Run gate. Back stays enabled while the activity loads.</item>
/// </list>
/// </para>
/// </summary>
public static class NativeActivityCatalog
{
    public const string VocabularyMatching = "vocab-matching";
    public const string Cloze = "cloze";
    public const string Translation = "translation";
    public const string NumberDrill = "numberdrill";
    public const string Writing = "writing";
    public const string Reading = "reading";
    public const string Shadowing = "shadowing";
    public const string HowDoYouSay = "how-do-you-say";
    public const string WordAssociation = "word-association";
    public const string Conversation = "conversation";
    public const string Diary = "diary";
    public const string VideoWatching = "video-watching";

    /// <summary>
    /// Flashcard Preview (/flashcard-activity, activities.md 16) opens only from
    /// the Dashboard insight "Preview plan vocabulary"
    /// (<see cref="NativeActivityLaunchService.FromPlanPreview"/>). It is not a
    /// plan type or a Choose My Own tile and starts no timer, so it is
    /// deliberately not listed in <see cref="Implemented"/>.
    /// </summary>
    public const string FlashcardPreview = "flashcard-activity";
    public const string Scene = "scene";
    public const string MinimalPairs = "minimal-pairs";
    public const string DailyReview = "daily-review";
    public const string Conjugation = "conjugation";

    public static ImmutableArray<NativeActivityDefinition> Implemented { get; } =
    [
        new(VocabularyMatching, [PlanActivityType.VocabularyGame], TimerRecordsSkill: false),
        new(Cloze, [PlanActivityType.Cloze]),
        new(Translation, [PlanActivityType.Translation]),
        new(NumberDrill, [PlanActivityType.NumberDrill], TimerRecordsSkill: false),
        new(Writing, [PlanActivityType.Writing]),
        new(Reading, [PlanActivityType.Reading]),
        // No dedicated Listening page: plan type Listening shares the Shadowing UI.
        new(Shadowing, [PlanActivityType.Shadowing, PlanActivityType.Listening]),
        // Choose My Own only: no plan type, and the source starts no timer.
        new(HowDoYouSay, [], TimerRecordsSkill: false),
        // Choose My Own tile only: no plan type, and the source starts no timer.
        new(WordAssociation, []),
        new(Conversation, [PlanActivityType.Conversation]),
        // Diary is a Choose My Own tile only: no plan type and no timer (activities.md 17).
        new(Diary, [], TimerRecordsSkill: false),
        // Plan card only (activities.md 11): not a Choose My Own tile; the source passes no skill.
        new(VideoWatching, [PlanActivityType.VideoWatching], TimerRecordsSkill: false, PlanOnly: true),
        new(Scene, [PlanActivityType.SceneDescription]),
        // Minimal Pairs: Choose My Own tile (the source sidebar item has no native
        // counterpart); no plan type, timer or progress (activities.md 15).
        new(MinimalPairs, [], TimerRecordsSkill: false),
        // Both choose their own words, so neither takes a resource or skill (docs/daily-review-plan.md).
        new(DailyReview, [PlanActivityType.DailyReview], TimerRecordsSkill: false),
        new(Conjugation, [PlanActivityType.Conjugation], TimerRecordsSkill: false),
    ];

    public static NativeActivityDefinition? ForRoute(string? route) =>
        Implemented.FirstOrDefault(definition =>
            string.Equals(definition.Route, route, StringComparison.Ordinal));

    public static NativeActivityDefinition? ForPlanType(PlanActivityType type) =>
        Implemented.FirstOrDefault(definition => definition.PlanTypes.Contains(type));

    public static bool IsImplemented(string? route) => ForRoute(route) is not null;

    public static bool IsImplemented(PlanActivityType type) => ForPlanType(type) is not null;

    /// <summary>
    /// Source Index.razor:1055-1064 omits the resource for these plan types and
    /// PlanConverter sets DueOnly=true for them (vocabulary-driven).
    /// </summary>
    public static bool IsVocabularyDriven(PlanActivityType type) => type is
        PlanActivityType.VocabularyReview or PlanActivityType.VocabularyGame
        or PlanActivityType.Cloze or PlanActivityType.NumberDrill
        or PlanActivityType.DailyReview or PlanActivityType.Conjugation;

    /// <summary>
    /// Source NavigateToActivity (Index.razor:1273-1320) passes every selected
    /// resource for these tiles and only the first selected resource otherwise.
    /// </summary>
    public static bool TakesResourceList(string route) => route is
        "vocab-quiz" or VocabularyMatching or WordAssociation;
}

/// <summary>
/// Owner, date, plan item and source launch context travel together
/// (activities.md 1.1). PlanItemId is null for Choose My Own, which records an
/// ad-hoc DailyPlanCompletion row. TimerResourceId is what the owner-validated
/// timer checks against the plan row (or stores on the ad-hoc row); it can
/// differ from ResourceIds because vocabulary-driven plan launches omit the
/// resource for content selection. ActivityType is the plan card's own type
/// (one route can serve several plan types, e.g. Shadowing and Listening); the
/// owner-validated timer must start with it or the plan row is refused. QuickPass opens Daily
/// Review's short pass over today's misses instead of the day's session.
/// </summary>
public sealed record NativeActivityLaunch(
    string Route,
    string UserId,
    DateOnly PlanDate,
    string? PlanItemId,
    ImmutableArray<string> ResourceIds,
    string? SkillId,
    ImmutableArray<string> FocusVocabularyIds,
    bool DueOnly,
    string? TimerResourceId,
    PlanActivityType? ActivityType = null,
    string? ScenarioId = null,
    string? Language = null,
    bool QuickPass = false)
{
    public bool IsPlanItem => !string.IsNullOrWhiteSpace(PlanItemId);
}
