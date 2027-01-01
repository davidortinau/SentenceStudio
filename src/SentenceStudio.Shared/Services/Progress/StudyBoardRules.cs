using System.Collections.Immutable;
using System.Globalization;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Services.Progress;

/// <summary>Where an activity sits in the Study page's filter (the designer's grouping).</summary>
public enum StudyActivityGroup { Recognize, Understand, Build, Express, OpenPractice }

/// <summary>The Activities card's filter: everything, today's plan steps, or one group.</summary>
public enum StudyActivityFilter { All, TodaysPlan, Recognize, Understand, Build, Express }

/// <summary>The focus in use on the Study page: today's plan (Guided) or the learner's own choice.</summary>
public enum StudyFocus { Guided, SelfStudy }

/// <summary>One activity tile. Open practice and Conjugation choose their own words, so they take no content.</summary>
public sealed record StudyTile(string Route, string LabelKey, StudyActivityGroup Group)
{
    public bool UsesFocusContent => Group != StudyActivityGroup.OpenPractice && Route != StudyBoardRules.ConjugationRoute;
}

/// <summary>A step of today's plan, as the Study page's rules need it.</summary>
public sealed record StudyPlanStep(
    string Id,
    PlanActivityType Activity,
    int EstimatedMinutes,
    int MinutesSpent,
    bool IsCompleted,
    string? ResourceId = null,
    string? ResourceTitle = null,
    string? SkillId = null,
    bool IsExtra = false);

/// <summary>
/// A plan step as its tile shows it: the step (its index in the plan), its number in the plan's
/// order, how far it is (0 to 1), whether it is the step to do next, and whether it is done.
/// <see cref="IsResume"/> is the next step when it is partly done.
/// </summary>
public sealed record StudyPlanMark(int Index, StudyPlanStep Step, int Number, double Fraction, bool IsNext, bool IsDone)
{
    public bool IsResume => IsNext && Step.MinutesSpent > 0;

    /// <summary>Past the session length: its number is muted, and a longer study time would plan it.</summary>
    public bool IsExtra => Step.IsExtra;
}

/// <summary>
/// The content today's plan chose, as the Guided card shows it and as a tile outside the plan
/// launches with: the plan's resources in plan order and its skill.
/// </summary>
public sealed record StudyGuidedContent(
    ImmutableArray<string> ResourceIds, ImmutableArray<string> ResourceTitles, string? SkillId)
{
    public static StudyGuidedContent None { get; } = new([], [], null);
    public bool IsEmpty => ResourceIds.IsDefaultOrEmpty && SkillId is null;
}

/// <summary>
/// Why today's plan holds what it does, as the Guided card's explanation shows it: the plan's
/// rationale, its story and focus areas, and the reason each resource was chosen.
/// </summary>
public sealed record StudyPlanExplanation(
    string? Rationale, string? Story, ImmutableArray<string> FocusAreas,
    ImmutableArray<StudyResourceReason> Resources);

/// <summary>A resource of the plan and the reason it was chosen.</summary>
public sealed record StudyResourceReason(string Title, string Reason);

/// <summary>
/// The rules of the Study page that do not depend on a platform, the same on every client (web,
/// MAUI, the native heads): which tiles there are and in what order, how today's plan marks them,
/// what the filter keeps, which tiles can start, and which focus the page opens on. The order
/// never changes with use, state or focus (Study dashboard redesign).
/// </summary>
public static class StudyBoardRules
{
    public const string QuizRoute = "vocab-quiz";
    public const string ReadingRoute = "reading";
    public const string VideoWatchingRoute = "video-watching";

    /// <summary>Wide enough for the focus column beside the Activities card; narrower stacks them.</summary>
    public const double SideBySideWidth = 700;

    /// <summary>How many Recent Self study rows the page shows.</summary>
    public const int RecentShown = 3;

    public const string DailyReviewRoute = "daily-review";
    public const string ConjugationRoute = "conjugation";

