using System.Collections.Immutable;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native;

/// <summary>
/// Where an activity sits in the Study screen's filter (the designer's grouping). The members and
/// their order are <see cref="StudyActivityGroup"/>'s: the two are cast into each other.
/// </summary>
public enum NativeActivityGroup { Recognize, Understand, Build, Express, OpenPractice }

/// <summary>
/// The Activities card's filter: everything, today's plan steps, or one group. The members and
/// their order are <see cref="StudyActivityFilter"/>'s: the two are cast into each other.
/// </summary>
public enum NativeStudyFilter { All, TodaysPlan, Recognize, Understand, Build, Express }

/// <summary>One activity tile. Which ones take the focus's content is <see cref="StudyTile"/>'s rule.</summary>
public sealed record NativeStudyTile(string Route, string LabelKey, NativeActivityGroup Group)
{
    public bool UsesFocusContent => Shared.UsesFocusContent;

    private StudyTile Shared => new(Route, LabelKey, (StudyActivityGroup)Group);
}

/// <summary>
/// A plan step as its tile shows it: the step's number in the plan's order, how far it is
/// (0 to 1, by the measure the plan keeps), whether it is the step to do next, and whether it
/// is done. <see cref="IsResume"/> is the next step when it is partly done.
/// </summary>
public sealed record NativePlanMark(NativePlanCard Card, int Step, double Fraction, bool IsNext, bool IsDone)
{
    public bool IsResume => IsNext && Card.MinutesSpent > 0;

    /// <summary>Past the study time: shown muted, can be done, and in no total.</summary>
    public bool IsExtra => Card.IsExtra;
}

/// <summary>
/// The content today's plan chose, as the Guided card shows it and as a tile outside the plan
/// launches with: the plan's resources in plan order and its skill.
/// </summary>
public sealed record NativeGuidedContent(
    ImmutableArray<string> ResourceIds, ImmutableArray<string> ResourceTitles, string? SkillId)
{
    public static NativeGuidedContent None { get; } = new([], [], null);
    public bool IsEmpty => ResourceIds.IsDefaultOrEmpty && SkillId is null;
}

/// <summary>
/// The rules of the Study screen that do not depend on a platform, as the native heads read them.
/// The rules themselves are <see cref="StudyBoardRules"/> in Shared, which the web and MAUI
/// apps read too; this class maps them onto the native presenter's types.
/// </summary>
public static class NativeStudyBoard
{
    public const string QuizRoute = StudyBoardRules.QuizRoute;

    public static ImmutableArray<NativeStudyTile> Tiles { get; } =
        [.. StudyBoardRules.Tiles.Select(tile => new NativeStudyTile(tile.Route, tile.LabelKey, (NativeActivityGroup)tile.Group))];

    /// <summary>The tile a plan step marks (<see cref="StudyBoardRules.TileRoute"/>).</summary>
    public static string? TileRoute(PlanActivityType activity) => StudyBoardRules.TileRoute(activity);

    /// <summary>Today's plan as marks on tiles, keyed by tile route (<see cref="StudyBoardRules.Marks"/>).</summary>
    public static ImmutableDictionary<string, NativePlanMark> Marks(ImmutableArray<NativePlanCard> cards)
    {
        if (cards.IsDefaultOrEmpty)
            return ImmutableDictionary<string, NativePlanMark>.Empty.WithComparers(StringComparer.Ordinal);
        return StudyBoardRules.Marks(Steps(cards)).ToImmutableDictionary(
            pair => pair.Key,
            pair => new NativePlanMark(cards[pair.Value.Index], pair.Value.Number, pair.Value.Fraction,
                pair.Value.IsNext, pair.Value.IsDone),
            StringComparer.Ordinal);
    }

    /// <summary>How far a step is (<see cref="StudyBoardRules.Fraction"/>).</summary>
    public static double Fraction(NativePlanCard card) => StudyBoardRules.Fraction(Step(card));

    /// <summary>The planned minutes of the steps not yet done.</summary>
    public static int RemainingMinutes(ImmutableArray<NativePlanCard> cards) =>
        cards.IsDefaultOrEmpty ? 0 : StudyBoardRules.RemainingMinutes(Steps(cards));

