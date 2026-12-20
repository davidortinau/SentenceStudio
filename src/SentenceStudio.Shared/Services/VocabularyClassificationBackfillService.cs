using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// One-time backfill service that classifies existing VocabularyWord rows where LexicalUnitType == Unknown
/// and populates PhraseConstituent rows for phrases/sentences by matching against user's vocabulary.
/// Runs at startup after MigrateAsync(). Idempotent — safe to call multiple times.
/// </summary>
public class VocabularyClassificationBackfillService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<VocabularyClassificationBackfillService> _logger;

    /// <summary>
    /// Length threshold above which a term is considered a phrase (even without whitespace).
    /// Korean compounds like "공부하다" (4 chars) stay as Word; longer chunks become Phrase.
    /// </summary>
    private const int PhraseLengthThreshold = 12;

    /// <summary>
    /// Korean particles stripped from tokens before lemma lookup. Best-effort for backfill.
    /// </summary>
    private static readonly string[] KoreanParticles = 
    {
        "이", "가", "을", "를", "은", "는", "에", "의", "로", "으로", 
        "와", "과", "에서", "에게", "도", "만", "부터", "까지"
    };

    public VocabularyClassificationBackfillService(
        IServiceProvider serviceProvider,
        ILogger<VocabularyClassificationBackfillService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    /// <summary>
    /// Backfills LexicalUnitType for existing VocabularyWord rows where LexicalUnitType == Unknown.
    /// Uses heuristics: tags, terminal punctuation, whitespace, length threshold, and CJK single-char guard.
    /// </summary>
    public async Task BackfillLexicalUnitTypesAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await BackfillLexicalUnitTypesCoreAsync(db, static () => { }, owner: null, cancellationToken);
    }

    /// <summary>Runs the startup backfill on the caller's fenced database session.</summary>
    public Task BackfillLexicalUnitTypesAsync(
        ApplicationDbContext db, Action assertSession, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(assertSession);
        return BackfillLexicalUnitTypesCoreAsync(db, assertSession, owner: null, cancellationToken);
    }

    /// <summary>
    /// Classifies one learner's words that are still Unknown, on the caller's database session.
    /// The server runs it after a device's push (sync v2): devices no longer run the backfill.
    /// </summary>
    public Task ClassifyOwnerWordsAsync(
        ApplicationDbContext db, string owner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        return BackfillLexicalUnitTypesCoreAsync(db, static () => { }, owner, cancellationToken);
    }

    private async Task BackfillLexicalUnitTypesCoreAsync(
        ApplicationDbContext db, Action assertSession, string? owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        assertSession();
        var startTime = DateTime.UtcNow;
        _logger.LogInformation("Starting vocabulary classification backfill...");

        // Load all rows where LexicalUnitType == Unknown
        assertSession();
        var unknownWords = await db.VocabularyWords
            .Where(w => w.LexicalUnitType == LexicalUnitType.Unknown)
            .Where(w => owner == null || w.UserProfileId == owner)
            .ToListAsync(cancellationToken);
        assertSession();

        if (unknownWords.Count == 0)
        {
            _logger.LogInformation("No vocabulary words with Unknown classification found. Backfill complete.");
            return;
        }

        var counts = new Dictionary<LexicalUnitType, int>
        {
            { LexicalUnitType.Word, 0 },
            { LexicalUnitType.Phrase, 0 },
            { LexicalUnitType.Sentence, 0 },
            { LexicalUnitType.Idiom, 0 },
            { LexicalUnitType.Unknown, 0 }
        };

        foreach (var word in unknownWords)
        {
            cancellationToken.ThrowIfCancellationRequested();
            assertSession();
            var classification = ClassifyHeuristic(word.TargetLanguageTerm ?? string.Empty, word.Tags);
            word.LexicalUnitType = classification;
            counts[classification]++;
        }

        assertSession();
        await db.SaveChangesAsync(cancellationToken);
        assertSession();

        var elapsed = (DateTime.UtcNow - startTime).TotalMilliseconds;
        _logger.LogInformation(
            "Vocabulary classification backfill complete. " +
            "Total: {Total}, Word: {Word}, Phrase: {Phrase}, Idiom: {Idiom}, Sentence: {Sentence}, Unknown: {StillUnknown}. " +
            "Elapsed: {ElapsedMs}ms",
            unknownWords.Count,
            counts[LexicalUnitType.Word],
            counts[LexicalUnitType.Phrase],
            counts[LexicalUnitType.Idiom],
            counts[LexicalUnitType.Sentence],
            counts[LexicalUnitType.Unknown],
            elapsed);
    }

    /// <summary>
    /// Pure static classification heuristic. Exposed for unit testing without DB dependency.
    /// Classification priority:
    /// 1. Tags check: if Tags contains "sentence" → Sentence; "idiom" → Idiom; "phrase" → Phrase.
    /// 2. Terminal punctuation: if term ends with . ? ! 。 ？ ！ → Sentence.
    /// 3. Whitespace OR length threshold: if term contains whitespace OR length > 12 → Phrase.
    /// 4. Default: Word.
    /// 5. Conservative guard: if term is single non-ASCII char (length 1, CJK range), leave Unknown.
    /// </summary>
    public static LexicalUnitType ClassifyHeuristic(string term, string? tags)
    {
        if (string.IsNullOrWhiteSpace(term))
            return LexicalUnitType.Unknown;

        var trimmed = term.Trim();

        // Guard: single non-ASCII character (CJK ambiguous single chars) → Unknown
        if (trimmed.Length == 1 && trimmed[0] > 127)
            return LexicalUnitType.Unknown;

        // 1. Tags check (case-insensitive)
        if (!string.IsNullOrWhiteSpace(tags))
        {
            var tagsLower = tags.ToLowerInvariant();
            if (tagsLower.Contains("sentence"))
                return LexicalUnitType.Sentence;
            if (tagsLower.Contains("idiom"))
                return LexicalUnitType.Idiom;
            if (tagsLower.Contains("phrase"))
                return LexicalUnitType.Phrase;
        }

        // 2. Terminal punctuation → Sentence
        var lastChar = trimmed[trimmed.Length - 1];
        if (lastChar is '.' or '?' or '!' or '。' or '？' or '！')
            return LexicalUnitType.Sentence;

        // 3. Whitespace OR length threshold → Phrase
        // CJK ideographic space U+3000 is also considered whitespace
        if (trimmed.Any(c => char.IsWhiteSpace(c) || c == '\u3000') || trimmed.Length > PhraseLengthThreshold)
            return LexicalUnitType.Phrase;

        // 4. Default: Word
        return LexicalUnitType.Word;
    }

    /// <summary>
    /// Backfills PhraseConstituent rows for existing Phrase/Sentence VocabularyWords
    /// by tokenizing and matching against that user's Word vocabulary: phrases and parts both
    /// recorded to that user (VocabularyWord.UserProfileId) that the user has practised.
    /// Idempotent — skips phrases that already have constituents.
    /// </summary>
    public async Task BackfillPhraseConstituentsAsync(CancellationToken cancellationToken = default)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await BackfillPhraseConstituentsCoreAsync(db, static () => { }, owner: null, phraseIds: null, cancellationToken);
    }

    /// <summary>Runs the startup phrase backfill on the caller's fenced database session.</summary>
    public Task BackfillPhraseConstituentsAsync(
        ApplicationDbContext db, Action assertSession, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(assertSession);
        return BackfillPhraseConstituentsCoreAsync(db, assertSession, owner: null, phraseIds: null, cancellationToken);
    }

    /// <summary>
    /// Adds parts to the named phrases of one learner that have none, on the caller's database
    /// session, by the same rule as the startup backfill. The server runs it for the phrases a
    /// device's push created or changed (sync v2): devices no longer run the backfill. Limited to
    /// those phrases because the rule reads each phrase's parts one query at a time.
    /// </summary>
    public Task AddOwnerPhrasePartsAsync(ApplicationDbContext db, string owner,
        IReadOnlyCollection<string> phraseIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentNullException.ThrowIfNull(phraseIds);
        return phraseIds.Count == 0
            ? Task.CompletedTask
            : BackfillPhraseConstituentsCoreAsync(db, static () => { }, owner, phraseIds, cancellationToken);
    }

    private async Task BackfillPhraseConstituentsCoreAsync(
        ApplicationDbContext db, Action assertSession, string? owner, IReadOnlyCollection<string>? phraseIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        assertSession();
        var startTime = DateTime.UtcNow;
        _logger.LogInformation("Starting phrase constituent backfill...");

        // Get all distinct user IDs from VocabularyProgress (vocabulary is tracked per-user via progress)
        assertSession();
        var userIds = await db.VocabularyProgresses
            .Where(vp => owner == null || vp.UserId == owner)
            .Select(vp => vp.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
        assertSession();

        if (userIds.Count == 0)
        {
            _logger.LogInformation("No user vocabulary progress found. Phrase constituent backfill complete.");
            return;
        }

        int totalPhrasesProcessed = 0;
        int totalConstituentsInserted = 0;
        int phrasesSkipped = 0;

        foreach (var userId in userIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            assertSession();
            _logger.LogDebug("Processing phrase constituents for user {UserId}", userId);

            // Pre-build lemma dictionary ONCE per user to avoid N+1 queries.
            // The learner's practised words, and only those recorded to them (the owner-only
            // rule): legacy progress on another learner's word, or on one
            // recorded to no one, never makes it a part of this learner's phrase, and never
            // gives that word's phrase parts (review of bf701c42, finding 5).
            var userProgress = await db.VocabularyProgresses
                .Where(vp => vp.UserId == userId
                    && vp.VocabularyWord != null && vp.VocabularyWord.UserProfileId == userId)
                .Include(vp => vp.VocabularyWord)
                .ToListAsync(cancellationToken);
            assertSession();

            var userWords = userProgress
                .Select(vp => vp.VocabularyWord!)
                .ToList();

            var wordLookup = userWords
                .Where(w => w.LexicalUnitType == LexicalUnitType.Word)
                .GroupBy(w => NormalizeLookupKey(w.Lemma ?? w.TargetLanguageTerm))
                .Where(g => !string.IsNullOrEmpty(g.Key))
                .ToDictionary(g => g.Key!, g => g.First());

            _logger.LogDebug("Built lemma dictionary with {Count} entries for user {UserId}", 
                wordLookup.Count, userId);

            // Get phrases/sentences for this user
            var phrases = userWords
                .Where(w => w.LexicalUnitType == LexicalUnitType.Phrase 
                         || w.LexicalUnitType == LexicalUnitType.Sentence)
                .Where(w => phraseIds == null || phraseIds.Contains(w.Id))
                .ToList();

            foreach (var phrase in phrases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                assertSession();
                // Idempotency guard: skip if constituents already exist
                var hasConstituents = await db.PhraseConstituents
                    .AnyAsync(pc => pc.PhraseWordId == phrase.Id, cancellationToken);
                assertSession();

                if (hasConstituents)
                {
                    phrasesSkipped++;
                    continue;
                }

                // Skip garbage data
                if (string.IsNullOrWhiteSpace(phrase.TargetLanguageTerm) 
                    || phrase.TargetLanguageTerm.Trim().Length < 2)
                {
                    continue;
                }

                var constituentsToInsert = new List<PhraseConstituent>();
                var matchedConstituentIds = new HashSet<string>(); // Dedupe within phrase

                // Tokenize and match constituents
                var tokens = TokenizePhrase(phrase.TargetLanguageTerm, phrase.Language ?? "ko");
                int tokenMatchCount = 0;

                foreach (var token in tokens)
                {
                    if (string.IsNullOrWhiteSpace(token) || token.Length < 1)
                        continue;

                    var normalizedToken = NormalizeLookupKey(token);
                    
                    // Try exact lemma lookup first
                    if (wordLookup.TryGetValue(normalizedToken, out var matchedWord))
                    {
                        if (!matchedConstituentIds.Contains(matchedWord.Id))
                        {
                            constituentsToInsert.Add(new PhraseConstituent
                            {
                                Id = Guid.NewGuid().ToString(),
                                PhraseWordId = phrase.Id,
                                ConstituentWordId = matchedWord.Id,
                                CreatedAt = DateTime.UtcNow
                            });
                            matchedConstituentIds.Add(matchedWord.Id);
                            tokenMatchCount++;
                        }
                        continue;
                    }

                    // Fallback: substring match for conjugated forms (2+ chars only)
                    if (token.Length >= 2)
                    {
                        var substringMatch = userWords
                            .Where(w => w.LexicalUnitType == LexicalUnitType.Word)
                            .FirstOrDefault(w => 
                                !string.IsNullOrWhiteSpace(w.TargetLanguageTerm) 
                                && w.TargetLanguageTerm.Contains(token, StringComparison.OrdinalIgnoreCase));

                        if (substringMatch != null && !matchedConstituentIds.Contains(substringMatch.Id))
                        {
                            constituentsToInsert.Add(new PhraseConstituent
                            {
                                Id = Guid.NewGuid().ToString(),
                                PhraseWordId = phrase.Id,
                                ConstituentWordId = substringMatch.Id,
                                CreatedAt = DateTime.UtcNow
                            });
                            matchedConstituentIds.Add(substringMatch.Id);
                            tokenMatchCount++;
                        }
                    }
                }

                if (constituentsToInsert.Count > 0)
                {
                    assertSession();
                    db.PhraseConstituents.AddRange(constituentsToInsert);
                    totalConstituentsInserted += constituentsToInsert.Count;
                }

                totalPhrasesProcessed++;

                _logger.LogTrace(
                    "Phrase {PhraseId} ({Term}): {TokenCount} tokens, {MatchCount} constituents matched",
                    phrase.Id, phrase.TargetLanguageTerm, tokens.Count, tokenMatchCount);
            }

            // Save per-user to keep transaction size reasonable
            assertSession();
            await db.SaveChangesAsync(cancellationToken);
            assertSession();
        }

        var elapsed = (DateTime.UtcNow - startTime).TotalMilliseconds;
        _logger.LogInformation(
            "Phrase constituent backfill complete. " +
            "Phrases processed: {Processed}, Constituents inserted: {Inserted}, Skipped: {Skipped}. " +
            "Elapsed: {ElapsedMs}ms",
            totalPhrasesProcessed,
            totalConstituentsInserted,
            phrasesSkipped,
            elapsed);
    }

    /// <summary>
    /// Tokenizes a phrase into constituent tokens for matching.
    /// Exposed as public static for unit testing without DB dependency.
    /// </summary>
    /// <param name="term">The phrase or sentence to tokenize</param>
    /// <param name="languageCode">Language code (e.g., "ko" for Korean) to enable language-specific rules</param>
    /// <returns>List of normalized tokens</returns>
    public static IReadOnlyList<string> TokenizePhrase(string term, string languageCode)
    {
        if (string.IsNullOrWhiteSpace(term))
            return Array.Empty<string>();

        var tokens = new List<string>();
        
        // Split on whitespace (including CJK ideographic space U+3000)
        var rawTokens = term.Split(
            new[] { ' ', '\t', '\n', '\r', '\u3000' }, 
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var rawToken in rawTokens)
        {
            if (string.IsNullOrWhiteSpace(rawToken))
                continue;

            var token = rawToken.Trim();

            // Strip terminal punctuation
            token = token.TrimEnd('.', '?', '!', '。', '？', '！', ',', '、');

            // Korean-specific: strip trailing particles
            if (languageCode?.Equals("ko", StringComparison.OrdinalIgnoreCase) == true)
            {
                token = StripKoreanParticles(token);
            }

            if (!string.IsNullOrWhiteSpace(token))
            {
                tokens.Add(token);
            }
        }

        return tokens;
    }

    private static string StripKoreanParticles(string token)
    {
        foreach (var particle in KoreanParticles)
        {
            if (token.EndsWith(particle) && token.Length > particle.Length)
            {
                // Only strip if it leaves at least 1 character
                var stripped = token.Substring(0, token.Length - particle.Length);
                if (!string.IsNullOrWhiteSpace(stripped))
                {
                    return stripped;
                }
            }
        }
        return token;
    }

    private static string NormalizeLookupKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        
        return text.Trim().ToLowerInvariant();
    }
}