    public static ImmutableArray<StudyTile> Tiles { get; } =
    [
        new(DailyReviewRoute, "Activity_DailyReview", StudyActivityGroup.OpenPractice),
        new(QuizRoute, "Activity_VocabQuiz", StudyActivityGroup.Recognize),
        new("vocab-matching", "Activity_VocabMatching", StudyActivityGroup.Recognize),
        new("minimal-pairs", "Activity_MinimalPairs", StudyActivityGroup.Recognize),
        new(ReadingRoute, "Activity_Reading", StudyActivityGroup.Understand),
        new(VideoWatchingRoute, "Activity_VideoWatching", StudyActivityGroup.Understand),
        new(ConjugationRoute, "Activity_Conjugation", StudyActivityGroup.Build),
        new("cloze", "Activity_Cloze", StudyActivityGroup.Build),
        new("translation", "Activity_Translate", StudyActivityGroup.Build),
        new("how-do-you-say", "Activity_HowDoYouSay", StudyActivityGroup.Build),
        new("word-association", "Activity_WordAssociation", StudyActivityGroup.Build),
        new("writing", "Activity_Writing", StudyActivityGroup.Express),
        new("diary", "Activity_Diary", StudyActivityGroup.Express),
        new("shadowing", "Activity_Shadowing", StudyActivityGroup.Express),
        new("conversation", "Activity_Conversation", StudyActivityGroup.OpenPractice),
        new("scene", "Activity_DescribeScene", StudyActivityGroup.OpenPractice),
        new("numberdrill", "Activity_NumberDrill", StudyActivityGroup.OpenPractice),
    ];

    /// <summary>The tile with this route, or null.</summary>
    public static StudyTile? Tile(string? route) =>
        Tiles.FirstOrDefault(tile => string.Equals(tile.Route, route, StringComparison.Ordinal));

    /// <summary>
    /// The tile a plan step marks. The plan's own names are not tiles: Vocabulary Review is the
    /// quiz, Listening opens Shadowing and Vocabulary Game opens Matching.
    /// </summary>
    public static string? TileRoute(PlanActivityType activity) => activity switch
    {
        PlanActivityType.VocabularyReview => QuizRoute,
        PlanActivityType.VocabularyGame => "vocab-matching",
        PlanActivityType.Reading => ReadingRoute,
        PlanActivityType.VideoWatching => VideoWatchingRoute,
        PlanActivityType.Cloze => "cloze",
        PlanActivityType.Translation => "translation",
        PlanActivityType.Writing => "writing",
        PlanActivityType.Listening or PlanActivityType.Shadowing => "shadowing",
        PlanActivityType.Conversation => "conversation",
        PlanActivityType.SceneDescription => "scene",
        PlanActivityType.NumberDrill => "numberdrill",
        PlanActivityType.DailyReview => DailyReviewRoute,
        PlanActivityType.Conjugation => ConjugationRoute,
        _ => null,
    };

