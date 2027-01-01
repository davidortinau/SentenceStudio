using System.Collections.Immutable;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.DailyReview;

/// <summary>A word as a store reads it, with what decides whether it can be picked.</summary>
public sealed record DailyReviewWordFacts(
    string WordId, string Target, string Meaning, string? PartOfSpeech, string? Lemma, LexicalUnitType Type, bool IsKnown);

/// <summary>
/// What a client's store read for one learner, language and day, before any rule is applied. The
/// words are the owner's own, in the language, and not hidden; a row whose word is missing is ignored.
/// </summary>
public sealed record DailyReviewFacts
{
    public required string UserId { get; init; }
    public required string Language { get; init; }
    public required string NativeLanguage { get; init; }
    public required DateOnly Day { get; init; }

    /// <summary>The latest earlier day with a finished plan step in the language.</summary>
    public DateOnly? SourceDay { get; init; }

    /// <summary>Answers saved as wrong on <see cref="SourceDay"/> and today. An override was saved as right.</summary>
    public IReadOnlyList<(string WordId, DateTime At)> Misses { get; init; } = [];
    public IReadOnlyList<(string WordId, DateTime At)> TodaysMisses { get; init; } = [];

    /// <summary>The language's review rows that are not done, and those changed since the day began.</summary>
    public IReadOnlyList<DailyReviewWord> Rows { get; init; } = [];

    /// <summary>The learner's stage changes since the day began, which say whether a word was Known by then.</summary>
    public IReadOnlyList<(string WordId, VocabularyStage From, DateTime At)> StageChanges { get; init; } = [];

    /// <summary>Every word any list here names.</summary>
    public IReadOnlyDictionary<string, DailyReviewWordFacts> Words { get; init; } = ImmutableDictionary<string, DailyReviewWordFacts>.Empty;

    /// <summary>Words with a form step answered wrong on the last day they were worked on.</summary>
    public IReadOnlySet<string> MissedForms { get; init; } = ImmutableHashSet<string>.Empty;

    /// <summary>What earlier days hold about each word (<see cref="EarlierOf"/>).</summary>
    public IReadOnlyDictionary<string, DailyReviewEarlier> Earlier { get; init; } = ImmutableDictionary<string, DailyReviewEarlier>.Empty;

    /// <summary>The words' answers of earlier days, as a store reads them, brought down to what a session needs.</summary>
    public static IReadOnlyDictionary<string, DailyReviewEarlier> EarlierOf(
        IEnumerable<(string WordId, string Day, string Step, bool? Right, int Ms)> answers) =>
        answers.Where(row => row.Step != DailyReviewAgainRules.LaterStep).Select(row => (Row: row, Day: DailyReviewRules.ParseDay(row.Day))).Where(row => row.Day is not null)
            .GroupBy(row => row.Row.WordId, StringComparer.Ordinal).ToDictionary(word => word.Key, word =>
            {
                var recalled = word.Where(row => row.Row is { Right: true, Step: nameof(DailyReviewStepKind.Recall), Ms: > 0 })
                    .OrderBy(row => row.Day).ThenByDescending(row => row.Row.Ms).LastOrDefault();
                return new DailyReviewEarlier(word.Max(row => row.Day)!.Value, recalled.Day, recalled.Row.Ms);
            }, StringComparer.Ordinal);

    /// <summary>One kept example sentence for each word that has any, and its meaning.</summary>
    public IReadOnlyDictionary<string, (string Text, string? Meaning)> Examples { get; init; } =
        ImmutableDictionary<string, (string, string?)>.Empty;

    /// <summary>Words of the learner's to take wrong choices from, by ID.</summary>
    public IReadOnlyList<DailyReviewWordFacts> Pool { get; init; } = [];
    public string? SessionJson { get; init; }
    public string? QuickPassJson { get; init; }

    /// <summary>Whether today's plan has steps and all are done.</summary>
    public bool PlanFinished { get; init; }

    /// <summary>The learner's finished sessions: minutes spent, and the unscaled minutes for their words.</summary>
    public IReadOnlyList<(int Spent, int Base)> Logged { get; init; } = [];

