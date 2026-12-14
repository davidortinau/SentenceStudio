using Microsoft.Extensions.Logging;
using SentenceStudio.Application.Vocabulary;
using SentenceStudio.Services.Plans;

namespace SentenceStudio.Api.Coach.Tools.SamTools;

/// <summary>
/// Searches the learner's vocabulary words by query. Returns matches with mastery
/// but never mnemonics, example audio, or raw IDs belonging to another learner.
/// </summary>
/// <remarks>
/// <para>
/// Words that are currently due for review are excluded from every projection this tool
/// produces, with or without a query. A due word's target term is the answer to a review
/// the learner has not taken yet, and <c>get_vocabulary_due_summary</c> exists precisely so
/// the model can reason about due volume without ever seeing those answers. A bulk list that
/// happened to include them would defeat that embargo through the side door — the model would
/// only need to ask for "my vocabulary" to be handed the same terms the due tool withholds.
/// </para>
/// <para>
/// The sanctioned way to see a due word is <c>get_vocabulary_word_detail</c>: the learner names
/// one specific word, which makes the disclosure explicit and auditable rather than incidental
/// to an unrelated browse.
/// </para>
/// </remarks>
public sealed class VocabularySearchTool : CoachToolBase
{
    /// <summary>The largest page this read will return, whatever the caller asks for.</summary>
    /// <remarks>Public so the read-capability metadata cites it rather than restating it.</remarks>
    public const int MaxResults = 25;
    private const int MaxQueryLength = 100;
    private const int MaxTermLength = 80;
    private const int MaxTagLength = 40;

    private readonly IVocabularyQueries _vocabulary;
    private readonly IPlanDateContext _dates;
    private readonly ILogger<VocabularySearchTool> _logger;

    public VocabularySearchTool(
        IUserScopeProvider userScope,
        IVocabularyQueries vocabulary,
        IPlanDateContext dates,
        ILogger<VocabularySearchTool> logger)
        : base(userScope)
    {
        _vocabulary = vocabulary;
        _dates = dates;
        _logger = logger;
    }

    public override string ToolName => CoachToolNames.ListUserVocabularies;

    public Task<VocabularySearchResult> SearchAsync(
        string? query = null,
        int maxResults = 10,
        CancellationToken ct = default) =>
        SearchAsync(query, maxResults, tag: null, resourceId: null, status: null, includeNeverPracticed: false, ct);

    /// <summary>
    /// Searches with the optional narrowing the Vocabulary screen offers: a tag, a resource, a
    /// learning status, and words never practised.
    /// </summary>
    /// <remarks>
    /// With none of those set this is exactly the original search over tracked words. With any of
    /// them it searches the learner's own words (the one ownership rule), so a word added a moment
    /// ago is found. A word due for review is listed like any other (issue 258).
    /// </remarks>
    public async Task<VocabularySearchResult> SearchAsync(
        string? query,
        int maxResults,
        string? tag,
        string? resourceId,
        string? status,
        bool includeNeverPracticed,
        CancellationToken ct = default)
    {
        var userId = RequireUserProfileId();
        maxResults = Math.Clamp(maxResults, 1, MaxResults);
        query = string.IsNullOrWhiteSpace(query) ? null : SanitizeMetadata(query, MaxQueryLength);
        tag = string.IsNullOrWhiteSpace(tag) ? null : SanitizeMetadata(tag, MaxTagLength);
        resourceId = string.IsNullOrWhiteSpace(resourceId) ? null : resourceId.Trim();
        var statusFilter = ParseStatus(status);
        var filter = new VocabularySearchFilter(query, tag, resourceId, statusFilter, includeNeverPracticed);
        // Due means due by the end of the learner's local day, as the dashboard tiles count it.
        var now = _dates.UtcNow;
        var dueCutoff = _dates.DueCutoffUtc();

        try
        {
            var page = filter.IsQueryOnly
                ? await _vocabulary.SearchUndueWordsAsync(userId, query, maxResults, dueCutoff, ct)
                : await _vocabulary.SearchOwnedWordsAsync(userId, filter, maxResults, dueCutoff, ct);

            var entries = page.Words.Select(r => new VocabularySearchEntry(
                WordId: r.WordId,
                TargetTerm: SanitizeMetadata(r.TargetLanguageTerm, MaxTermLength),
                NativeTerm: SanitizeMetadata(r.NativeLanguageTerm, MaxTermLength),
                Lemma: r.Lemma is null ? null : SanitizeMetadata(r.Lemma, MaxTermLength),
                Language: r.Language is null ? null : SanitizeMetadata(r.Language, 40),
                Tags: SplitTags(r.Tags),
                MasteryScore: r.HasProgress ? Math.Round(r.MasteryScore, 3) : null,
                DaysSinceLastPractice: r.LastPracticedAt is { } lp
                    ? Math.Max(0, (int)(_dates.UtcNow.Date - lp.Date).TotalDays)
                    : null
            )).ToList();

            // Nothing is withheld for being due (issue 258), so the two counts are the same; the
            // scope fields stay for the clients that read them.
            var withheld = Math.Max(0, page.MatchedCount - page.TotalCount);

            return new VocabularySearchResult(
                page.TotalCount,
                entries.Count,
                entries,
                new CoachResultScope
                {
                    Coverage = page.TotalCount > entries.Count
                        ? CoachScopeCoverage.PageOfOwnedSet
                        : CoachScopeCoverage.CompleteOwnedSet,
                    Order = CoachScopeOrder.MasteryDescending,
                    OrderHonored = true,
                    Filters = CoachScopeFilters.OwnerScoped
                        | (includeNeverPracticed ? CoachScopeFilters.None : CoachScopeFilters.ProgressRowExists)
                        | (query is null ? CoachScopeFilters.None : CoachScopeFilters.TextQuery)
                        | (tag is null && resourceId is null && statusFilter is null
                            ? CoachScopeFilters.None
                            : CoachScopeFilters.AttributeFilter),
                    AsOfUtc = now,
                    RequestedCount = maxResults,
                    ReturnedCount = entries.Count,
                    MatchedCount = page.MatchedCount,
                    WithheldCount = withheld,
                    WithheldReason = CoachScopeWithheldReason.None,
                    Truncated = page.TotalCount > entries.Count,
                    DefinitionCode = CoachScopeDefinition.UndueVocabularySearch,
                    EligiblePopulationCount = page.TotalCount,
                    MinimumEvidence = includeNeverPracticed
                        ? CoachScopeMinimumEvidence.None
                        : CoachScopeMinimumEvidence.ProgressRowRequired,
                    // Equal mastery scores have no declared order, so the page boundary between
                    // two tied words is arbitrary and the answer says so.
                    TieBreak = CoachScopeTieBreak.None,
                    ClockBasis = CoachScopeClockBasis.ServerUtcInstant,
                    ReferenceMode = CoachScopeReferenceMode.AsOfInstant
                });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { throw DataAccessFailure(ex); }
    }

    private VocabularySearchStatus? ParseStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        // A name match only: Enum.TryParse would also take "4" or "learning, familiar" (ORed into
        // a different member) and quietly search the wrong status.
        var name = Enum.GetNames<VocabularySearchStatus>()
            .FirstOrDefault(n => string.Equals(n, status.Trim(), StringComparison.OrdinalIgnoreCase));
        return name is not null
            ? Enum.Parse<VocabularySearchStatus>(name)
            : throw InvalidArgument("The status must be one of new, learning, familiar, review or known.");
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
