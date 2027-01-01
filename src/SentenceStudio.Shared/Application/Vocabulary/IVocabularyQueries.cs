using SentenceStudio.Shared.Models;

namespace SentenceStudio.Application.Vocabulary;

/// <summary>
/// The scheduling and scoring facts for one word the learner is tracking, with no term attached.
/// </summary>
/// <remarks>
/// A summary of due volume must be able to say how many words are due, how they band, and how
/// often the learner lapses — without naming a single word. Keeping the terms out of this record
/// is what makes that guarantee structural: there is no term here to leak.
/// </remarks>
public sealed record VocabularyProgressFacts(
    float MasteryScore,
    int ProductionInStreak,
    int TotalAttempts,
    int CorrectAttempts,
    bool IsUserDeclared,
    VerificationStatus VerificationState,
    DateTime? NextReviewDate);

/// <summary>One word the learner is tracking, as much of it as a list needs.</summary>
/// <param name="HasProgress">
/// False for a word the learner owns but has never practised or marked (no progress record):
/// its mastery and last-practised values are then not facts, only defaults.
/// </param>
public sealed record VocabularyWordSummary(
    string WordId,
    string? TargetLanguageTerm,
    string? NativeLanguageTerm,
    string? Lemma,
    string? Language,
    string? Tags,
    float MasteryScore,
    DateTime? LastPracticedAt,
    bool IsUserDeclared,
    bool HasProgress = true);

/// <summary>A learning status as the dashboard tiles name them.</summary>
public enum VocabularySearchStatus
{
    /// <summary>Never practised: no progress record, or one with no attempts.</summary>
    New,

    /// <summary>Practised, not known, not due.</summary>
    Learning,

    /// <summary>Marked familiar by the learner and not yet confirmed by practice.</summary>
    Familiar,

    /// <summary>Due for review now. Always withheld from a list; only counted.</summary>
    Review,

    /// <summary>Known.</summary>
    Known
}

/// <summary>What narrows a vocabulary search. Every member is optional.</summary>
/// <param name="Query">A substring of the target term, the native term, or the lemma.</param>
/// <param name="Tag">One tag the word carries, matched whole and ignoring case.</param>
/// <param name="ResourceId">One of the learner's own resources the word is on.</param>
/// <param name="Status">One learning status.</param>
/// <param name="IncludeNeverPracticed">Also include words with no progress record.</param>
public sealed record VocabularySearchFilter(
    string? Query = null,
    string? Tag = null,
    string? ResourceId = null,
    VocabularySearchStatus? Status = null,
    bool IncludeNeverPracticed = false)
{
    /// <summary>True when only a text query (or nothing) narrows the search, the original shape.</summary>
    public bool IsQueryOnly => Tag is null && ResourceId is null && Status is null && !IncludeNeverPracticed;
}

/// <summary>One word the learner owns, with the attempt history a detail view needs (zeros when never practised).</summary>
public sealed record VocabularyWordDetailFacts(
    string WordId,
    string? TargetLanguageTerm,
    string? NativeLanguageTerm,
    string? Lemma,
    string? Language,
    string? Tags,
    float MasteryScore,
    DateTime? LastPracticedAt,
    int TotalAttempts,
    int CorrectAttempts,
    bool IsUserDeclared);

/// <summary>
/// One resource's words as the Study screen counts them: the owner's words it holds, and how many
/// of those are Known.
/// </summary>
public sealed record ResourceWordStats(int Words, int Known)
{
    /// <summary>Known words as a whole percentage of the words, 0 when there are none.</summary>
    public int MasteryPercent => Words == 0 ? 0 : (int)Math.Round(100.0 * Known / Words);
}

