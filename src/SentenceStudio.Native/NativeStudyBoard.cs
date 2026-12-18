using System.Collections.Immutable;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native;

/// <summary>Where an activity sits in the Study screen's filter (the designer's grouping).</summary>
public enum NativeActivityGroup { Recognize, Understand, Build, Express, OpenPractice }

/// <summary>The Activities card's filter: everything, today's plan steps, or one group.</summary>
public enum NativeStudyFilter { All, TodaysPlan, Recognize, Understand, Build, Express }

/// <summary>One activity tile. Open practice tiles do not take the focus's content.</summary>
public sealed record NativeStudyTile(string Route, string LabelKey, NativeActivityGroup Group)
{
    public bool UsesFocusContent => Group != NativeActivityGroup.OpenPractice;
}

/// <summary>
/// A plan step as its tile shows it: the step's number in the plan's order, how far it is
/// (0 to 1, by the measure the plan keeps), whether it is the step to do next, and whether it
/// is done. <see cref="IsResume"/> is the next step when it is partly done.
/// </summary>
public sealed record NativePlanMark(NativePlanCard Card, int Step, double Fraction, bool IsNext, bool IsDone)
{
    public bool IsResume => IsNext && Card.MinutesSpent > 0;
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
/// The rules of the Study screen that do not depend on a platform: which tiles there are and in
/// what order, how today's plan marks them, what the filter keeps, and which tiles can start.
/// The order never changes with use, state or focus (Study dashboard redesign).
/// </summary>
public static class NativeStudyBoard
{
    public const string QuizRoute = "vocab-quiz";

    public static ImmutableArray<NativeStudyTile> Tiles { get; } =
    [
        new(QuizRoute, "Activity_VocabQuiz", NativeActivityGroup.Recognize),
        new(NativeActivityCatalog.VocabularyMatching, "Activity_VocabMatching", NativeActivityGroup.Recognize),
        new(NativeActivityCatalog.MinimalPairs, "Activity_MinimalPairs", NativeActivityGroup.Recognize),
        new(NativeActivityCatalog.Reading, "Activity_Reading", NativeActivityGroup.Understand),
        new(NativeActivityCatalog.VideoWatching, "Activity_VideoWatching", NativeActivityGroup.Understand),
        new(NativeActivityCatalog.Cloze, "Activity_Cloze", NativeActivityGroup.Build),
        new(NativeActivityCatalog.Translation, "Activity_Translate", NativeActivityGroup.Build),
        new(NativeActivityCatalog.HowDoYouSay, "Activity_HowDoYouSay", NativeActivityGroup.Build),
        new(NativeActivityCatalog.WordAssociation, "Activity_WordAssociation", NativeActivityGroup.Build),
        new(NativeActivityCatalog.Writing, "Activity_Writing", NativeActivityGroup.Express),
        new(NativeActivityCatalog.Diary, "Activity_Diary", NativeActivityGroup.Express),
        new(NativeActivityCatalog.Shadowing, "Activity_Shadowing", NativeActivityGroup.Express),
        new(NativeActivityCatalog.Conversation, "Activity_Conversation", NativeActivityGroup.OpenPractice),
        new(NativeActivityCatalog.Scene, "Activity_DescribeScene", NativeActivityGroup.OpenPractice),
        new(NativeActivityCatalog.NumberDrill, "Activity_NumberDrill", NativeActivityGroup.OpenPractice),
    ];

    /// <summary>
    /// The tile a plan step marks. The plan's own names are not tiles: Vocabulary Review is the
    /// quiz, and the catalogue routes the rest (Listening opens Shadowing, Vocabulary Game
    /// opens Matching).
    /// </summary>
    public static string? TileRoute(PlanActivityType activity) =>
        activity == PlanActivityType.VocabularyReview
            ? QuizRoute
            : NativeActivityCatalog.ForPlanType(activity)?.Route;

