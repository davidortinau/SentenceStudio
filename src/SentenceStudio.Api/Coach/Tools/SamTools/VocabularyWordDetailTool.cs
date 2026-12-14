using Microsoft.Extensions.Logging;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Api.Coach.Tools.SamTools;

/// <summary>
/// Reads detail for one vocabulary word the learner owns.
/// Never exposes mnemonics. Authenticates from <see cref="IUserScopeProvider"/>.
/// The word is also handed to the turn (<see cref="CoachWriteTurnScope.ReadWord"/>), so the app
/// shows one row under Sam's reply that opens the word's page.
/// </summary>
public sealed class VocabularyWordDetailTool : CoachToolBase
{
    private const int MaxTermLength = 80;

    private readonly IVocabularyQueries _vocabulary;
    private readonly IPlanDateContext _dates;
    private readonly CoachWriteTurnScope _turn;
    private readonly ILogger<VocabularyWordDetailTool> _logger;

    public VocabularyWordDetailTool(
        IUserScopeProvider userScope,
        IVocabularyQueries vocabulary,
        IPlanDateContext dates,
        CoachWriteTurnScope turn,
        ILogger<VocabularyWordDetailTool> logger)
        : base(userScope)
    {
        _vocabulary = vocabulary;
        _dates = dates;
        _turn = turn;
        _logger = logger;
    }

    public override string ToolName => CoachToolNames.GetVocabularyWordDetail;

    /// <summary>
    /// Why the app will not put a row that opens this word under the reply, or null when it will.
    /// On iOS the quiz or activity stays on the Study tab while the Library tab opens the word, and
    /// on Android the word's page opens above the quiz or activity and Back returns to it, so the
    /// row loses nothing there, even while the screen hides this word's answer: that row leaves
    /// the answer out (<see cref="AnswerHidden"/>) and the learner's tap is the confirmation
    /// (issue 755). On the web a running quiz or activity is the whole page and leaving it would
    /// lose the learner's place, and a row would show both sides of a hidden word, so there is
    /// none. Sam is told, so it never promises a row that is not there.
    /// </summary>
    internal static string? WhyNoRow(CoachClientScreenContext? screen, string wordId)
    {
        if (KeepsRunUnderRow(screen))
            return null;
        if (AnswerHidden(screen, wordId))
            return "No row is shown: the learner's screen is keeping this word's answer hidden. Do not mention a row. "
                + "Say the word can be opened from the Library once they have answered.";
        if (screen?.ScreenId is NativeQuizScreenId or NativeActivityScreenId)
            return "No row is shown: a quiz or activity is running and leaving it would lose their place. Do not mention a row. "
                + "Say the word can be opened from the Library when they have finished.";
        return null;
    }

    /// <summary>Whether the learner's screen is keeping this word's answer hidden right now.</summary>
    internal static bool AnswerHidden(CoachClientScreenContext? screen, string wordId) =>
        PlanVocabularyTool.HiddenOnScreen(screen).Contains(wordId);