    /// <summary>The steps done over all steps, as the collapsed Guided card shows them.</summary>
    public static (int Done, int Total) StepCount(ImmutableArray<NativePlanCard> cards) =>
        cards.IsDefaultOrEmpty ? (0, 0) : StudyBoardRules.StepCount(Steps(cards));

    /// <summary>The first step past the study time and the longer time that would plan it; null when there is none to offer.</summary>
    public static NativeStudyUpgrade? Upgrade(NativeDashboardState state)
    {
        if (state.Phase != NativePhase.Ready || state.SessionMinutes <= 0 || state.Cards.IsDefaultOrEmpty)
            return null;
        return StudyBoardRules.Upgrade(Steps(state.Cards), state.SessionMinutes, LearnerProfileOptions.SessionMinutes) is { } upgrade
            ? new(state.Cards.First(card => card.Id == upgrade.Step.Id), state.SessionMinutes, upgrade.Minutes) : null;
    }

    /// <summary>The same for one step: the shortest longer time that would plan it. Null for a step the plan holds.</summary>
    public static NativeStudyUpgrade? Upgrade(NativeDashboardState state, NativePlanCard card) =>
        state.Phase == NativePhase.Ready && state.SessionMinutes > 0 && !state.Cards.IsDefaultOrEmpty
        && StudyBoardRules.Upgrade(Steps(state.Cards), Step(card), state.SessionMinutes, LearnerProfileOptions.SessionMinutes) is { } upgrade
            ? new(card, state.SessionMinutes, upgrade.Minutes) : null;

    /// <summary>The filters offered: Today's plan only while Guided is in use.</summary>
    public static ImmutableArray<NativeStudyFilter> Filters(NativeDashboardMode focus) =>
        [.. StudyBoardRules.Filters(Focus(focus)).Select(filter => (NativeStudyFilter)filter)];

    /// <summary>The filter in effect for a focus: Today's plan reads as All in Self study.</summary>
    public static NativeStudyFilter Effective(NativeStudyFilter filter, NativeDashboardMode focus) =>
        (NativeStudyFilter)StudyBoardRules.Effective((StudyActivityFilter)filter, Focus(focus));

    /// <summary>The tiles a filter keeps, in their fixed order.</summary>
    public static ImmutableArray<NativeStudyTile> Visible(
        NativeStudyFilter filter, NativeDashboardMode focus, ImmutableDictionary<string, NativePlanMark> marks, string? language)
    {
        var kept = StudyBoardRules.Visible((StudyActivityFilter)filter, Focus(focus), marks.Keys, language);
        return [.. Tiles.Where(tile => kept.Any(shared => shared.Route == tile.Route))];
    }

    /// <summary>Whether a tile can start with the focus in use (<see cref="StudyBoardRules.IsAvailable"/>).</summary>
    public static bool IsAvailable(NativeStudyTile tile, NativeDashboardMode focus, NativeChooseOwnState? selfStudy,
        ImmutableDictionary<string, NativePlanMark>? marks = null, NativeGuidedContent? guided = null) =>
        StudyBoardRules.IsAvailable(
            new StudyTile(tile.Route, tile.LabelKey, (StudyActivityGroup)tile.Group), Focus(focus),
            hasPlanMark: marks?.ContainsKey(tile.Route) == true,
            planHasContent: guided is { IsEmpty: false },
            selfStudyHasChoice: selfStudy is { ErrorKey: null } chosen
                && (!chosen.SelectedResourceIds.IsDefaultOrEmpty || chosen.SelectedSkillId is not null));

    /// <summary>The plan's content (<see cref="StudyBoardRules.GuidedContent"/>).</summary>
    public static NativeGuidedContent GuidedContent(ImmutableArray<NativePlanCard> cards)
    {
        if (cards.IsDefaultOrEmpty)
            return NativeGuidedContent.None;
        var content = StudyBoardRules.GuidedContent(Steps(cards));
        return new(content.ResourceIds, content.ResourceTitles, content.SkillId);
    }