    /// <summary>
    /// Today's plan as marks on tiles, keyed by tile route. The first step not done is the next
    /// one. Two plan steps can open the same tile (Listening and Shadowing both open Shadowing):
    /// the tile then carries its first step not yet done, or its last step once all are, so every
    /// step is reached from its tile in turn.
    /// </summary>
    public static ImmutableDictionary<string, NativePlanMark> Marks(ImmutableArray<NativePlanCard> cards)
    {
        var marks = ImmutableDictionary.CreateBuilder<string, NativePlanMark>(StringComparer.Ordinal);
        if (cards.IsDefaultOrEmpty)
            return marks.ToImmutable();
        var next = cards.FirstOrDefault(card => !card.IsCompleted)?.Id;
        for (var index = 0; index < cards.Length; index++)
        {
            var card = cards[index];
            if (TileRoute(card.Activity) is not { } route)
                continue;
            // A step already on the tile stays unless it is done and this one is not, or both
            // are done (the later one then shows).
            if (marks.TryGetValue(route, out var held) && !held.IsDone)
                continue;
            marks[route] = new(card, index + 1, Fraction(card), card.Id == next, card.IsCompleted);
        }
        return marks.ToImmutable();
    }


    /// <summary>
    /// How far a step is: done is all of it; otherwise the minutes spent against the minutes
    /// planned, short of the whole until the plan says the step is done.
    /// </summary>
    public static double Fraction(NativePlanCard card) =>
        card.IsCompleted ? 1
        : card.EstimatedMinutes <= 0 ? 0
        : Math.Clamp((double)card.MinutesSpent / card.EstimatedMinutes, 0, 0.99);

    /// <summary>The planned minutes of the steps not yet done.</summary>
    public static int RemainingMinutes(ImmutableArray<NativePlanCard> cards) =>
        cards.IsDefaultOrEmpty ? 0
        : cards.Where(card => !card.IsCompleted).Sum(card => Math.Max(0, card.EstimatedMinutes));

    /// <summary>The steps done over all steps, as the collapsed Guided card shows them.</summary>
    public static (int Done, int Total) StepCount(ImmutableArray<NativePlanCard> cards) =>
        cards.IsDefaultOrEmpty ? (0, 0) : (cards.Count(card => card.IsCompleted), cards.Length);

    /// <summary>
    /// The filters offered: Today's plan only while Guided is in use.
    /// </summary>
    public static ImmutableArray<NativeStudyFilter> Filters(NativeDashboardMode focus) =>
        focus == NativeDashboardMode.TodaysPlan
            ? [NativeStudyFilter.All, NativeStudyFilter.TodaysPlan, NativeStudyFilter.Recognize,
               NativeStudyFilter.Understand, NativeStudyFilter.Build, NativeStudyFilter.Express]
            : [NativeStudyFilter.All, NativeStudyFilter.Recognize, NativeStudyFilter.Understand,
               NativeStudyFilter.Build, NativeStudyFilter.Express];

    /// <summary>
    /// The filter in effect for a focus: Today's plan means nothing in Self study, so it reads as
    /// All there.
    /// </summary>
    public static NativeStudyFilter Effective(NativeStudyFilter filter, NativeDashboardMode focus) =>
        filter == NativeStudyFilter.TodaysPlan && focus != NativeDashboardMode.TodaysPlan
            ? NativeStudyFilter.All : filter;

    /// <summary>The tiles a filter keeps, in their fixed order.</summary>
    public static ImmutableArray<NativeStudyTile> Visible(
        NativeStudyFilter filter, NativeDashboardMode focus, ImmutableDictionary<string, NativePlanMark> marks) =>
        Effective(filter, focus) switch
        {
            NativeStudyFilter.All => Tiles,
            NativeStudyFilter.TodaysPlan => [.. Tiles.Where(tile => marks.ContainsKey(tile.Route))],
            NativeStudyFilter.Recognize => [.. Tiles.Where(tile => tile.Group == NativeActivityGroup.Recognize)],
            NativeStudyFilter.Understand => [.. Tiles.Where(tile => tile.Group == NativeActivityGroup.Understand)],
            NativeStudyFilter.Build => [.. Tiles.Where(tile => tile.Group == NativeActivityGroup.Build)],
            NativeStudyFilter.Express => [.. Tiles.Where(tile => tile.Group == NativeActivityGroup.Express)],
            _ => Tiles,
        };