    /// <summary>
    /// The words the lists name, which a store then reads into <see cref="Words"/>,
    /// <see cref="Examples"/> and <see cref="MissedForms"/>.
    /// </summary>
    public static ImmutableArray<string> WordIds(IEnumerable<DailyReviewWord> rows,
        IEnumerable<(string WordId, DateTime At)> misses, IEnumerable<(string WordId, DateTime At)> todaysMisses,
        params ReadOnlySpan<DailyReviewState?> sessions)
    {
        var ids = rows.Select(row => row.VocabularyWordId).Concat(misses.Select(miss => miss.WordId))
            .Concat(todaysMisses.Select(miss => miss.WordId)).ToHashSet(StringComparer.Ordinal);
        foreach (var session in sessions)
            if (session is not null)
                ids.UnionWith(session.Candidates.Select(word => word.WordId)
                    .Concat(session.Steps.Select(step => step.WordId)).Where(id => id.Length > 0));
        return [.. ids.Order(StringComparer.Ordinal)];
    }

    /// <summary>Chooses the day's words (docs/daily-review-plan.md, "Choosing words") and takes up a saved session.</summary>
    public DailyReviewDay Compose()
    {
        var key = DailyReviewRules.DayKey(Day);
        var session = DailyReviewState.Read(SessionJson, UserId, key);
        var quick = DailyReviewState.Read(QuickPassJson, UserId, key);
        var open = Rows.Where(row => row.CompletedAt is null).ToList();
        var inReview = open.Select(row => row.VocabularyWordId).ToHashSet(StringComparer.Ordinal);

        // A session that was started keeps its own words: some are settled by now, so no longer due.
        var returning = session is { Started: true }
            ? session.Steps.Where(step => step.Stage == DailyReviewStage.Returning).Select(step => step.WordId)
                .Distinct(StringComparer.Ordinal)
                .Select(id => (Id: id, Row: (DailyReviewWord?)DailyReviewRules.OnePerWord(open.Where(row => row.VocabularyWordId == id)).FirstOrDefault()
                    ?? Rows.Where(row => row.VocabularyWordId == id).MaxBy(row => row.UpdatedAt)))
                .Select(word => Info(word.Id, row: word.Row)).OfType<DailyReviewWordInfo>()
            : DailyReviewRules.OnePerWord(open.Where(row => DailyReviewRules.IsDue(row, Day)))
                .Select(row => Info(row.VocabularyWordId, row: row)).OfType<DailyReviewWordInfo>();

        bool CanPick(string id) => Words.TryGetValue(id, out var word) && !word.IsKnown
            && word.Type != LexicalUnitType.Sentence && !inReview.Contains(id);
        var candidates = session is not null && session.Candidates.All(word => Words.ContainsKey(word.WordId))
            ? session.Candidates.Select(word => Info(word.WordId, word.Misses)).OfType<DailyReviewWordInfo>()
            : DailyReviewRules.Rank(Misses).Where(miss => CanPick(miss.WordId)).Take(DailyReviewRules.CandidateCount)
                .Select(miss => Info(miss.WordId, miss.Count)).OfType<DailyReviewWordInfo>();
        var today = DailyReviewRules.Rank(TodaysMisses).Where(miss => CanPick(miss.WordId))
            .Take(DailyReviewRules.QuickPassWords).Select(miss => Info(miss.WordId, miss.Count)).OfType<DailyReviewWordInfo>();

        return new(new(UserId, Language, NativeLanguage, Day, SourceDay, [.. returning], [.. candidates],
            [.. Pool.Where(word => word.Type != LexicalUnitType.Sentence).Select(word => Info(word, 0, null))], [.. today]),
            session, quick, PlanFinished, Logged, inReview) { PlannedWordId = PlannedAsTheDayBegan(session, returning) };
    }