    private static bool KeepsRunUnderRow(CoachClientScreenContext? screen) =>
        string.Equals(screen?.Platform, "ios", StringComparison.OrdinalIgnoreCase)
        || string.Equals(screen?.Platform, "android", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The row for a word whose answer the screen hides: only what the screen already shows for it
    /// (which side that is depends on the prompt, so neither term is taken from the word), and no
    /// meaning. The app says that opening it shows the answer.
    /// </summary>
    private static PlanVocabularyEntry HiddenAnswerRow(CoachClientScreenContext? screen, string wordId, int? masteryPct)
    {
        var shown = screen?.Items?
            .FirstOrDefault(item => item is not null
                && item.Kind == CoachClientScreenItemKinds.VocabularyWord
                && string.Equals(item.Id?.Trim(), wordId, StringComparison.Ordinal))?.Label;
        return new PlanVocabularyEntry(
            wordId,
            string.IsNullOrWhiteSpace(shown) ? string.Empty : SanitizeMetadata(shown, MaxTermLength),
            NativeTerm: string.Empty,
            masteryPct,
            DaysSinceLastPractice: null);
    }

    private const string HiddenAnswerRowNote =
        "The app shows one row under your reply that opens this word's page. The learner's screen is keeping this word's "
        + "answer hidden, so the row leaves the answer out and tells them that opening it shows the answer, and their quiz "
        + "or activity waits where it is. Do not say the answer or the meaning unless they ask for it.";

    private const string NativeQuizScreenId = "native.vocabulary-quiz";
    private const string NativeActivityScreenId = "native.activity";

    public async Task<VocabularyWordDetail> GetAsync(string wordId, CancellationToken ct = default)
    {
        var userId = RequireUserProfileId();

        if (string.IsNullOrWhiteSpace(wordId))
            throw InvalidArgument("The word identifier is required.");

        try
        {
            // Ownership is the word's own owner, so another learner's identifier is unreachable by
            // guessing; a word the learner owns but never practised has no progress row and is
            // still read (issue 804).
            var row = await _vocabulary.GetTrackedWordAsync(userId, wordId, ct);

            if (row is null)
                throw InvalidArgument("The word does not exist or does not belong to this learner.");

            var targetTerm = SanitizeMetadata(row.TargetLanguageTerm, MaxTermLength);
            var nativeTerm = SanitizeMetadata(row.NativeLanguageTerm, MaxTermLength);
            var hasProgress = row.TotalAttempts > 0 || row.LastPracticedAt is not null;
            var screen = _turn.ClientScreen;
            var withheld = WhyNoRow(screen, row.WordId);
            var answerHidden = withheld is null && AnswerHidden(screen, row.WordId);
            int? masteryPct = hasProgress ? (int)Math.Round(row.MasteryScore * 100) : null;
            // The last word read decides the row, so a word read earlier in the turn that did get
            // one does not stay under a reply about a word that does not.
            _turn.ReadWord = withheld is not null ? null
                : answerHidden ? HiddenAnswerRow(screen, row.WordId, masteryPct)
                : new PlanVocabularyEntry(row.WordId, targetTerm, nativeTerm, masteryPct, DaysSinceLastPractice: null);

            return new VocabularyWordDetail(
                WordId: row.WordId,
                TargetTerm: targetTerm,
                NativeTerm: nativeTerm,
                Lemma: row.Lemma is null ? null : SanitizeMetadata(row.Lemma, MaxTermLength),
                Language: row.Language is null ? null : SanitizeMetadata(row.Language, 40),
                Tags: SplitTags(row.Tags),
                MasteryScore: hasProgress ? Math.Round(row.MasteryScore, 3) : null,
                DaysSinceLastPractice: row.LastPracticedAt is { } lp
                    ? Math.Max(0, (int)(_dates.UtcNow.Date - lp.Date).TotalDays)
                    : null,
                TotalAttempts: row.TotalAttempts,
                CorrectAttempts: row.CorrectAttempts,
                IsLearnerAdded: row.IsUserDeclared,
                OpenRow: withheld ?? (answerHidden ? HiddenAnswerRowNote
                    : "The app shows one row under your reply that opens this word's page."),
                Scope: new CoachResultScope
                {
                    Coverage = CoachScopeCoverage.SingleItem,
                    Order = CoachScopeOrder.NotApplicable,
                    OrderHonored = true,
                    // Deliberately no ExcludeDue. This is the sanctioned route to a due word: the
                    // learner named one, which makes the disclosure explicit and auditable rather
                    // than incidental to a browse.
                    Filters = CoachScopeFilters.OwnerScoped
                        | CoachScopeFilters.SingleIdentifier,
                    AsOfUtc = _dates.UtcNow,
                    ReturnedCount = 1,
                    DefinitionCode = CoachScopeDefinition.TrackedVocabularyDetail,
                    MinimumEvidence = CoachScopeMinimumEvidence.None,
                    TieBreak = CoachScopeTieBreak.NotApplicable,
                    ClockBasis = CoachScopeClockBasis.ServerUtcInstant,
                    ReferenceMode = CoachScopeReferenceMode.AsOfInstant
                });
        }
        catch (CoachToolException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { throw DataAccessFailure(ex); }
    }

    private static List<string> SplitTags(string? tags) =>
        string.IsNullOrWhiteSpace(tags)
            ? []
            : tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => SanitizeMetadata(t, 40))
                .Where(t => t.Length > 0)
                .Take(8)
                .ToList();
}
