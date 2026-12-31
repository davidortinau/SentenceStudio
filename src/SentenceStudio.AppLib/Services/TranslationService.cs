#nullable enable
using System.Diagnostics;
using Scriban;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Services
{
    /// <summary>A lookup's translation and where it came from (the lookup history derives the direction).</summary>
    public sealed record LookupTranslation(string Translation, VocabularyLookupOrigin Origin);

    public class TranslationService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly AiService _aiService;
        private readonly SentenceStudio.Data.Stores.ILearningResourceAppStore _resourceRepo;
        private readonly SentenceStudio.Data.Stores.ISkillProfileEditStore _skillRepository;
        private readonly ISyncService? _syncService;
        private readonly IFileSystemService _fileSystem;
        private readonly ILogger<TranslationService> _logger;
        private readonly IPreferencesService? _preferences;

        private readonly IVocabularyProgressService _progressService;
        private string ActiveUserId => _preferences?.Get("active_profile_id", string.Empty) ?? string.Empty;

        public TranslationService(IServiceProvider serviceProvider, ILogger<TranslationService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            _aiService = serviceProvider.GetRequiredService<AiService>();
            _resourceRepo = serviceProvider.GetRequiredService<SentenceStudio.Data.Stores.ILearningResourceAppStore>();
            _skillRepository = serviceProvider.GetRequiredService<SentenceStudio.Data.Stores.ISkillProfileEditStore>();
            _syncService = serviceProvider.GetService<ISyncService>();
            _fileSystem = serviceProvider.GetRequiredService<IFileSystemService>();
            _preferences = serviceProvider.GetService<IPreferencesService>();
            _progressService = serviceProvider.GetRequiredService<IVocabularyProgressService>();
        }

        public async Task<List<Challenge>> GetTranslationSentences(
            string resourceID,
            int numberOfSentences,
            string skillID,
            IReadOnlyList<string>? focusVocabularyIds = null)
        {
            var normalizedFocusIds = FocusVocabularySelection.NormalizeFocusVocabularyIds(focusVocabularyIds);
            _logger.LogDebug("GetTranslationSentences called with resourceID={ResourceID}, numberOfSentences={NumberOfSentences}, skillID={SkillID}, focusVocabularyCount={FocusVocabularyCount}",
                resourceID, numberOfSentences, skillID, normalizedFocusIds.Count);
            var watch = new Stopwatch();
            watch.Start();

            var userProfileRepo = _serviceProvider.GetRequiredService<SentenceStudio.Data.Stores.IUserProfileAppStore>();
            var userProfile = await userProfileRepo.GetAsync();
            string nativeLanguage = userProfile?.NativeLanguage ?? "English";
            string targetLanguage = userProfile?.TargetLanguage ?? "Korean";

            LearningResource? resource = null;
            if (!string.IsNullOrEmpty(resourceID))
            {
                resource = await _resourceRepo.GetResourceAsync(resourceID, userProfile?.Id);
                _logger.LogDebug("Resource retrieved: {ResourceTitle}", resource?.Title ?? "null");
                // A resource saved with no language, or with "Unknown", takes the profile's.
                if (!VocabularyDuplicatePolicy.IsUnknownLanguage(resource?.Language))
                    targetLanguage = resource!.Language!;
            }
            else if (normalizedFocusIds.Count == 0)
            {
                _logger.LogWarning("Resource ID is empty and no FocusVocabularyIds were provided - no translation source selected");
                return new List<Challenge>();
            }

            if (string.IsNullOrEmpty(skillID) && normalizedFocusIds.Count == 0)
            {
                _logger.LogWarning("Skill ID is empty - no skill selected");
                return new List<Challenge>();
            }

            var resourceVocabulary = resource?.Vocabulary?.ToList() ?? new List<VocabularyWord>();
            if (resourceVocabulary.Count == 0 && normalizedFocusIds.Count == 0)
            {
                _logger.LogWarning("No resource or vocabulary found - returning empty list");
                return new List<Challenge>();
            }

            var allUserVocabulary = normalizedFocusIds.Count > 0
                ? await _resourceRepo.GetVocabularyWordsInTargetLanguageAsync()
                : new List<VocabularyWord>();
            var focusWords = FocusVocabularySelection.SelectFocusWords(allUserVocabulary, normalizedFocusIds);
            if (normalizedFocusIds.Count > 0 && focusWords.Count == 0)
            {
                _logger.LogWarning("FocusVocabularyIds were provided for Translation but no matching vocabulary was found; falling back to resource vocabulary");
            }

            var contextVocabulary = resourceVocabulary.Any() ? resourceVocabulary : allUserVocabulary;
            var wordIds = contextVocabulary.Select(w => w.Id).ToList();
            var progressDict = await _progressService.GetProgressForWordsAsync(wordIds, ActiveUserId);
            var mode = await _progressService.GetLearningModeAsync(ActiveUserId);
            var eligibleWords = VocabularyKnownRule.PracticePool(
                contextVocabulary.Where(FocusVocabularySelection.IsUsableVocabularyWord),
                w => progressDict.GetValueOrDefault(w.Id), mode);

            const int MaxVocabSample = 40;
            List<VocabularyWord> words;
            if (focusWords.Any())
            {
                var sampledContext = eligibleWords.Count > MaxVocabSample
                    ? eligibleWords.OrderBy(_ => Random.Shared.Next()).Take(MaxVocabSample).ToList()
                    : eligibleWords;
                words = FocusVocabularySelection.BuildRequiredFirstPromptVocabulary(focusWords, sampledContext, MaxVocabSample);
                _logger.LogDebug("Sending {FocusCount} required focus words and {TotalCount} total vocabulary words to translation AI",
                    focusWords.Count, words.Count);
            }
            else if (eligibleWords.Count > MaxVocabSample)
            {
                words = eligibleWords
                    .OrderBy(_ => Random.Shared.Next())
                    .Take(MaxVocabSample)
                    .ToList();
                _logger.LogDebug("Sampled {SampleCount} of {EligibleCount} eligible vocabulary words for AI prompt ({Excluded} excluded for grace period)",
                    words.Count, eligibleWords.Count, contextVocabulary.Count - eligibleWords.Count);
            }
            else
            {
                words = eligibleWords;
                _logger.LogDebug("Sending {VocabularyCount} vocabulary words to AI ({Excluded} excluded for grace period)",
                    words.Count, contextVocabulary.Count - words.Count);
            }

            if (!words.Any())
            {
                _logger.LogWarning("No eligible translation vocabulary found - returning empty list");
                return new List<Challenge>();
            }

            SkillProfile? skillProfile = null;
            if (!string.IsNullOrEmpty(skillID))
            {
                skillProfile = await _skillRepository.GetSkillProfileAsync(skillID, userProfile?.Id);
                _logger.LogDebug("Skill profile retrieved: {SkillProfileTitle}", skillProfile?.Title ?? "null");
            }

            var requiredTerms = focusWords.Where(FocusVocabularySelection.IsUsableVocabularyWord).ToList();
            var requiredIdSet = requiredTerms.Select(word => word.Id).ToHashSet(StringComparer.Ordinal);
            var contextTerms = requiredTerms.Any()
                ? words.Where(word => !requiredIdSet.Contains(word.Id)).ToList()
                : words;
            var prompt = string.Empty;
            using Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("GetTranslations.scriban-txt");
            using (StreamReader reader = new StreamReader(templateStream))
            {
                var template = Template.Parse(await reader.ReadToEndAsync());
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

            _logger.LogTrace("Prompt created, length: {PromptLength}", prompt.Length);
            // An AI failure propagates: the page tells the learner loading failed, which is
            // different from the AI returning no sentences (backport B49, same class as B12).
            _logger.LogDebug("Sending prompt to AI service");
            var reply = await _aiService.SendPrompt<TranslationResponse>(prompt);

            if (reply?.Sentences != null)
            {
                _logger.LogDebug("AI returned {SentenceCount} sentences", reply.Sentences.Count);

                // Convert TranslationDto objects to Challenge objects and link vocabulary
                _logger.LogTrace("Converting {SentenceCount} TranslationDto objects to Challenge objects", reply.Sentences.Count);
                // A saved word keeps its identity when its stored term carries white space
                // around it (issue 483): without that its use is graded but never recorded.
                var savedWordByTerm = FocusVocabularySelection.BuildSavedWordLookup(words);
                var challenges = new List<Challenge>();

                foreach (var translationDto in reply.Sentences)
                {
                    _logger.LogTrace("=== Processing translation DTO ===");
                    _logger.LogTrace("DTO.SentenceText: '{SentenceText}'", translationDto.SentenceText);
                    _logger.LogTrace("DTO.RecommendedTranslation: '{RecommendedTranslation}'", translationDto.RecommendedTranslation);
                    _logger.LogTrace("DTO.TranslationVocabulary: [{TranslationVocabulary}]", string.Join(", ", translationDto.TranslationVocabulary));

                    var challenge = new Challenge
                    {
                        SentenceText = translationDto.SentenceText,
                        RecommendedTranslation = translationDto.RecommendedTranslation,
                        Vocabulary = translationDto.TranslationVocabulary.Select(word =>
                            savedWordByTerm(word)
                                ?? new VocabularyWord
                                {
                                    TargetLanguageTerm = word,
                                    NativeLanguageTerm = "",
                                    CreatedAt = DateTime.UtcNow,
                                    UpdatedAt = DateTime.UtcNow
                                }).ToList(),
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };

                    challenges.Add(challenge);
                    _logger.LogTrace("TranslationService added challenge with {VocabularyCount} vocabulary building blocks", translationDto.TranslationVocabulary.Count);
                }

                watch.Stop();
                _logger.LogTrace("TranslationService generated {ChallengeCount} translation challenges in {Elapsed}", challenges.Count, watch.Elapsed);
                return challenges;
            }
            else
            {
                _logger.LogTrace("TranslationService reply or Sentences is null");
                return new List<Challenge>();
            }
        }

        /// <summary>
        /// Translate helper used by Writing and the Reading dictionary lookup: the owner's own
        /// vocabulary first (by target term, then by native term), else the AI Translate prompt.
        /// The AI result is NOT saved as a VocabularyWord: that row had no resource link (the
        /// server's sync refused it, and the refusal blocked every other upload) and Reading
        /// stored it with the native and target terms swapped. An owner-scoped lookup
        /// history is future work (docs/native-port-backports.md B7, B8, B36).
        /// </summary>
        /// <param name="text">Text to translate.</param>
        /// <param name="context">Optional sentence context for the AI prompt.</param>
        /// <param name="userProfileId">The owner; defaults to the active profile.</param>
        /// <returns>
        /// The translation, or an empty string when there is no owner or the AI gave none.
        /// A failed AI call throws, so callers can report it instead of showing a result.
        /// </returns>
        public async Task<string> TranslateAsync(string text, string? context = null, string? userProfileId = null) =>
            (await TranslateLookupAsync(text, context, userProfileId))?.Translation ?? string.Empty;

        /// <summary>
        /// <see cref="TranslateAsync"/> with where the translation came from, for the lookup
        /// history: the owner's word by target term, then by native term, then the Translate
        /// prompt (always into English). Null when no owner or no translation came back.
        /// </summary>
        public async Task<LookupTranslation?> TranslateLookupAsync(
            string text, string? context = null, string? userProfileId = null, string? nativeLanguage = null)
        {
            var userId = string.IsNullOrWhiteSpace(userProfileId) ? ActiveUserId : userProfileId;
            if (string.IsNullOrWhiteSpace(userId))
            {
                _logger.LogWarning("TranslationService.TranslateAsync refused: no active owner.");
                return null;
            }

            // Attempt to find an existing translation in the owner's vocabulary
            var existingWord = await _resourceRepo.GetWordByTargetTermAsync(text, userId);
            if (existingWord != null && !string.IsNullOrEmpty(existingWord.NativeLanguageTerm))
            {
                return new(existingWord.NativeLanguageTerm, VocabularyLookupOrigin.OwnedTargetTerm);
            }

            existingWord = await _resourceRepo.GetWordByNativeTermAsync(text, userId);
            if (existingWord != null && !string.IsNullOrEmpty(existingWord.TargetLanguageTerm))
            {
                return new(existingWord.TargetLanguageTerm, VocabularyLookupOrigin.OwnedNativeTerm);
            }

            try
            {
                string prompt;
                using (Stream templateStream = await _fileSystem.OpenAppPackageFileAsync("Translate.scriban-txt"))
                using (StreamReader reader = new StreamReader(templateStream))
                {
                    var template = Template.Parse(await reader.ReadToEndAsync());
                    prompt = await template.RenderAsync(new
                    {
                        user_input = text,
                        context = context ?? string.Empty,
                        native_language = nativeLanguage
                    });
                }

                // Get translation using the AI service
                var translation = await _aiService.SendPrompt<string>(prompt);
                return string.IsNullOrWhiteSpace(translation)
                    ? null
                    : new(translation.Trim(), VocabularyLookupOrigin.TranslatedToEnglish);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "TranslationService.TranslateAsync failed");
                throw;
            }
        }
    }
}