    /// <summary>
    /// The day's first candidate as the day began: one that became Known since is none of the candidates
    /// now. Null when a session had it to choose from, which then says itself what became of it.
    /// </summary>
    private string? PlannedAsTheDayBegan(DailyReviewState? session, IEnumerable<DailyReviewWordInfo> returning)
    {
        var knownThen = StageChanges.GroupBy(change => change.WordId, StringComparer.Ordinal).ToDictionary(word => word.Key,
            word => word.MinBy(change => change.At).From == VocabularyStage.Known, StringComparer.Ordinal);
        var today = DailyReviewRules.DayKey(Day);
        var inReviewThen = Rows.Where(row => row.PickedOn != today).Select(row => row.VocabularyWordId).ToHashSet(StringComparer.Ordinal);
        var planned = DailyReviewRules.Rank(Misses).FirstOrDefault(miss => Words.TryGetValue(miss.WordId, out var word)
            && !knownThen.GetValueOrDefault(miss.WordId, word.IsKnown)
            && word.Type != LexicalUnitType.Sentence && !inReviewThen.Contains(miss.WordId))?.WordId;
        if (planned is null || !DailyReviewRules.HasPlannedPick(session?.ReturningCount ?? returning.Count(), 1))
            return null;
        return session is null || Words[planned].IsKnown && session.Candidates.All(word => word.WordId != planned) ? planned : null;
    }

    private DailyReviewWordInfo? Info(string id, int misses = 0, DailyReviewWord? row = null) =>
        Words.TryGetValue(id, out var word) ? Info(word, misses, row) : null;

    private DailyReviewWordInfo Info(DailyReviewWordFacts word, int misses, DailyReviewWord? row) =>
        new(word.WordId, word.Target.Trim(), word.Meaning.Trim(), word.PartOfSpeech, word.Lemma, misses,
            Examples.TryGetValue(word.WordId, out var example) ? example.Text : null,
            Examples.TryGetValue(word.WordId, out example) ? example.Meaning : null)
        {
            Row = row,
            MissedForm = MissedForms.Contains(word.WordId),
            Earlier = Earlier.GetValueOrDefault(word.WordId),
        };
}

/// <summary>A learner's Daily Review on one day: its words, and the session or quick pass begun.</summary>
public sealed record DailyReviewDay(
    DailyReviewMaterial Material, DailyReviewState? Session, DailyReviewState? QuickPass, bool PlanFinished,
    IReadOnlyList<(int Spent, int Base)> Logged, IReadOnlySet<string> InReview)
{
    /// <summary>
    /// The new word the day was planned with, the same all day also when it becomes Known before the session
    /// is begun. Null without one, and when the session could choose it.
    /// </summary>
    public string? PlannedWordId { get; init; }

    public bool InProgress => Session is { Started: true, Finished: false };
    public bool Finished => Session is { Finished: true };

    /// <summary>Words coming back that are still to be visited today.</summary>
    public int ReturningCount => Finished ? 0 : Material.Returning.Count(word => !IsSettled(word.WordId));
    public bool HasPick => !Finished && (Session is { Started: true } begun
        ? begun.PickWordId is { } pick && !IsSettled(pick) : Material.HasPlannedPick);

    private bool IsSettled(string wordId) => Session?.Outcomes.Any(outcome => outcome.WordId == wordId) == true;

    /// <summary>Today's plan is done and there are misses to look at once more; "Not today" and a finished pass end it.</summary>
    public bool OffersQuickPass => PlanFinished && Material.TodaysMisses.Length > 0 && QuickPass is not { Finished: true };
    public int EstimatedMinutes => DailyReviewRules.EstimateMinutes(ReturningCount, HasPick, Logged);

    /// <summary>Whether today's plan has a Daily Review step: words coming back, one to work on, or a session begun today.</summary>
    public bool IsPlanned => Session is { Started: true } || Material.HasWork;

    /// <summary>The step's minutes: the same before, during and after the session, so a plan made again keeps them.</summary>
    public int PlannedMinutes => DailyReviewRules.EstimateMinutes(
        Session is { Started: true } begun ? begun.ReturningCount : Material.Returning.Length,
        Session is { Started: true } started ? started.PickWordId is not null : Material.HasPlannedPick, Logged);

    /// <summary>
    /// Words the planned quiz leaves out: those still in Daily Review, which the quiz takes over
    /// once they are done, and today's pick.
    /// </summary>
    public IReadOnlySet<string> NotForTheQuiz
    {
        get
        {
            var ids = new HashSet<string>(InReview, StringComparer.Ordinal);
            if (Session is { PickWordId: { } swapped })
                ids.Add(swapped);
            else if (Material.HasPlannedPick)
                ids.Add(Material.Candidates[0].WordId);
            return ids;
        }
    }

    /// <summary>The session to show: the one begun today, or a new one.</summary>
    public DailyReviewSession Open() =>
        Session is { } saved ? DailyReviewSession.Resume(Material, saved) : DailyReviewSession.Create(Material);

    public DailyReviewSession OpenQuickPass() =>
        QuickPass is { Finished: false } saved ? DailyReviewSession.Resume(Material, saved) : DailyReviewSession.CreateQuickPass(Material);
}