    /// <summary>
    /// Whether a tile can start with the focus in use. Open practice tiles take no content and
    /// always start. Under Guided a content tile starts when it is a plan step, or when the plan
    /// has content to lend it; under Self study a skill or a resource alone is enough, and
    /// nothing chosen leaves the content tiles off.
    /// </summary>
    public static bool IsAvailable(NativeStudyTile tile, NativeDashboardMode focus, NativeChooseOwnState? selfStudy,
        ImmutableDictionary<string, NativePlanMark>? marks = null, NativeGuidedContent? guided = null) =>
        !tile.UsesFocusContent
        || (focus == NativeDashboardMode.TodaysPlan
            ? marks?.ContainsKey(tile.Route) == true || guided is { IsEmpty: false }
            : selfStudy is { ErrorKey: null } chosen
              && (!chosen.SelectedResourceIds.IsDefaultOrEmpty || chosen.SelectedSkillId is not null));

    /// <summary>
    /// The plan's content: its resources in plan order (each once) with the titles the plan
    /// read, and the first skill a step names.
    /// </summary>
    public static NativeGuidedContent GuidedContent(ImmutableArray<NativePlanCard> cards)
    {
        if (cards.IsDefaultOrEmpty)
            return NativeGuidedContent.None;
        var ids = ImmutableArray.CreateBuilder<string>();
        var titles = ImmutableArray.CreateBuilder<string>();
        foreach (var card in cards)
        {
            if (string.IsNullOrWhiteSpace(card.ResourceId) || ids.Contains(card.ResourceId))
                continue;
            ids.Add(card.ResourceId);
            titles.Add(card.ResourceTitle ?? string.Empty);
        }
        var skill = cards.Select(card => card.SkillId).FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        return new(ids.ToImmutable(), titles.ToImmutable(), skill);
    }

    /// <summary>
    /// The saved focus for an owner: Self study is kept only on the day it was chosen, so the
    /// screen opens on Guided each new day. <paramref name="saved"/> is the stored value,
    /// "ChooseOwn@yyyy-MM-dd" for Self study.
    /// </summary>
    public static NativeDashboardMode FocusOnOpen(string? saved, DateOnly today) =>
        saved is { } value && value.StartsWith(SelfStudyPrefix, StringComparison.Ordinal)
        && DateOnly.TryParseExact(value[SelfStudyPrefix.Length..], "yyyy-MM-dd", out var day)
        && day == today
            ? NativeDashboardMode.ChooseOwn
            : NativeDashboardMode.TodaysPlan;

    /// <summary>The stored value for a focus chosen on <paramref name="today"/>.</summary>
    public static string FocusValue(NativeDashboardMode focus, DateOnly today) =>
        focus == NativeDashboardMode.ChooseOwn
            ? SelfStudyPrefix + today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : "TodaysPlan";

    /// <summary>
    /// The languages the Study header offers, in the app's own order: the current target
    /// language, the profile's other target languages (comma-separated) and the languages of
    /// the owner's resources, each only when the app supports it.
    /// </summary>
    public static ImmutableArray<string> Languages(
        string? current, string? profileLanguages, IEnumerable<string> resourceLanguages)
        => [.. LearnerProfileOptions.StudyLanguages(current, profileLanguages, resourceLanguages)];

    /// <summary>
    /// The languages the Study header's switch offers under "Add a language", in the app's own
    /// order: those the app teaches, without the ones already in the switch
    /// (<paramref name="studyLanguages"/>) and the learner's native language.
    /// </summary>
    public static ImmutableArray<string> AddableLanguages(
        IEnumerable<string> studyLanguages, string? nativeLanguage)
    {
        var native = LearnerProfileOptions.NormalizeLanguage(nativeLanguage);
        return [.. LearnerProfileOptions.TargetLanguages.Where(language =>
            !studyLanguages.Contains(language, StringComparer.OrdinalIgnoreCase)
            && !string.Equals(language, native, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// The resource key of a study language's name in the display language ("한국어" in
    /// Korean), or null for a stored name the app does not list, which is then shown as stored.
    /// </summary>
    public static string? LanguageNameKey(string? language) =>
        LearnerProfileOptions.LanguageNameKey(language);

    private const string SelfStudyPrefix = "ChooseOwn@";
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