    /// <summary>
    /// Today's plan as marks on tiles, keyed by tile route. The first step not done is the next
    /// one. Two plan steps can open the same tile (Listening and Shadowing both open Shadowing):
    /// the tile then carries its first step not yet done, or its last step once all are, so every
    /// step is reached from its tile in turn.
    /// </summary>
    public static ImmutableDictionary<string, StudyPlanMark> Marks(IReadOnlyList<StudyPlanStep>? steps)
    {
        var marks = ImmutableDictionary.CreateBuilder<string, StudyPlanMark>(StringComparer.Ordinal);
        if (steps is null || steps.Count == 0)
            return marks.ToImmutable();
        // A step past the session length is never the next one: the plan is done without it.
        var next = steps.FirstOrDefault(step => !step.IsCompleted && !step.IsExtra)?.Id;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            if (TileRoute(step.Activity) is not { } route)
                continue;
            // A step already on the tile stays unless it is done and this one is not, or both
            // are done (the later one then shows).
            if (marks.TryGetValue(route, out var held) && !held.IsDone)
                continue;
            marks[route] = new(index, step, index + 1, Fraction(step), step.Id == next, step.IsCompleted);
        }
        return marks.ToImmutable();
    }

    /// <summary>
    /// How far a step is: done is all of it; otherwise the minutes spent against the minutes
    /// planned, short of the whole until the plan says the step is done.
    /// </summary>
    public static double Fraction(StudyPlanStep step) =>
        step.IsCompleted ? 1
        : step.EstimatedMinutes <= 0 ? 0
        : Math.Clamp((double)step.MinutesSpent / step.EstimatedMinutes, 0, 0.99);

    /// <summary>The planned minutes of the steps not yet done.</summary>
    public static int RemainingMinutes(IReadOnlyList<StudyPlanStep>? steps) =>
        steps is null ? 0 : steps.Where(step => !step.IsCompleted && !step.IsExtra).Sum(step => Math.Max(0, step.EstimatedMinutes));

    /// <summary>The steps done over all steps, as the collapsed Guided card shows them.</summary>
    public static (int Done, int Total) StepCount(IReadOnlyList<StudyPlanStep>? steps) =>
        steps is null ? (0, 0) : (steps.Count(step => step.IsCompleted && !step.IsExtra), steps.Count(step => !step.IsExtra));

    /// <summary>
    /// The step past the study time that the shortest longer time would plan, and that time. The
    /// quiz takes whatever is left, so it fits before a step with a fixed length does. Null when
    /// there is no such step or no longer time is offered.
    /// </summary>
    public static (StudyPlanStep Step, int Minutes)? Upgrade(IReadOnlyList<StudyPlanStep>? steps, int sessionMinutes, IEnumerable<int> offered)
    {
        var longer = offered.Where(minutes => minutes > sessionMinutes).Order().ToArray();
        if (steps is null || longer.Length == 0)
            return null;
        return steps.Where(step => step.IsExtra && !step.IsCompleted)
            .Select(step => (Step: step, Needs: Needs(steps, step, LeastQuizMinutes)))
            .Select(extra => ((StudyPlanStep Step, int Minutes)?)(extra.Step, longer.FirstOrDefault(minutes => minutes >= extra.Needs)))
            .Where(extra => extra!.Value.Minutes > 0)
            .MinBy(extra => extra!.Value.Item2);
    }

    /// <summary>The same for one of them with all its minutes, whether or not another would fit sooner. Null too when no time offered is long enough.</summary>
    public static (StudyPlanStep Step, int Minutes)? Upgrade(IReadOnlyList<StudyPlanStep> steps, StudyPlanStep step, int sessionMinutes,
        IEnumerable<int> offered) => step.IsExtra && offered.Where(minutes => minutes > sessionMinutes && minutes >= Needs(steps, step, step.EstimatedMinutes))
            .Order().FirstOrDefault() is > 0 and var longer ? (step, longer) : null;

    /// <summary>
    /// The study time at which the planner has room for a step past it. With more time the steps
    /// before it take more first: the quiz all the minutes it wants, and the others a full block.
    /// </summary>
    private static int Needs(IReadOnlyList<StudyPlanStep> steps, StudyPlanStep extra, int quizMinutes)
    {
        var planned = steps.Where(step => !step.IsExtra).Sum(step => step.EstimatedMinutes);
        if (extra.Activity == PlanActivityType.VocabularyReview)
            return planned + quizMinutes;
        var quiz = steps.Where(step => step.IsExtra && step.Activity == PlanActivityType.VocabularyReview).Sum(step => step.EstimatedMinutes);
        var grows = steps.Where(step => !step.IsExtra && step.Activity is not (PlanActivityType.VocabularyReview or PlanActivityType.DailyReview))
            .Sum(step => Math.Max(0, BlockMinutes - step.EstimatedMinutes));
        return planned + quiz + grows + extra.EstimatedMinutes;
    }

    /// <summary>A step's minutes when nothing limits them (DeterministicPlanBuilder's block).</summary>
    private const int BlockMinutes = 10;

    /// <summary>Fewer minutes than this is no quiz.</summary>
    public const int LeastQuizMinutes = 3;


    /// <summary>The filters offered: Today's plan only while Guided is in use.</summary>
    public static ImmutableArray<StudyActivityFilter> Filters(StudyFocus focus) =>
        focus == StudyFocus.Guided
            ? [StudyActivityFilter.All, StudyActivityFilter.TodaysPlan, StudyActivityFilter.Recognize,
               StudyActivityFilter.Understand, StudyActivityFilter.Build, StudyActivityFilter.Express]
            : [StudyActivityFilter.All, StudyActivityFilter.Recognize, StudyActivityFilter.Understand,
               StudyActivityFilter.Build, StudyActivityFilter.Express];

    /// <summary>
    /// The filter in effect for a focus: Today's plan means nothing in Self study, so it reads as
    /// All there.
    /// </summary>
    public static StudyActivityFilter Effective(StudyActivityFilter filter, StudyFocus focus) =>
        filter == StudyActivityFilter.TodaysPlan && focus != StudyFocus.Guided ? StudyActivityFilter.All : filter;

    /// <summary>
    /// The tiles a filter keeps, in their fixed order. <paramref name="plannedRoutes"/> are the
    /// routes today's plan marks (the keys of <see cref="Marks"/>). Conjugation is left out for a
    /// <paramref name="language"/> without form rules, where it could only say so.
    /// </summary>
    public static ImmutableArray<StudyTile> Visible(
        StudyActivityFilter filter, StudyFocus focus, IEnumerable<string> plannedRoutes, string? language) =>
        [.. Kept(filter, focus, plannedRoutes).Where(tile => tile.Route != ConjugationRoute
            || string.IsNullOrWhiteSpace(language) || DailyReviewRules.HasForms(language))];

    private static ImmutableArray<StudyTile> Kept(StudyActivityFilter filter, StudyFocus focus, IEnumerable<string> plannedRoutes) =>
        Effective(filter, focus) switch
        {
            StudyActivityFilter.All => Tiles,
            StudyActivityFilter.TodaysPlan => [.. Tiles.Where(tile => plannedRoutes.Contains(tile.Route, StringComparer.Ordinal))],
            StudyActivityFilter.Recognize => [.. Tiles.Where(tile => tile.Group == StudyActivityGroup.Recognize)],
            StudyActivityFilter.Understand => [.. Tiles.Where(tile => tile.Group == StudyActivityGroup.Understand)],
            StudyActivityFilter.Build => [.. Tiles.Where(tile => tile.Group == StudyActivityGroup.Build)],
            StudyActivityFilter.Express => [.. Tiles.Where(tile => tile.Group == StudyActivityGroup.Express)],
            _ => Tiles,
        };

    /// <summary>
    /// Whether a tile can start with the focus in use. Open practice tiles take no content and
    /// always start. Under Guided a content tile starts when it is a plan step, or when the plan
    /// has content to lend it; under Self study a skill or a resource alone is enough, and
    /// nothing chosen leaves the content tiles off, except those that then ask for a resource
    /// (<see cref="ActivityResources"/>).
    /// </summary>
    public static bool IsAvailable(StudyTile tile, StudyFocus focus, bool hasPlanMark, bool planHasContent,
        bool selfStudyHasChoice) =>
        !tile.UsesFocusContent || ActivityResources.Asks(tile.Route)
        || (focus == StudyFocus.Guided ? hasPlanMark || planHasContent : selfStudyHasChoice);

    /// <summary>
    /// The plan's content: its resources in plan order (each once) with the titles the plan
    /// read, and the first skill a step names.
    /// </summary>
    public static StudyGuidedContent GuidedContent(IReadOnlyList<StudyPlanStep>? steps)
    {
        if (steps is null || steps.Count == 0)
            return StudyGuidedContent.None;
        var ids = ImmutableArray.CreateBuilder<string>();
        var titles = ImmutableArray.CreateBuilder<string>();
        foreach (var step in steps)
        {
            if (string.IsNullOrWhiteSpace(step.ResourceId) || ids.Contains(step.ResourceId))
                continue;
            ids.Add(step.ResourceId);
            titles.Add(step.ResourceTitle ?? string.Empty);
        }
        var skill = steps.Select(step => step.SkillId).FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        return new(ids.ToImmutable(), titles.ToImmutable(), skill);
    }

    /// <summary>
    /// The Guided card's line on today's words, new and to review as the header's pill counts them; null for none.
    /// </summary>
    /// <param name="text">The client's own lookup of a text key.</param>
    /// <param name="newWords">The plan's insight, which a stored plan keeps.</param>
    /// <param name="reviewWords">As <paramref name="newWords"/>.</param>
    /// <param name="due">The review step's own count, for a plan without an insight. A stored plan has lost it.</param>
    public static string? GuidedWords(Func<string, string> text, int? newWords, int? reviewWords, int? due)
    {
        var (fresh, review) = (newWords ?? 0, reviewWords ?? 0);
        if (fresh <= 0 && review <= 0)
            review = due ?? 0;
        var counted = new DailyReviewText(text);
        return (fresh, review) switch
        {
            ( > 0, > 0) => counted.Count("Study_NewAndReviewWords", fresh, review),
            ( > 0, _) => counted.Count("Study_NewWords", fresh),
            (_, > 0) => counted.Count("Study_WordsInReview", review),
            _ => null,
        };
    }

    /// <summary>
    /// The plan's explanation, or null when it carries no rationale, story, focus area or
    /// resource reason, so a client shows its button only when there is something to say.
    /// </summary>
    public static StudyPlanExplanation? Explanation(
        string? rationale, string? story, IEnumerable<string>? focusAreas,
        IEnumerable<(string Title, string Reason)>? resources)
    {
        static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        var areas = (focusAreas ?? []).Select(Clean).OfType<string>().ToImmutableArray();
        var reasons = (resources ?? [])
            .Where(resource => Clean(resource.Reason) is not null)
            .Select(resource => new StudyResourceReason(resource.Title, resource.Reason.Trim()))
            .ToImmutableArray();
        var explanation = new StudyPlanExplanation(Clean(rationale), Clean(story), areas, reasons);
        return explanation.Rationale is null && explanation.Story is null && areas.IsEmpty && reasons.IsEmpty
            ? null : explanation;
    }

    /// <summary>
    /// The focus the page opens on: Self study is kept only on the day it was chosen, so the page
    /// opens on Guided each new day. <paramref name="saved"/> is the stored value,
    /// "ChooseOwn@yyyy-MM-dd" for Self study.
    /// </summary>
    public static StudyFocus FocusOnOpen(string? saved, DateOnly today) =>
        saved is { } value && value.StartsWith(SelfStudyPrefix, StringComparison.Ordinal)
        && DateOnly.TryParseExact(value[SelfStudyPrefix.Length..], "yyyy-MM-dd", out var day)
        && day == today
            ? StudyFocus.SelfStudy
            : StudyFocus.Guided;

    /// <summary>The stored value for a focus chosen on <paramref name="today"/>.</summary>
    public static string FocusValue(StudyFocus focus, DateOnly today) =>
        focus == StudyFocus.SelfStudy
            ? SelfStudyPrefix + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "TodaysPlan";

    /// <summary>The plan's steps as the rules read them.</summary>
    public static ImmutableArray<StudyPlanStep> Steps(TodaysPlan? plan) =>
        plan?.Items is not { } items ? []
        : [.. items.Select(item => new StudyPlanStep(item.Id, item.ActivityType, item.EstimatedMinutes,
            item.MinutesSpent, item.IsCompleted, item.ResourceId, item.ResourceTitle, item.SkillId, PlanStepTypes.IsExtra(item.Priority)))];

    /// <summary>
    /// Days between when a Recent combination was last used and today, on the learner's
    /// calendar: 0 today, 1 yesterday.
    /// </summary>
    public static int DaysSince(DateOnly studied, DateOnly today) => Math.Max(0, today.DayNumber - studied.DayNumber);

    private const string SelfStudyPrefix = "ChooseOwn@";
}