/// <summary>The saved rows of a session and a quick pass: one each per learner, language and day.</summary>
public static class DailyReviewSessionRows
{
    /// <summary>How many of the learner's words wrong choices are taken from.</summary>
    public const int PoolSize = 400;

    public static string LaunchKey(string language, string day, bool quickPass) =>
        $"day={day}|lang={language}" + (quickPass ? "|quick" : string.Empty);

    /// <summary>
    /// Whether the stored session is further along than <paramref name="next"/>, so it is kept: a page
    /// left open on one device never undoes what was finished on another.
    /// </summary>
    public static bool IsFurther(string? storedJson, DailyReviewState next) =>
        DailyReviewState.Read(storedJson, next.UserId, next.Day) is { } stored
        && (stored.Finished && !next.Finished || !next.Finished && stored.Index > next.Index);

    /// <summary>
    /// Which of two saves of one session is kept when they meet on the server: the further one, however
    /// old. Null when neither is further, or one cannot be read; the later save is kept then.
    /// </summary>
    public static bool? SentIsFurther(string? storedJson, string? sentJson, string owner, string? launchKey)
    {
        var day = launchKey?.Split('|').FirstOrDefault(part => part.StartsWith("day=", StringComparison.Ordinal))?[4..] ?? string.Empty;
        if (DailyReviewState.Read(storedJson, owner, day) is not { } stored || DailyReviewState.Read(sentJson, owner, day) is not { } sent)
            return null;
        return IsFurther(sentJson, stored) ? true : IsFurther(storedJson, sent) ? false : null;
    }

    /// <summary>
    /// The learner's finished sessions of other days with the minutes their plan steps took, for
    /// <see cref="DailyReviewRules.EstimateMinutes"/>.
    /// </summary>
    public static IReadOnlyList<(int Spent, int Base)> Logged(string owner, IEnumerable<string> sessions, IEnumerable<(string Day, int Spent)> steps)
    {
        var spent = steps.GroupBy(step => step.Day, StringComparer.Ordinal).ToDictionary(day => day.Key, day => day.Max(step => step.Spent), StringComparer.Ordinal);
        return
        [
            .. spent.Keys.Order(StringComparer.Ordinal).SelectMany(day => sessions.Select(json => DailyReviewState.Read(json, owner, day)))
                .OfType<DailyReviewState>().Where(state => state is { Finished: true, IsQuickPass: false })
                .Select(state => (spent[state.Day], DailyReviewRules.BaseMinutes(state.ReturningCount, (state.PickWordId is null ? 0 : 1) + state.AddedWordIds.Length))),
        ];
    }

    public static string Id(DailyReviewState state) => SyncIds.ActivitySession(state.UserId, ActivitySessionTypes.DailyReview,
        LaunchKey(state.Language, state.Day, state.IsQuickPass));

    /// <summary>The row for a state, keeping when a stored one began.</summary>
    public static ActivitySession Row(DailyReviewState state, DateTime? startedAt, DateTime nowUtc) => new()
    {
        Id = Id(state),
        UserId = state.UserId,
        ActivityType = ActivitySessionTypes.DailyReview,
        LaunchContextKey = LaunchKey(state.Language, state.Day, state.IsQuickPass),
        StateJson = state.ToJson(),
        Status = state.Finished ? ActivitySessionStatus.Completed : ActivitySessionStatus.InProgress,
        StartedAt = startedAt ?? nowUtc,
        UpdatedAt = nowUtc,
        CompletedAt = state.Finished ? nowUtc : null,
    };
}