    /// <summary>Why the plan holds what it does (<see cref="StudyBoardRules.Explanation"/>); null when it says nothing.</summary>
    public static StudyPlanExplanation? Explanation(NativeDashboardState state) =>
        state.Phase != NativePhase.Ready ? null
        : StudyBoardRules.Explanation(state.Rationale, state.Narrative?.Story, state.Narrative?.FocusAreas,
            state.Narrative?.Resources?.Select(resource => (resource.Title, resource.SelectionReason)));

    /// <summary>
    /// The saved focus for an owner: Self study is kept only on the day it was chosen
    /// (<see cref="StudyBoardRules.FocusOnOpen"/>).
    /// </summary>
    public static NativeDashboardMode FocusOnOpen(string? saved, DateOnly today) =>
        StudyBoardRules.FocusOnOpen(saved, today) == StudyFocus.SelfStudy
            ? NativeDashboardMode.ChooseOwn
            : NativeDashboardMode.TodaysPlan;

    /// <summary>The stored value for a focus chosen on <paramref name="today"/>.</summary>
    public static string FocusValue(NativeDashboardMode focus, DateOnly today) =>
        StudyBoardRules.FocusValue(Focus(focus), today);

    /// <summary>The shared focus for a presenter mode.</summary>
    public static StudyFocus Focus(NativeDashboardMode mode) =>
        mode == NativeDashboardMode.ChooseOwn ? StudyFocus.SelfStudy : StudyFocus.Guided;

    private static StudyPlanStep Step(NativePlanCard card) => new(card.Id, card.Activity, card.EstimatedMinutes,
        card.MinutesSpent, card.IsCompleted, card.ResourceId, card.ResourceTitle, card.SkillId, card.IsExtra);

    private static StudyPlanStep[] Steps(ImmutableArray<NativePlanCard> cards) => [.. cards.Select(Step)];

    /// <summary>The languages the Study header offers (<see cref="StudyLanguageChoices.Languages"/>).</summary>
    public static ImmutableArray<string> Languages(
        string? current, string? profileLanguages, IEnumerable<string> resourceLanguages)
        => StudyLanguageChoices.Languages(current, profileLanguages, resourceLanguages);

    /// <summary>
    /// The languages the Study header's switch offers under "Add a language"
    /// (<see cref="StudyLanguageChoices.AddableLanguages"/>).
    /// </summary>
    public static ImmutableArray<string> AddableLanguages(
        IEnumerable<string> studyLanguages, string? nativeLanguage)
        => StudyLanguageChoices.AddableLanguages(studyLanguages, nativeLanguage);

    /// <summary>
    /// The resource key of a study language's name in the display language ("한국어" in
    /// Korean), or null for a stored name the app does not list, which is then shown as stored.
    /// </summary>
    public static string? LanguageNameKey(string? language) =>
        LearnerProfileOptions.LanguageNameKey(language);

}

/// <summary>
/// The Study page's start view (a learner, or a language, with nothing to study yet), as text,
/// the same on every native head. It offers the starter set and "create your own".
/// </summary>
public static class NativeStudyStart
{
    public const string AddLanguageKey = "Study_AddLanguage";

    /// <summary>The page title: "Welcome" for a learner with nothing at all, else the Study title.</summary>
    public static string PageTitleKey(NativeDashboardState state) =>
        state is { IsNewUser: true, StartLanguage: null } ? "Dashboard_Welcome" : "Nav_Study";

    /// <summary>"Start studying German", or the welcome title for a learner with nothing at all.</summary>
    public static string Title(NativeDashboardState state, Func<string, string> text) =>
        state.StartLanguage is { } language
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
                text("Dashboard_StartLanguageTitle"), LanguageName(language, text))
            : text("Dashboard_NewUserTitle");

    public static string Description(NativeDashboardState state, Func<string, string> text) =>
        state.StartLanguage is { } language
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture,
                text("Dashboard_StartLanguageDescription"), LanguageName(language, text))
            : text("Dashboard_NewUserDescription");

    private static string LanguageName(string language, Func<string, string> text) =>
        LearnerProfileOptions.LanguageNameKey(language) is { } key ? text(key) : language;
}
