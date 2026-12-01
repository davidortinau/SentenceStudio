#nullable enable
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using Scriban;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Services;

/// <summary>
/// The AI could not produce usable cloze sentences (the call failed, returned nothing, or every
/// sentence would have shown its answer). Distinct from "no eligible vocabulary", which is an
/// empty list; the page tells the learner instead of showing "No cloze sentences".
/// </summary>
public sealed class ClozeGenerationException(string message, Exception? inner = null)
    : Exception(message, inner);

public class ClozureService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ClozureService> _logger;
    private AiService _aiService;
    private SkillProfileRepository _skillRepository;
    private LearningResourceRepository _resourceRepository;
    private ISyncService? _syncService;
    private readonly IFileSystemService _fileSystem;
    private readonly IPreferencesService? _preferences;

    private readonly VocabularyProgressService _progressService;
    private string ActiveUserId => _preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;

    public ClozureService(IServiceProvider serviceProvider, ILogger<ClozureService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _aiService = serviceProvider.GetRequiredService<AiService>();
        _skillRepository = serviceProvider.GetRequiredService<SkillProfileRepository>();
        _resourceRepository = serviceProvider.GetRequiredService<LearningResourceRepository>();
        _syncService = serviceProvider.GetService<ISyncService>();
        _fileSystem = serviceProvider.GetRequiredService<IFileSystemService>();
        _preferences = serviceProvider.GetService<IPreferencesService>();
        _progressService = serviceProvider.GetRequiredService<VocabularyProgressService>();
    }

    /// <summary>
    /// Cloze sentences for the active learner. Empty only when the learner has no eligible
    /// vocabulary; throws <see cref="ClozeGenerationException"/> when the AI fails or returns no
    /// sentence whose answer can be blanked.
    /// </summary>
    public async Task<List<Challenge>> GetSentences(string resourceID, int numberOfSentences, string skillID, bool dueOnly = false, IReadOnlyList<string>? focusVocabularyIds = null)
    {
        var normalizedFocusIds = FocusVocabularySelection.NormalizeFocusVocabularyIds(focusVocabularyIds);
        _logger.LogDebug("GetSentences called with resourceID={ResourceID}, numberOfSentences={NumberOfSentences}, skillID={SkillID}, dueOnly={DueOnly}, focusVocabularyCount={FocusVocabularyCount}",
            resourceID, numberOfSentences, skillID, dueOnly, normalizedFocusIds.Count);
        var watch = new Stopwatch();
        watch.Start();

        if (normalizedFocusIds.Count > 0)
        {
            List<Challenge> focusSentences;
            try
            {
                focusSentences = await GetSentencesFromFocusWords(normalizedFocusIds, resourceID, numberOfSentences, skillID, dueOnly);
            }
            catch (ClozeGenerationException ex)
            {
                // The focus words produced no usable sentence; the regular pool may still work.
                // If it fails too, that failure reaches the learner.
                _logger.LogWarning(ex, "Cloze focus words produced no usable sentence; trying the regular word pool");
                focusSentences = [];
            }
            if (focusSentences.Any())
            {
                return focusSentences;
            }

            _logger.LogWarning("FocusVocabularyIds were provided for Cloze but no matching words generated sentences; falling back to legacy selection");
        }

        // DEFENSE IN DEPTH: When dueOnly=true (plan-initiated), ignore resourceID and load from full vocab pool
        if (dueOnly || string.IsNullOrEmpty(resourceID))
        {
            return await GetSentencesFromDueWords(numberOfSentences, skillID);
        }

        var resource = await _resourceRepository.GetResourceAsync(resourceID, ActiveUserId);
        _logger.LogDebug("Resource retrieved: {ResourceTitle}", resource?.Title ?? "null");

        if (resource is null || resource.Vocabulary is null || !resource.Vocabulary.Any())
        {
            _logger.LogDebug("No resource or vocabulary found - returning empty list");
            return new List<Challenge>(); // Return empty list instead of null
        }

        // Send vocabulary words to AI: the ones that are not Known (the one Known rule)
        var allVocab = resource.Vocabulary.ToList();
        var wordIds = allVocab.Select(w => w.Id).ToList();
        var progressDict = await _progressService.GetProgressForWordsAsync(wordIds, ActiveUserId);
        var mode = await _progressService.GetLearningModeAsync(ActiveUserId);
        var eligibleWords = VocabularyKnownRule.PracticePool(allVocab, w => progressDict.GetValueOrDefault(w.Id), mode);

        // Cap vocab sample sent to AI. Dynamic resources (e.g. "New Words") can return
        // thousands of eligible words, which blows past Scriban's 1000-iteration loop limit
        // and would overwhelm the LLM context anyway. A random sample keeps variety.
        const int MaxVocabSample = 40;
        List<VocabularyWord> words;
        if (eligibleWords.Count > MaxVocabSample)
        {
            words = eligibleWords
                .OrderBy(_ => Random.Shared.Next())
                .Take(MaxVocabSample)
                .ToList();
            _logger.LogDebug("Sampled {SampleCount} of {EligibleCount} eligible vocabulary words for AI prompt ({Excluded} excluded for grace period)",
                words.Count, eligibleWords.Count, allVocab.Count - eligibleWords.Count);
        }
        else
        {
            words = eligibleWords;
            _logger.LogDebug("Sending {WordCount} vocabulary words to AI ({Excluded} excluded for grace period)",
                words.Count, allVocab.Count - words.Count);
        }

        return await GenerateSentencesFromWords(words, numberOfSentences, skillID, resource.Language);
    }

    private async Task<List<Challenge>> GetSentencesFromFocusWords(
        IReadOnlyList<string> focusVocabularyIds,
        string resourceID,
        int numberOfSentences,
        string skillID,
        bool dueOnly)
    {
        _logger.LogDebug("GetSentencesFromFocusWords called with {FocusVocabularyCount} focus vocabulary IDs", focusVocabularyIds.Count);

        var allWords = await _resourceRepository.GetAllVocabularyWordsWithResourcesAsync();
        var focusWords = FocusVocabularySelection.SelectFocusWords(allWords, focusVocabularyIds);
        if (!focusWords.Any())
        {
            _logger.LogWarning("No focus vocabulary words matched the provided IDs for Cloze");
            return new List<Challenge>();
        }

        var contextWords = new List<VocabularyWord>();
        string? targetLanguage = null;
        if (!dueOnly && !string.IsNullOrEmpty(resourceID))
        {
            var resource = await _resourceRepository.GetResourceAsync(resourceID, ActiveUserId);
            if (resource?.Vocabulary?.Any() == true)
            {
                contextWords.AddRange(resource.Vocabulary);
                targetLanguage = resource.Language;
            }
        }

        if (!contextWords.Any())
        {
            contextWords.AddRange(await GetDueVocabularyWordsAsync(allWords));
        }

        var words = FocusVocabularySelection.BuildRequiredFirstPromptVocabulary(focusWords, contextWords);
        return await GenerateSentencesFromWords(words, numberOfSentences, skillID, targetLanguage, focusWords);
    }

    private async Task<List<VocabularyWord>> GetDueVocabularyWordsAsync(List<VocabularyWord> allWords)
    {
        var wordIds = allWords.Select(w => w.Id).ToList();
        var progressDict = await _progressService.GetProgressForWordsAsync(wordIds, ActiveUserId);
        var now = DateTime.UtcNow; // NextReviewDate is a UTC instant
        var mode = await _progressService.GetLearningModeAsync(ActiveUserId);

        return allWords.Where(w =>
        {
            if (!progressDict.TryGetValue(w.Id, out var progress))
                return true;

            if (VocabularyKnownRule.IsKnown(progress, mode))
                return false; // Known words are never due

            var totalAttempts = progress.TotalAttempts;
            var nextReview = progress.NextReviewDate;

            if (totalAttempts == 0)
                return true;

            if (nextReview.HasValue && nextReview.Value <= now)
                return true;

            return false;
        }).ToList();
    }

    private async Task<List<Challenge>> GetSentencesFromDueWords(int numberOfSentences, string skillID)
    {
        _logger.LogDebug("GetSentencesFromDueWords called - loading due vocabulary from full user pool");
        
        // Load all user vocabulary (same pattern as VocabQuiz)
        var allWords = await _resourceRepository.GetAllVocabularyWordsWithResourcesAsync();
        if (!allWords.Any())
        {
            _logger.LogDebug("No vocabulary found in user pool");
            return new List<Challenge>();
        }

        // Get progress for filtering
        var wordIds = allWords.Select(w => w.Id).ToList();
        var progressDict = await _progressService.GetProgressForWordsAsync(wordIds, ActiveUserId);

        // Filter to due words (same logic as VocabQuiz)
        var now = DateTime.UtcNow; // NextReviewDate is a UTC instant
        var mode = await _progressService.GetLearningModeAsync(ActiveUserId);
        var dueWords = allWords.Where(w =>
        {
            if (!progressDict.TryGetValue(w.Id, out var progress))
                return true; // Unseen words are due
            
            if (VocabularyKnownRule.IsKnown(progress, mode))
                return false; // Known words are never due
            
            var totalAttempts = progress.TotalAttempts;
            var nextReview = progress.NextReviewDate;
            
            // Include unseen words (never attempted)
            if (totalAttempts == 0)
                return true;
            
            // Include words due for review
            if (nextReview.HasValue && nextReview.Value <= now)
                return true;
            
            return false;
        }).ToList();

        _logger.LogDebug("Found {DueCount} due words out of {TotalCount} total words", dueWords.Count, allWords.Count);

        if (!dueWords.Any())
        {
            _logger.LogDebug("No due words available");
            return new List<Challenge>();
        }

        // Cap vocab sample (same pattern as resource-driven path)
        const int MaxVocabSample = 40;
        List<VocabularyWord> words;
        if (dueWords.Count > MaxVocabSample)
        {
            words = dueWords
                .OrderBy(_ => Random.Shared.Next())
                .Take(MaxVocabSample)
                .ToList();
            _logger.LogDebug("Sampled {SampleCount} of {DueCount} due vocabulary words for AI prompt",
                words.Count, dueWords.Count);
        }
        else
        {
            words = dueWords;
            _logger.LogDebug("Using all {WordCount} due vocabulary words for AI prompt", words.Count);
        }

        // Get user profile for target language
        var userProfileRepo = _serviceProvider.GetRequiredService<UserProfileRepository>();
        var userProfile = await userProfileRepo.GetAsync();
        string targetLanguage = userProfile?.TargetLanguage ?? "Korean";

        return await GenerateSentencesFromWords(words, numberOfSentences, skillID, targetLanguage);
    }

    private async Task<List<Challenge>> GenerateSentencesFromWords(
        List<VocabularyWord> words,
        int numberOfSentences,
        string skillID,
        string? targetLanguage = null,
        IReadOnlyList<VocabularyWord>? requiredFocusWords = null)
    {
        // No eligible vocabulary is the only honest "no sentences" case; the AI is not asked.
        if (words is not { Count: > 0 })
        {
            _logger.LogDebug("No eligible vocabulary to generate cloze sentences from");
            return new List<Challenge>();
        }

        // Skill is optional — when empty (e.g. launched from dashboard tile with no skill picker),
        // we still generate cloze sentences without grammar-pattern bias. The Scriban template
        // already gracefully omits the "Prioritize grammar patterns" hint when {{skills}} is empty.
        SkillProfile? skillProfile = null;
        if (!string.IsNullOrEmpty(skillID))
        {
            skillProfile = await _skillRepository.GetSkillProfileAsync(skillID, ActiveUserId);
            _logger.LogDebug("Skill profile retrieved: {SkillTitle}", skillProfile?.Title ?? "null");
        }
        else
        {
            _logger.LogDebug("No skill specified - generating cloze without grammar-pattern bias");
        }

        // Get user's native language and use provided target language or fall back to user profile
        var userProfileRepo = _serviceProvider.GetRequiredService<UserProfileRepository>();
        var userProfile = await userProfileRepo.GetAsync();
        string nativeLanguage = userProfile?.NativeLanguage ?? "English";
        targetLanguage = targetLanguage ?? userProfile?.TargetLanguage ?? "Korean";

        var prompt = string.Empty;
        using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GetClozuresV2.scriban-txt");
        using (StreamReader reader = new StreamReader(templateStream))
        {
            var template = Template.Parse(await reader.ReadToEndAsync());
            var requiredTerms = requiredFocusWords?.Where(FocusVocabularySelection.IsUsableVocabularyWord).ToList() ?? new List<VocabularyWord>();
            var requiredIdSet = requiredTerms.Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
            var contextTerms = requiredTerms.Any()
                ? words.Where(word => !requiredIdSet.Contains(word.Id)).ToList()
                : words;
            prompt = await template.RenderAsync(new {
                terms = words,
                required_terms = requiredTerms,
                context_terms = contextTerms,
                has_required_terms = requiredTerms.Any(),
                number_of_sentences = numberOfSentences,
                skills = skillProfile?.Description,
                native_language = nativeLanguage,
                target_language = targetLanguage
            });
        }

        _logger.LogDebug("Prompt created, length: {PromptLength}", prompt.Length);
        ClozureResponse? reply;
        try
        {
            _logger.LogDebug("Sending prompt to AI service");
            reply = await _aiService.SendPrompt<ClozureResponse>(prompt);
        }
        catch (Exception ex)
        {
            // An AI failure is not "no sentences": the caller tells the learner it failed.
            _logger.LogError(ex, "Error occurred in GetChallenges");
            throw new ClozeGenerationException("Cloze sentence generation failed.", ex);
        }

        if (reply?.Sentences is not { Count: > 0 })
        {
            _logger.LogWarning("Reply or Sentences is null");
            throw new ClozeGenerationException("The AI returned no cloze sentences.");
        }

        _logger.LogDebug("AI returned {SentenceCount} sentences", reply.Sentences.Count);

        // Convert ClozureDto objects to Challenge objects and link vocabulary
        _logger.LogDebug("Converting {DtoCount} ClozureDto objects to Challenge objects", reply.Sentences.Count);
        var challenges = new List<Challenge>();

        foreach (var clozureDto in reply.Sentences)
        {
            _logger.LogDebug("Processing clozure DTO");
            _logger.LogDebug("DTO.VocabularyWord: '{VocabularyWord}'", clozureDto.VocabularyWord);
            _logger.LogDebug("DTO.VocabularyWordAsUsed: '{VocabularyWordAsUsed}'", clozureDto.VocabularyWordAsUsed);
            _logger.LogDebug("DTO.VocabularyWordGuesses: {GuessCount} items", clozureDto.VocabularyWordGuesses?.Count ?? 0);

            // Normalize and self-heal the AI response so the UI never receives a broken cloze.
            // Two frequent AI failure modes are handled here:
            //   (1) vocabularyWordAsUsed isn't a verbatim substring of sentenceText (particles split, etc.)
            //   (2) the correct answer is missing from the guesses list
            var sentenceText = clozureDto.SentenceText ?? string.Empty;
            var wordAsUsed = (clozureDto.VocabularyWordAsUsed ?? string.Empty).Trim();
            var dictionaryForm = (clozureDto.VocabularyWord ?? string.Empty).Trim();

            // Repair wordAsUsed if it's not a substring of the sentence.
            if (!string.IsNullOrEmpty(sentenceText) && !string.IsNullOrEmpty(wordAsUsed)
                && !sentenceText.Contains(wordAsUsed, StringComparison.Ordinal))
            {
                var repaired = SentenceStudio.Shared.Services.ClozureAnswerHelper.TryRepairWordAsUsed(sentenceText, wordAsUsed, dictionaryForm);
                if (!string.IsNullOrEmpty(repaired) && !string.Equals(repaired, wordAsUsed, StringComparison.Ordinal))
                {
                    _logger.LogWarning("Repaired VocabularyWordAsUsed '{Old}' -> '{New}' to match sentence '{Sentence}'",
                        wordAsUsed, repaired, sentenceText);
                    wordAsUsed = repaired;
                }
            }

            // A sentence whose answer still cannot be blanked would show the answer: drop it.
            if (SentenceStudio.Shared.Services.ClozureAnswerHelper.TryBlankSentence(
                    sentenceText, wordAsUsed, dictionaryForm) is null)
            {
                _logger.LogWarning("Dropped a cloze sentence whose answer cannot be blanked.");
                continue;
            }

            // Ensure the guesses list always includes the correct answer as an option, and is exactly 5 unique items.
            var repairedGuesses = SentenceStudio.Shared.Services.ClozureAnswerHelper.EnsureGuessesIncludeAnswer(
                clozureDto.VocabularyWordGuesses, wordAsUsed, out var guessesWereFixed);
            if (guessesWereFixed)
            {
                _logger.LogWarning("Repaired VocabularyWordGuesses: correct answer '{Answer}' was missing; final options=[{Options}]",
                    wordAsUsed, string.Join(", ", repairedGuesses));
            }

            // Convert the list of guesses to a comma-separated string for storage
            var guessesString = repairedGuesses.Any()
                ? string.Join(", ", repairedGuesses)
                : string.Empty;

            // Create Challenge object from DTO - keep it simple
            var challenge = new Challenge
            {
                SentenceText = sentenceText,
                RecommendedTranslation = clozureDto.RecommendedTranslation,
                VocabularyWord = clozureDto.VocabularyWord,
                VocabularyWordAsUsed = wordAsUsed,
                VocabularyWordGuesses = guessesString,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            // Try to find matching vocabulary word for progress tracking
            var matchingWord = words.FirstOrDefault(w =>
                string.Equals(w.TargetLanguageTerm, clozureDto.VocabularyWord, StringComparison.OrdinalIgnoreCase));

            if (matchingWord != null)
            {
                challenge.Vocabulary = new List<VocabularyWord> { matchingWord };
                _logger.LogDebug("Linked to vocabulary word ID {WordId} ('{TargetTerm}')",
                    matchingWord.Id, matchingWord.TargetLanguageTerm);
            }
            else
            {
                _logger.LogWarning("Could not find vocabulary word '{VocabularyWord}' in lesson vocabulary",
                    clozureDto.VocabularyWord);
                challenge.Vocabulary = new List<VocabularyWord>();
            }

            challenges.Add(challenge);
            _logger.LogDebug("Added clozure challenge");
        }

        if (challenges.Count == 0)
            throw new ClozeGenerationException("The AI returned no usable cloze sentences.");
        return challenges;
    }

    public async Task<string> SaveChallenges(Challenge item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Set timestamps
        if (item.CreatedAt == default)
            item.CreatedAt = DateTime.UtcNow;

        item.UpdatedAt = DateTime.UtcNow;

        try
        {
            if (!string.IsNullOrEmpty(item.Id))
            {
                db.Challenges.Update(item);
            }
            else
            {
                db.Challenges.Add(item);
            }

            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in SaveChallenges");
        }
        return item.Id;
    }

    public async Task<int> SaveGrade(GradeResponse item)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Set timestamps
        if (item.CreatedAt == default)
            item.CreatedAt = DateTime.UtcNow;

        try
        {
            if (item.Id != 0)
            {
                db.GradeResponses.Update(item);
            }
            else
            {
                db.GradeResponses.Add(item);
            }

            await db.SaveChangesAsync();

            _syncService?.TriggerSyncAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in SaveGrade");
        }

        return item.Id;
    }

    public async Task<List<Challenge>> GetChallengesAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Challenges.ToListAsync();
    }

    public async Task<Challenge?> GetChallengeAsync(string id)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Challenges.Where(c => c.Id == id).FirstOrDefaultAsync();
    }

    public async Task<List<GradeResponse>> GetGradeResponsesAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.GradeResponses.ToListAsync();
    }

    public async Task<GradeResponse?> GetGradeResponseAsync(int id)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.GradeResponses.Where(gr => gr.Id == id).FirstOrDefaultAsync();
    }

    public async Task<List<GradeResponse>> GetGradeResponsesForChallengeAsync(string challengeId)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.GradeResponses.Where(gr => gr.ChallengeID == challengeId).ToListAsync();
    }

    public async Task<GradeResponse> GradeTranslation(string userInput, string originalSentence, string recommendedTranslation)
    {
        try
        {
            var prompt = string.Empty;
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GradeTranslation.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
                prompt = await template.RenderAsync(new { original_sentence = originalSentence, recommended_translation = recommendedTranslation, user_input = userInput });

                //Debug.WriteLine(prompt);
            }

            var response = await _aiService.SendPrompt<GradeResponse>(prompt, AiTier.Reasoning);
            return response;
        }
        catch (Exception ex)
        {
            // Handle any exceptions that occur during the process
            _logger.LogError(ex, "Error occurred in GradeTranslation");
            return new GradeResponse();
        }
    }

    public async Task<string> Translate(string userInput)
    {
        try
        {
            var prompt = string.Empty;
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("Translate.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
                prompt = await template.RenderAsync(new { user_input = userInput });

                //Debug.WriteLine(prompt);
            }

            var response = await _aiService.SendPrompt<string>(prompt);
            return response;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred in Translate");
            return string.Empty;
        }
    }

    public async Task<GradeResponse> GradeSentence(string userInput, string userMeaning)
    {
        try
        {
            var prompt = string.Empty;
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GradeSentence.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
                prompt = await template.RenderAsync(new { user_input = userInput, user_meaning = userMeaning });

                //Debug.WriteLine(prompt);
            }

            var response = await _aiService.SendPrompt<GradeResponse>(prompt, AiTier.Reasoning);
            return response;
        }
        catch (Exception ex)
        {
            // Handle any exceptions that occur during the process
            _logger.LogError(ex, "Error occurred in GradeSentence");
            return new GradeResponse();
        }
    }

    public async Task<GradeResponse> GradeDescription(string myDescription, string aiDescription)
    {
        try
        {
            var prompt = string.Empty;
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GradeMyDescription.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
                prompt = await template.RenderAsync(new { my_description = myDescription, ai_description = aiDescription });

                //Debug.WriteLine(prompt);
            }

            var response = await _aiService.SendPrompt<GradeResponse>(prompt, AiTier.Reasoning);
            return response;
        }
        catch (Exception ex)
        {
            // Handle any exceptions that occur during the process
            _logger.LogError(ex, "Error occurred in GradeDescription");
            return new GradeResponse();
        }
    }
}