/// <summary>
/// The learner's word counts as the app's own screens show them, with no terms attached.
/// </summary>
/// <param name="New">Words never practised.</param>
/// <param name="Learning">Dashboard "Learning".</param>
/// <param name="Familiar">Dashboard "Familiar": marked familiar, not yet verified by practice.</param>
/// <param name="Review">Dashboard "Review": words due for review now.</param>
/// <param name="Known">Dashboard "Known".</param>
/// <param name="AllOwned">
/// Every word of the learner in their target language, on a resource or not: the total on the
/// Vocabulary screen, and the sum of the counts before it.
/// </param>
public sealed record VocabularyCountFacts(
    int New, int Learning, int Familiar, int Review, int Known, int AllOwned)
{
    /// <summary>
    /// The words that are due and can be offered: in a resource of the learner, as the plan and Daily Review
    /// ask. <see cref="Review"/> also has the due words of no resource, which are never offered.
    /// </summary>
    public int Due { get; init; }

    /// <summary>No words, for a call with no owner.</summary>
    public static VocabularyCountFacts Empty { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>
    /// The dashboard's "Total words": the sum of its five tiles, computed the way every client
    /// computes it (web <c>Index.razor</c>, iOS and Android dashboards).
    /// </summary>
    public int DashboardTotal => New + Learning + Familiar + Review + Known;
}

/// <summary>One example sentence on a learner's word.</summary>
public sealed record VocabularyExampleSentenceFacts(
    string SentenceId,
    string TargetSentence,
    string? NativeSentence,
    bool IsCore);

/// <summary>
/// A learner's word and its example sentences, or only their count when the word is due.
/// </summary>
/// <param name="WordId">The word.</param>
/// <param name="TargetLanguageTerm">The word's term; null when the word is due for review.</param>
/// <param name="IsDueForReview">
/// True when the learner's review of this word is due. The sentences are then not selected at
/// all, only counted: a due word's example sentences are part of the answer to that review.
/// </param>
/// <param name="TotalCount">How many example sentences the learner has on this word.</param>
/// <param name="Sentences">The sentences, core first; empty when the word is due.</param>
public sealed record VocabularyExampleSentencePage(
    string WordId,
    string? TargetLanguageTerm,
    bool IsDueForReview,
    int TotalCount,
    IReadOnlyList<VocabularyExampleSentenceFacts> Sentences);

/// <summary>A page of words, with the size of the set it was drawn from.</summary>
/// <param name="MatchedCount">
/// How many of the learner's tracked words matched, <em>before</em> the due embargo was applied.
/// A caller that reports only <paramref name="TotalCount"/> cannot tell "you have ten words" from
/// "you have fourteen, four of which I am not allowed to show you", and the second sentence is the
/// true one.
/// </param>
/// <param name="TotalCount">
/// How many matched and were eligible to be shown — that is, matched and were not due.
/// </param>
/// <param name="Words">The page drawn from the eligible set.</param>
public sealed record VocabularyWordPage(
    int MatchedCount,
    int TotalCount,
    IReadOnlyList<VocabularyWordSummary> Words);

/// <summary>
/// Reads the vocabulary a learner is tracking.
/// </summary>
/// <remarks>
/// <para>
/// Ownership of a word runs through <c>VocabularyProgress</c>, not through the word row. A
/// <c>VocabularyWord</c> is shared content; the progress row is what makes it this learner's. So
/// every query here starts from progress and joins outward, which is also why a word the learner
/// has never encountered cannot be read by guessing its identifier.
/// </para>
/// <para>
/// <see cref="SearchUndueWordsAsync"/> excludes words that are currently due for review, and the
/// exclusion applies to the count as well as the page. A due word's term is the answer to a review
/// the learner has not taken yet; a bulk list that included it would hand over the answers through
/// the side door.
/// </para>
/// </remarks>
public interface IVocabularyQueries
{
    /// <summary>Counts the words the learner is tracking. An empty identifier counts zero.</summary>
    Task<int> CountTrackedWordsAsync(string userProfileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The learner's Learning mode, which the Known rule needs
    /// (<see cref="SentenceStudio.Services.VocabularyKnownRule"/>, docs/known-words-plan.md).
    /// </summary>
    Task<LearningMode> GetLearningModeAsync(string userProfileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the learner's words the way the dashboard and the Vocabulary screen do, so a coach
    /// that reports a number reports the one the learner sees. An empty identifier counts zero.
    /// </summary>
    Task<VocabularyCountFacts> GetVocabularyCountsAsync(
        string userProfileId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the named words the learner owns (the one ownership rule), with their mastery when
    /// they have practised them, in no particular order. Identifiers the learner does not own,
    /// or that do not exist, are left out. An empty identifier returns nothing.
    /// </summary>
    Task<IReadOnlyList<VocabularyWordSummary>> GetOwnedWordsAsync(
        string userProfileId,
        IReadOnlyCollection<string> wordIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the scheduling and scoring facts for every word the learner is tracking, with no
    /// terms attached. An empty identifier returns nothing.
    /// </summary>
    Task<IReadOnlyList<VocabularyProgressFacts>> GetProgressFactsAsync(
        string userProfileId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the raw tag strings of the words that are due at or before
    /// <paramref name="asOfUtc"/> — one entry per due word, unsplit and uncounted, so the caller
    /// decides how to categorise. An empty identifier returns nothing.
    /// </summary>
    Task<IReadOnlyList<string?>> GetDueWordTagsAsync(
        string userProfileId,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the learner's words that are <em>not</em> currently due, highest mastery first,
    /// capped at <paramref name="maxResults"/>, optionally filtered by a substring match over the
    /// target term, the native term, and the lemma. The returned page carries both the count that
    /// matched before the due embargo and the count that survived it, so a caller can say how many
    /// words it is not showing without ever naming one. An empty identifier returns an empty page.
    /// </summary>
    Task<VocabularyWordPage> SearchUndueWordsAsync(
        string userProfileId,
        string? query,
        int maxResults,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches the learner's own words (recorded to them, the one ownership rule) with the
    /// narrowing in <paramref name="filter"/>, highest mastery first, never-practised words last.
    /// Words due for review are counted in <see cref="VocabularyWordPage.MatchedCount"/> and never
    /// returned, exactly as in <see cref="SearchUndueWordsAsync"/>. An empty identifier returns an
    /// empty page.
    /// </summary>
    Task<VocabularyWordPage> SearchOwnedWordsAsync(
        string userProfileId,
        VocabularySearchFilter filter,
        int maxResults,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns one word the learner owns, with its attempt history when there is one (a word never
    /// practised has no progress row and reads as zero attempts), or <c>null</c> when the word is
    /// not theirs or does not exist. An empty identifier returns <c>null</c>.
    /// </summary>
    Task<VocabularyWordDetailFacts?> GetTrackedWordAsync(
        string userProfileId,
        string wordId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the example sentences on one of the learner's own words (recorded to them, the one
    /// ownership rule), practised or not, at most <paramref name="maxResults"/>, core first. When
    /// the word is due for review at <paramref name="asOfUtc"/> the sentences are counted but not
    /// returned. Returns <c>null</c> when the word is not the learner's, and for an empty
    /// identifier.
    /// </summary>
    Task<VocabularyExampleSentencePage?> GetWordExampleSentencesAsync(
        string userProfileId,
        string wordId,
        int maxResults,
        DateTime asOfUtc,
        CancellationToken cancellationToken = default);
}
